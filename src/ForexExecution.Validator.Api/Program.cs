using System.Globalization;
using System.Text.Json;
using System.Threading.RateLimiting;
using FastEndpoints;
using ForexExecution.Domain;
using Microsoft.AspNetCore.RateLimiting;

namespace ForexExecution.Validator.Api;

public sealed class Program
{
    private const int RequestBodyLimit = 2048;
    internal const string TradeLimit = "trade-check";

    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = RequestBodyLimit);
        builder.Services.AddFastEndpoints(options =>
        {
            options.DisableAutoDiscovery = true;
            options.Assemblies = [typeof(Program).Assembly];
        });
        builder.Services.AddSingleton(services =>
        {
            var cap = services.GetRequiredService<IConfiguration>().GetValue<decimal?>("Risk:MaxRiskPercent")
                ?? throw new InvalidOperationException("Configure Risk:MaxRiskPercent.");
            return new RiskLimits(cap);
        });
        builder.Services.AddSingleton(services => new OrderValidator(services.GetRequiredService<RiskLimits>()));
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddFixedWindowLimiter(TradeLimit, limit => ConfigureLimit(limit, 60));
            options.AddFixedWindowLimiter("readiness", limit => ConfigureLimit(limit, 240));
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                    context.HttpContext.Response.Headers.RetryAfter =
                        Math.Ceiling(retry.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                return ValueTask.CompletedTask;
            };
        });

        var app = builder.Build();
        _ = app.Services.GetRequiredService<OrderValidator>();
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (context.Request.ContentLength > RequestBodyLimit)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }

            try
            {
                await next(context);
            }
            catch (JsonException) when (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
            }
            catch (BadHttpRequestException error) when (!context.Response.HasStarted)
            {
                context.Response.StatusCode = error.StatusCode;
            }
        });
        app.UseRouting();
        app.UseRateLimiter();
        app.MapGet("/ready", (RiskLimits limits) => new
        {
            Service = "ForexExecution.Validator",
            Version = 1,
            Status = "ready",
            StrategyVersion = 1,
            limits.MaxRiskPercent
        }).RequireRateLimiting("readiness");
        app.UseFastEndpoints();
        app.Run();
    }

    private static void ConfigureLimit(FixedWindowRateLimiterOptions options, int requests)
    {
        options.PermitLimit = requests;
        options.Window = TimeSpan.FromMinutes(1);
        options.QueueLimit = 0;
    }
}
