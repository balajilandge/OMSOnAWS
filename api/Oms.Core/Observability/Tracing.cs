using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.XRay;
using Amazon.XRay.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Extensions.AWS.Trace;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Oms.Core.Observability;

public class TracingOptions
{
    /// <summary>On for AWS (appsettings.json); off locally unless switched on.</summary>
    public bool Enabled { get; set; }
    /// <summary>"XRay" = send segments to AWS X-Ray (PutTraceSegments); "Log" = write the segment JSON to the log (local checks).</summary>
    public string Exporter { get; set; } = "XRay";
}

/// <summary>
/// Distributed tracing with OpenTelemetry (the instrumentation AWS recommends now that the X-Ray SDKs are in maintenance
/// mode), exported to AWS X-Ray. Trace ids are X-Ray compatible and the X-Ray header is propagated, so a request can be
/// followed across API Gateway, the Lambdas, SQL Server, SQS and the event consumers in the X-Ray trace map.
/// Only the exporter is X-Ray specific: swapping it for OTLP/ADOT later is a one-line change.
/// </summary>
public static class OmsTracing
{
    public const string SourceName = "Oms";
    public static readonly ActivitySource Source = new(SourceName);

    /// <summary>Tags with this prefix become X-Ray annotations (searchable): tenant, event type, order number...</summary>
    public const string AnnotationPrefix = "oms.";

    public static IServiceCollection AddOmsTracing(this IServiceCollection services, IConfiguration config, string serviceName,
        Action<TracerProviderBuilder>? instrument = null)
    {
        var options = config.GetSection("Tracing").Get<TracingOptions>() ?? new TracingOptions();
        services.AddSingleton(options);
        if (!options.Enabled) return services;

        Sdk.SetDefaultTextMapPropagator(new CompositeTextMapPropagator([new TraceContextPropagator(), new AWSXRayPropagator()]));
        services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(serviceName))
            .WithTracing(t =>
            {
                t.AddXRayTraceId()
                    .SetSampler(new ParentBasedSampler(new AlwaysOnSampler()))   // Lambda/X-Ray sampling rules decide via the trace header
                    .AddSource(SourceName)
                    .AddAWSInstrumentation()                                     // SQS, DynamoDB, X-Ray calls
                    .AddEntityFrameworkCoreInstrumentation();                    // SQL Server queries
                instrument?.Invoke(t);
                t.AddProcessor(sp => new BatchActivityExportProcessor(
                    new XRaySegmentExporter(serviceName, options, sp.GetRequiredService<ILoggerFactory>().CreateLogger("Oms.Tracing")),
                    scheduledDelayMilliseconds: 1000));
            });
        return services;
    }

    /// <summary>Creates the tracer (needed where the host is not started: Lambda events mode, batch jobs).</summary>
    public static void Start(IServiceProvider services) => services.GetService<TracerProvider>();

    /// <summary>Sends buffered spans now. Lambda freezes between invocations, so flush at the end of each one.</summary>
    public static void Flush(IServiceProvider services) => services.GetService<TracerProvider>()?.ForceFlush(3000);

    /// <summary>W3C traceparent of the current span (stored with outbox messages so consumers continue the trace).</summary>
    public static string? CurrentTraceParent() =>
        Activity.Current is { } a ? $"00-{a.TraceId.ToHexString()}-{a.SpanId.ToHexString()}-{(a.Recorded ? "01" : "00")}" : null;

    public static Activity? StartLinked(string name, ActivityKind kind, string? traceParent)
    {
        if (traceParent is not null && ActivityContext.TryParse(traceParent, null, out var parent))
            return Source.StartActivity(name, kind, parent);
        return Source.StartActivity(name, kind);
    }
}

/// <summary>
/// Converts finished spans to X-Ray segment documents and sends them with PutTraceSegments (no daemon or collector
/// needed). Entry spans (server, consumer, job) become segments named after the service; the others become subsegments:
/// AWS calls (namespace aws), SQL and HTTP calls (namespace remote).
/// </summary>
public sealed class XRaySegmentExporter(string serviceName, TracingOptions options, ILogger log) : BaseExporter<Activity>
{
    private readonly Lazy<IAmazonXRay> client = new(() => new AmazonXRayClient());

    public override ExportResult Export(in Batch<Activity> batch)
    {
        var docs = new List<string>();
        foreach (var activity in batch) docs.Add(ToDocument(activity));
        if (docs.Count == 0) return ExportResult.Success;

        if (string.Equals(options.Exporter, "Log", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var d in docs) log.LogInformation("X-Ray segment {Segment}", d);
            return ExportResult.Success;
        }

        using var _ = SuppressInstrumentationScope.Begin();   // don't trace our own PutTraceSegments calls
        try
        {
            foreach (var chunk in docs.Chunk(50))
            {
                var r = client.Value.PutTraceSegmentsAsync(new PutTraceSegmentsRequest { TraceSegmentDocuments = [.. chunk] }).GetAwaiter().GetResult();
                if (r.UnprocessedTraceSegments is { Count: > 0 } u)
                    log.LogWarning("X-Ray rejected {Count} segment(s): {Error}", u.Count, u[0].Message);
            }
            return ExportResult.Success;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Could not send {Count} segment(s) to X-Ray", docs.Count);
            return ExportResult.Failure;
        }
    }

