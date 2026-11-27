using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Amazon.Lambda.Core;
using Amazon.Lambda.RuntimeSupport;
using Amazon.Lambda.Serialization.SystemTextJson;
using Amazon.Lambda.SQSEvents;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Oms.Core.Data;
using Oms.Core.Domain;
using Oms.Core.Messaging;
using Oms.Core.Observability;
using Oms.Core.RateLimiting;
using OpenTelemetry.Trace;
using Oms.Core.Tenancy;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Oms.ServiceDefaults;

public static class Policies
{
    public const string BackOffice = nameof(BackOffice);
    public const string Customer = nameof(Customer);
}

public static class OmsClaims
{
    public const string UserId = "sub";
    public const string CustomerId = "cid";
    public const string Tenant = "tid";
    public const string Role = "role";
    public const string Name = "name";
    public const string Email = "email";
}

public class JwtOptions
{
    public string Issuer { get; set; } = "oms-auth";
    public string Audience { get; set; } = "oms";
    public string SigningKey { get; set; } = "";
    public int LifetimeMinutes { get; set; } = 480;

    public SymmetricSecurityKey Key()
    {
        if (Encoding.UTF8.GetByteCount(SigningKey) < 32)
            throw new InvalidOperationException("Jwt:SigningKey must be configured and at least 32 bytes long.");
        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey));
    }
}

public static class ServiceDefaultsExtensions
{
    private static bool OnLambda => Environment.GetEnvironmentVariable("AWS_LAMBDA_FUNCTION_NAME") is not null;
    private static bool HttpTransport(IConfiguration config) => !string.Equals(config["Messaging:Transport"], "Sqs", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Registers everything an OMS microservice with its own SQL database needs: the database
    /// (ConnectionStrings:{Service}), messaging (outbox + inbox + SQS/HTTP transport) and the common web defaults.
    /// </summary>
    public static WebApplicationBuilder AddOmsServiceDefaults<TContext>(this WebApplicationBuilder builder, string service)
        where TContext : OmsDbContextBase
    {
        var connectionString = OmsDatabase.ConnectionString(builder.Configuration, char.ToUpperInvariant(service[0]) + service[1..]);
        builder.Services.AddDbContext<TContext>(o => o.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(3)));
        builder.Services.AddOmsMessaging<TContext>(builder.Configuration);
        return builder.AddOmsServiceDefaults(service);
    }

