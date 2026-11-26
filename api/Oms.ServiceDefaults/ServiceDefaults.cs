using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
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
    /// <summary>Registers everything an OMS microservice needs. Runs on Lambda (HTTP API) or locally on Kestrel.</summary>
    public static WebApplicationBuilder AddOmsServiceDefaults(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        builder.Services.AddAWSLambdaHosting(LambdaEventSource.HttpApi);

        var connectionString = OmsDatabase.ConnectionString(config.GetConnectionString("OmsDb"), config["Database:Password"]);
        builder.Services.AddDbContext<OmsDbContext>(o => o.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(3)));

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
            .AddPolicy(Policies.BackOffice, p => p.RequireRole(nameof(UserRole.BackOffice)))
            .AddPolicy(Policies.Customer, p => p.RequireRole(nameof(UserRole.Customer)).RequireClaim(OmsClaims.CustomerId));

        return builder;
    }

    /// <summary>Error handling, auth and endpoints. Every service lives under /api/{service}/ and exposes /api/{service}/health.</summary>
    public static WebApplication UseOmsServiceDefaults(this WebApplication app, string service)
    {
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
        app.UseAuthorization();
        app.MapControllers();
        var release = Environment.GetEnvironmentVariable("OMS_RELEASE") ?? "local";
        app.MapGet($"/api/{service}/health", () => Results.Ok(new { service, status = "ok", release, time = DateTime.UtcNow }));
        return app;
    }

    public static int UserId(this ClaimsPrincipal user) => int.Parse(user.FindFirstValue(OmsClaims.UserId)!);

    public static int CustomerId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(OmsClaims.CustomerId), out var id) ? id : throw new BusinessRuleException("Not a customer account.");
}