    internal string ToDocument(Activity a)
    {
        var trace = a.TraceId.ToHexString();
        var start = a.StartTimeUtc.Subtract(DateTime.UnixEpoch).TotalSeconds;
        var isSegment = a.Kind is ActivityKind.Server or ActivityKind.Consumer || a.ParentSpanId == default;
        var tags = a.TagObjects.Where(t => t.Value is not null).ToDictionary(t => t.Key, t => t.Value!);
        string? Tag(params string[] keys) => keys.Select(k => tags.TryGetValue(k, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture) : null).FirstOrDefault(v => v is not null);

        var doc = new JsonObject
        {
            ["trace_id"] = $"1-{trace[..8]}-{trace[8..]}",
            ["id"] = a.SpanId.ToHexString(),
            ["start_time"] = Math.Round(start, 6),
            ["end_time"] = Math.Round(start + a.Duration.TotalSeconds, 6),
        };
        if (a.ParentSpanId != default) doc["parent_id"] = a.ParentSpanId.ToHexString();

        var status = int.TryParse(Tag("http.response.status_code", "http.status_code"), out var s) ? s : 0;
        var dbSystem = Tag("db.system", "db.system.name");
        var awsService = Tag("rpc.service", "aws.service");

        if (isSegment)
        {
            doc["name"] = serviceName;
            if (a.Kind != ActivityKind.Server) doc["annotations"] = new JsonObject { ["operation"] = Sanitize(a.DisplayName) };
        }
        else
        {
            doc["type"] = "subsegment";
            if (awsService is not null && Tag("rpc.system") == "aws-api")
            {
                doc["name"] = awsService;
                doc["namespace"] = "aws";
                doc["aws"] = new JsonObject { ["operation"] = Tag("rpc.method"), ["region"] = Tag("cloud.region", "aws.region") };
            }
            else if (dbSystem is not null)
            {
                var db = Tag("db.namespace", "db.name") ?? "database";
                var server = Tag("server.address", "peer.service") ?? "sql";
                doc["name"] = Sanitize($"{db}@{server}");
                doc["namespace"] = "remote";
                var sql = new JsonObject { ["database_type"] = "SQL Server", ["url"] = server };
                if (Tag("db.query.text", "db.statement") is { } q) sql["sanitized_query"] = q.Length > 1000 ? q[..1000] : q;
                doc["sql"] = sql;
            }
            else if (a.Kind == ActivityKind.Client && Tag("server.address", "net.peer.name") is { } host)
            {
                doc["name"] = Sanitize(host);
                doc["namespace"] = "remote";
            }
            else doc["name"] = Sanitize(a.DisplayName);
        }

        var method = Tag("http.request.method", "http.method");
        if (method is not null)
        {
            var http = new JsonObject { ["request"] = new JsonObject { ["method"] = method, ["url"] = Tag("url.full", "url.path", "http.route", "http.target") } };
            if (status > 0) http["response"] = new JsonObject { ["status"] = status };
            doc["http"] = http;
        }

        if (a.Status == ActivityStatusCode.Error || status >= 500) doc["fault"] = true;
        else if (status is >= 400 and < 500) doc[status == 429 ? "throttle" : "error"] = true;
        if (a.Status == ActivityStatusCode.Error && a.StatusDescription is { } why)
            doc["cause"] = new JsonObject { ["exceptions"] = new JsonArray(new JsonObject { ["message"] = why.Length > 500 ? why[..500] : why }) };

        var annotations = doc["annotations"] as JsonObject ?? new JsonObject();
        foreach (var (k, v) in tags.Where(t => t.Key.StartsWith(OmsTracing.AnnotationPrefix, StringComparison.Ordinal)))
            annotations[k[OmsTracing.AnnotationPrefix.Length..].Replace('.', '_')] = Convert.ToString(v, CultureInfo.InvariantCulture);
        if (annotations.Count > 0) doc["annotations"] = annotations;
        if (isSegment) doc["metadata"] = new JsonObject { ["default"] = new JsonObject { ["span"] = a.DisplayName } };

        return doc.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    /// <summary>X-Ray names allow letters, numbers, whitespace and _ . : / % &amp; # = + \ - @ (max 200).</summary>
    private static string Sanitize(string value)
    {
        var chars = value.Select(c => char.IsLetterOrDigit(c) || " _.:/%&#=+\\-@".Contains(c) ? c : '_').ToArray();
        var s = new string(chars);
        return s.Length > 200 ? s[..200] : s;
    }
}