    /// <summary>
    /// Common web defaults: Lambda (HTTP API) or Kestrel hosting, tenancy, JWT auth, ProblemDetails, Swagger and the
    /// local periodic-task runner. A service without a SQL database (Notifications) registers its own IEventProcessor.
    /// </summary>
    public static WebApplicationBuilder AddOmsServiceDefaults(this WebApplicationBuilder builder, string service)
    {
        var config = builder.Configuration;
        builder.Services.AddAWSLambdaHosting(LambdaEventSource.HttpApi);
        builder.Services.AddOmsTenancy();
        builder.Services.AddOmsRateLimiting(config);   // per IP, per tenant, per user (see RateLimitMiddleware)
        if (!OnLambda) builder.Services.AddHostedService<PeriodicTaskRunner>();

        // Distributed tracing to AWS X-Ray (OpenTelemetry): requests, SQL, SQS/DynamoDB calls, HTTP calls, events.
        builder.Services.AddOmsTracing(config, $"omsonaws-{service}", t => t
            .AddAspNetCoreInstrumentation(o =>
            {
                o.Filter = ctx => !(ctx.Request.Path.Value ?? "").Contains("/swagger", StringComparison.OrdinalIgnoreCase)
                    && !(ctx.Request.Path.Value ?? "").EndsWith("/health", StringComparison.OrdinalIgnoreCase);
                o.RecordException = true;
            })
            .AddHttpClientInstrumentation());

        builder.Services.AddControllers()
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddProblemDetails();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(o =>
        {
            o.SwaggerDoc("v1", new OpenApiInfo { Title = "OMS API", Version = "v1" });
            var bearer = new OpenApiSecurityScheme
            {
                Name = "Authorization",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Token from POST /api/auth/login (paste the token only, without 'Bearer ').",
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" },
            };
            o.AddSecurityDefinition("Bearer", bearer);
            o.AddSecurityRequirement(new OpenApiSecurityRequirement { [bearer] = Array.Empty<string>() });
            o.OperationFilter<TenantHeaderFilter>();
        });

        var jwt = config.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
        var key = jwt.Key();
        builder.Services.AddSingleton(jwt);
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = jwt.Issuer,
                ValidAudience = jwt.Audience,
                IssuerSigningKey = key,
                NameClaimType = OmsClaims.Name,
                RoleClaimType = OmsClaims.Role,
                ClockSkew = TimeSpan.FromMinutes(1),
            };
        });
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(Policies.BackOffice, p => p.RequireRole(nameof(UserRole.BackOffice)).RequireClaim(OmsClaims.Tenant))
            .AddPolicy(Policies.Customer, p => p.RequireRole(nameof(UserRole.Customer)).RequireClaim(OmsClaims.CustomerId).RequireClaim(OmsClaims.Tenant));

        return builder;
    }

    /// <summary>Error handling, tenant resolution, auth and endpoints. Every service lives under /api/{service}/.</summary>
    public static WebApplication UseOmsServiceDefaults<TContext>(this WebApplication app, string service) where TContext : OmsDbContextBase =>
        app.UseOmsServiceDefaults(service);

    public static WebApplication UseOmsServiceDefaults(this WebApplication app, string service)
    {
        // Lambda freezes the process after each response; MeaningfulTraceProcessor sends a kept trace as soon as its request ends.
        app.UseExceptionHandler(errorApp => errorApp.Run(async ctx =>
        {
            var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
            var (status, title) = ex switch
            {
                BusinessRuleException => (StatusCodes.Status400BadRequest, ex.Message),
                DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "The record was changed by someone else. Please retry."),
                _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred."),
            };
            if (status == StatusCodes.Status500InternalServerError)
                app.Logger.LogError(ex, "Unhandled error on {Path}", ctx.Request.Path);
            ctx.Response.StatusCode = status;
            await ctx.Response.WriteAsJsonAsync(new ProblemDetails { Status = status, Title = title },
                options: null, contentType: "application/problem+json");
        }));

        // Swagger lives under the service's own path (/api/{service}/swagger) because API Gateway and CloudFront
        // only forward /api/{service}/*. On by default; set Swagger__Enabled=false to turn it off.
        if (app.Configuration.GetValue("Swagger:Enabled", true))
        {
            var title = $"OMS {service} API";
            app.UseSwagger(o =>
            {
                o.RouteTemplate = $"api/{service}/swagger/{{documentName}}/swagger.json";
                o.PreSerializeFilters.Add((doc, _) => doc.Info.Title = title);
            });
            app.UseSwaggerUI(o =>
            {
                o.RoutePrefix = $"api/{service}/swagger";
                o.SwaggerEndpoint("v1/swagger.json", title);
                o.DocumentTitle = title;
            });
        }

        app.UseAuthentication();
        app.Use(TenantMiddleware);
        app.Use(RateLimitMiddleware);   // after the tenant and the sign-in token are known, before authorization
        app.UseAuthorization();
        app.MapControllers();

        var release = Environment.GetEnvironmentVariable("OMS_RELEASE") ?? "local";
        var tenants = Tenants.All.Select(t => t.Code).ToArray();
        // "caller" echoes back how the request reached this service (the caller's own address and headers), to check rate-limit IP detection.
        app.MapGet($"/api/{service}/health", (HttpContext ctx, RateLimitOptions rateLimit) => Results.Ok(new
        {
            service, status = "ok", release, tenants, time = DateTime.UtcNow,
            caller = new
            {
                ip = RateLimiter.ClientIp(ctx.Request.Headers["X-Forwarded-For"].FirstOrDefault(), ctx.Connection.RemoteIpAddress?.ToString(), rateLimit.ForwardedHops),
                forwardedFor = ctx.Request.Headers["X-Forwarded-For"].ToString(),
                connection = ctx.Connection.RemoteIpAddress?.ToString(),
                hops = rateLimit.ForwardedHops,
            },
        })).ExcludeFromDescription();

        // Local development: other services POST events here (on AWS they arrive through this service's SQS queue).
        if (HttpTransport(app.Configuration))
        {
            app.MapPost($"/api/{service}/internal/events", async (EventEnvelope[] batch, IEventProcessor processor, CancellationToken ct) =>
            {
                foreach (var e in batch) await processor.ProcessAsync(e, ct);
                return Results.Ok();
            }).ExcludeFromDescription();
        }
        return app;
    }

    /// <summary>
    /// Tenant of the request: the signed-in user's tenant claim, else the X-Oms-Tenant header (injected by the tenant's
    /// CloudFront distribution). A token used on another tenant's URL is refused. After the request, any events the
    /// request raised are sent (the outbox sweeper retries failures).
    /// </summary>
    private static async Task TenantMiddleware(HttpContext ctx, RequestDelegate next)
    {
        var path = ctx.Request.Path.Value ?? "";
        var exempt = path.EndsWith("/health", StringComparison.OrdinalIgnoreCase) || path.Contains("/swagger", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/internal/", StringComparison.OrdinalIgnoreCase);
        var claim = ctx.User.FindFirst(OmsClaims.Tenant)?.Value;
        var header = ctx.Request.Headers[Tenants.Header].FirstOrDefault();

        if (claim is not null && !string.IsNullOrEmpty(header) && !string.Equals(claim, header, StringComparison.OrdinalIgnoreCase))
        {
            await Problem(ctx, StatusCodes.Status403Forbidden, "This sign-in belongs to another client. Please sign in again.");
            return;
        }
        var code = claim ?? header;
        if (string.IsNullOrEmpty(code))
        {
            if (!exempt) { await Problem(ctx, StatusCodes.Status400BadRequest, $"Tenant missing: send the {Tenants.Header} header (ALC or ARC)."); return; }
            await next(ctx);
            return;
        }
        var tenant = Tenants.Find(code);
        if (tenant is null) { await Problem(ctx, StatusCodes.Status400BadRequest, $"Unknown tenant '{code}'."); return; }
        ctx.RequestServices.GetRequiredService<TenantContext>().Set(tenant.Code);
        System.Diagnostics.Activity.Current?.SetTag("oms.tenant", tenant.Code);   // X-Ray annotation: filter traces by tenant
        if (ctx.User.FindFirst(OmsClaims.Role)?.Value is { } role) System.Diagnostics.Activity.Current?.SetTag("oms.role", role);

        await next(ctx);

        if (ctx.RequestServices.GetService<IEventPublisher>() is { HasPending: true })
        {
            try { await ctx.RequestServices.GetRequiredService<IOutboxFlusher>().DispatchAsync(ct: ctx.RequestAborted); }
            catch (Exception ex)
            {
                ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Oms.Outbox")
                    .LogWarning(ex, "Outbox dispatch failed; the sweeper will retry");
            }
        }
    }

    /// <summary>
    /// Rate limits: per caller IP, per tenant and per signed-in user (writes and reads counted separately). Over a limit the
    /// request gets 429 with Retry-After; in Log mode it is only logged. Health, Swagger and internal calls are not counted.
    /// </summary>
    private static async Task RateLimitMiddleware(HttpContext ctx, RequestDelegate next)
    {
        var limiter = ctx.RequestServices.GetRequiredService<RateLimiter>();
        var path = ctx.Request.Path.Value ?? "";
        var method = ctx.Request.Method;
        if (!limiter.Options.Enabled || HttpMethods.IsOptions(method) || path.EndsWith("/health", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/swagger", StringComparison.OrdinalIgnoreCase) || path.Contains("/internal/", StringComparison.OrdinalIgnoreCase))
        {
            await next(ctx);
            return;
        }

        var ip = RateLimiter.ClientIp(ctx.Request.Headers["X-Forwarded-For"].FirstOrDefault(), ctx.Connection.RemoteIpAddress?.ToString(), limiter.Options.ForwardedHops);
        var tenant = ctx.RequestServices.GetRequiredService<TenantContext>().Tenant;
        var user = ctx.User.FindFirst(OmsClaims.UserId)?.Value;
        var write = !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method));

        var decision = await limiter.CheckAsync(ip, tenant, user, write, DateTimeOffset.UtcNow, ctx.RequestAborted);
        if (decision.Exceeded)
        {
            System.Diagnostics.Activity.Current?.SetTag("oms.rate_limited", decision.Scope);
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Oms.RateLimit").LogWarning(
                "Rate limit {Scope} ({Limit}/min) exceeded by {Ip} tenant {Tenant} user {User} on {Method} {Path}; {Action}",
                decision.Scope, decision.Limit, ip, tenant, user, method, path, limiter.Options.Enforce ? "rejected" : "log only, allowed");
            if (limiter.Options.Enforce)
            {
                ctx.Response.Headers["Retry-After"] = decision.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                ctx.Response.Headers["X-RateLimit-Scope"] = decision.Scope;
                await Problem(ctx, StatusCodes.Status429TooManyRequests,
                    $"Too many requests. Please try again in {decision.RetryAfterSeconds} seconds.");
                return;
            }
        }
        await next(ctx);
    }

    private static Task Problem(HttpContext ctx, int status, string title)
    {
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteAsJsonAsync(new ProblemDetails { Status = status, Title = title }, options: null, contentType: "application/problem+json");
    }

    /// <summary>
    /// Starts the service. The same Lambda package runs in two modes: the HTTP API (default) or, with
    /// OMS_LAMBDA_MODE=events, the SQS consumer for this service's queue. An empty batch (from the schedule) sweeps the outbox.
    /// </summary>
    public static Task RunOmsAsync<TContext>(this WebApplication app) where TContext : OmsDbContextBase => app.RunOmsAsync();

    public static async Task RunOmsAsync(this WebApplication app)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("OMS_LAMBDA_MODE"), "events", StringComparison.OrdinalIgnoreCase))
        {
            var services = app.Services;
            var log = services.GetRequiredService<ILoggerFactory>().CreateLogger("Oms.Events");
            var consumer = services.GetRequiredService<IEventProcessor>();
            OmsTracing.Start(services);   // the host is not started in this mode; create the tracer explicitly

            async Task<SQSBatchResponse> Handle(SQSEvent evt, ILambdaContext context)
            {
                var failures = new List<SQSBatchResponse.BatchItemFailure>();
                if (evt.Records is not { Count: > 0 })
                {
                    // Scheduled sweep: outbox re-send, saga timeouts and any other periodic work of this service.
                    foreach (var task in services.GetServices<IPeriodicTask>())
                    {
                        try { await task.RunAsync(CancellationToken.None); }
                        catch (Exception ex) { log.LogError(ex, "Periodic task {Task} failed", task.GetType().Name); }
                    }
                    OmsTracing.Flush(services);
                    return new SQSBatchResponse(failures);
                }
                foreach (var record in evt.Records)
                {
                    try
                    {
                        var envelope = JsonSerializer.Deserialize<EventEnvelope>(record.Body, EventJson.Options)
                            ?? throw new InvalidOperationException("Empty message body.");
                        await consumer.ProcessAsync(envelope, CancellationToken.None);
                    }
                    catch (Exception ex)
                    {
                        log.LogError(ex, "Failed to process SQS message {MessageId}; it will be retried", record.MessageId);
                        failures.Add(new SQSBatchResponse.BatchItemFailure { ItemIdentifier = record.MessageId });
                    }
                }
                OmsTracing.Flush(services);
                return new SQSBatchResponse(failures);
            }

            await LambdaBootstrapBuilder.Create<SQSEvent, SQSBatchResponse>(Handle, new DefaultLambdaJsonSerializer()).Build().RunAsync();
            return;
        }
        await app.RunAsync();
    }

    public static int UserId(this ClaimsPrincipal user) => int.Parse(user.FindFirstValue(OmsClaims.UserId)!);

    public static int CustomerId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(OmsClaims.CustomerId), out var id) ? id : throw new BusinessRuleException("Not a customer account.");
}

/// <summary>Documents the tenant header in Swagger (filled in automatically when called through a tenant's portal URL).</summary>
internal sealed class TenantHeaderFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = Tenants.Header,
            In = ParameterLocation.Header,
            Required = false,
            Description = "Tenant code: ALC (Alpha Capital) or ARC (Al Rajhi Capital). Set automatically when called through a tenant's portal URL.",
            Schema = new OpenApiSchema { Type = "string" },
        });
    }
}
