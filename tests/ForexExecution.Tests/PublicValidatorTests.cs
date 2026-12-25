using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Net.Http.Json;
using ForexExecution.Domain;
using PublicProgram = ForexExecution.Validator.Api.Program;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ForexExecution.Tests;

public sealed class PublicValidatorTests : IClassFixture<WebApplicationFactory<PublicProgram>>
{
    private readonly WebApplicationFactory<PublicProgram> host;
    private readonly HttpClient client;

    public PublicValidatorTests(WebApplicationFactory<PublicProgram> factory)
    {
        host = factory.WithWebHostBuilder(_ => { });
        client = host.CreateClient();
    }

    [Theory]
    [InlineData("buy", "1.0900", "1.1200", 10000)]
    [InlineData("sell", "1.1100", "1.0800", 10000)]
    [InlineData("buy", "1.0930", "1.1200", 14285)]
    public async Task Validates_both_sides_and_sizes_whole_base_units(string side, string stop, string target, int units)
    {
        var result = await Check(Trade() with
        {
            Direction = side,
            StopLoss = decimal.Parse(stop, System.Globalization.CultureInfo.InvariantCulture),
            TakeProfit = decimal.Parse(target, System.Globalization.CultureInfo.InvariantCulture)
        });

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        var sizing = Assert.IsType<PositionSizing>(result.Sizing);
        Assert.Equal(units, sizing.PositionUnits);
        Assert.Equal(units * sizing.StopDistance, sizing.EstimatedRisk);
    }

    [Theory]
    [InlineData("buy", "1.1100", "1.1200")]
    [InlineData("sell", "1.0900", "1.0800")]
    public async Task Rejects_wrong_side_stops(string direction, string stop, string target)
    {
        var result = await Check(Trade() with
        {
            Direction = direction,
            StopLoss = decimal.Parse(stop, System.Globalization.CultureInfo.InvariantCulture),
            TakeProfit = decimal.Parse(target, System.Globalization.CultureInfo.InvariantCulture)
        });

        Assert.False(result.IsValid);
        Assert.Null(result.Sizing);
        Assert.Contains(result.Errors, issue => issue.Code == "invalid_stop_side");
    }

    [Fact]
    public async Task Rejects_nonpositive_values_and_requires_take_profit()
    {
        var result = await Check(Trade() with { EntryPrice = 0, TakeProfit = 0, AccountEquity = -1, ProposedRisk = 0 });
        Assert.False(result.IsValid);
        Assert.Null(result.Sizing);
        Assert.Equal(new[] { "entryPrice", "takeProfit", "accountEquity", "proposedRisk" },
            result.Errors.Select(issue => issue.Field));
    }

    [Fact]
    public async Task Rejects_risk_above_configured_limit()
    {
        var result = await Check(Trade() with { ProposedRisk = 201m });
        Assert.False(result.IsValid);
        Assert.Null(result.Sizing);
        Assert.Contains(result.Errors, issue => issue.Code == "risk_limit_exceeded");
    }

    [Fact]
    public async Task Restricts_the_symbol_and_account_currency()
    {
        var result = await Check(Trade() with { Symbol = "GBPUSD", AccountCurrency = "EUR" });
        Assert.False(result.IsValid);
        Assert.Null(result.Sizing);
        Assert.Equal(new[] { "unsupported_symbol", "unsupported_currency" }, result.Errors.Select(issue => issue.Code));
    }

    [Fact]
    public async Task Public_host_registers_only_readiness_and_validation()
    {
        var routes = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
        Assert.Equal(new[] { "/orders/validate", "/ready" }, routes.Select(route => route.RoutePattern.RawText).Order());

        foreach (var path in new[] { "/test-breakout/", "/test-breakout/biquote" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync("/test-breakout/go", new { source = "saved" })).StatusCode);
    }

    [Fact]
    public async Task Readiness_reports_the_same_effective_cap_as_validation()
    {
        using var customHost = host.WithWebHostBuilder(web =>
            web.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Risk:MaxRiskPercent"] = "0.75" })));
        using var customClient = customHost.CreateClient();
        using var readiness = await customClient.GetAsync("/ready");
        readiness.EnsureSuccessStatusCode();
        Assert.True(readiness.Headers.CacheControl?.NoStore);
        var payload = await readiness.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ForexExecution.Validator", payload.GetProperty("service").GetString());
        Assert.Equal(1, payload.GetProperty("version").GetInt32());
        Assert.Equal(1, payload.GetProperty("strategyVersion").GetInt32());
        Assert.Equal("ready", payload.GetProperty("status").GetString());
        Assert.Equal(0.75m, payload.GetProperty("maxRiskPercent").GetDecimal());

        using var response = await customClient.PostAsJsonAsync("/orders/validate", Trade());
        var result = Assert.IsType<OrderValidationResult>(await response.Content.ReadFromJsonAsync<OrderValidationResult>());
        Assert.Contains(result.Errors, issue => issue.Code == "risk_limit_exceeded");
    }

    [Fact]
    public async Task Rejects_an_oversized_body_before_validation()
    {
        using var body = new StringContent(new string('x', 2049), Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("/orders/validate", body);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Trade_rate_limit_rejects_excess_requests_and_leaves_readiness_available()
    {
        for (var request = 0; request < 60; request++)
        {
            using var accepted = await client.PostAsJsonAsync("/orders/validate", Trade());
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        }

        using var limited = await client.PostAsJsonAsync("/orders/validate", Trade());
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        using var ready = await client.GetAsync("/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public async Task Accepted_and_malformed_trade_inputs_are_absent_from_server_logs()
    {
        using var logger = new RecordingLogger();
        using var loggingHost = host.WithWebHostBuilder(web =>
            web.ConfigureLogging(logging =>
            {
                logging.ClearProviders();
                logging.SetMinimumLevel(LogLevel.Trace);
                logging.AddProvider(logger);
            }));
        using var loggingClient = loggingHost.CreateClient();
        using var valid = await loggingClient.PostAsJsonAsync("/orders/validate", Trade() with { AccountEquity = 12345.67891m });
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);

        using var body = new StringContent("""{"entryPrice":"trade-body-marker"}""", Encoding.UTF8, "application/json");
        using var invalid = await loggingClient.PostAsync("/orders/validate", body);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.NotEmpty(logger.Messages);
        Assert.DoesNotContain(logger.Messages, message => message.Contains("12345.67891") || message.Contains("trade-body-marker"));
    }

    private sealed class RecordingLogger : ILoggerProvider, ILogger
    {
        public ConcurrentBag<string> Messages { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Dispose() { }

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception) + exception);
    }

    private async Task<OrderValidationResult> Check(TradeRequest trade)
    {
        using var response = await client.PostAsJsonAsync("/orders/validate", trade);
        response.EnsureSuccessStatusCode();
        return Assert.IsType<OrderValidationResult>(await response.Content.ReadFromJsonAsync<OrderValidationResult>());
    }

    [Theory]
    [InlineData("buy", "1.125", "1.120")]
    [InlineData("sell", "1.075", "1.080")]
    public async Task Validates_imported_rules_with_server_sizing(string side, string validTarget, string invalidTarget)
    {
        var trade = Trade() with
        {
            Direction = side,
            StopLoss = side == "buy" ? 1.09m : 1.11m,
            TakeProfit = decimal.Parse(validTarget, System.Globalization.CultureInfo.InvariantCulture)
        };
        const string rules = """{"version":1,"type":"manual-trade","symbol":"EURUSD","maxRiskPercent":1,"minRewardToRisk":2.5}""";
        var passed = await CheckStrategy(trade, rules);
        Assert.True(passed.IsValid);
        Assert.Equal(10_000m, passed.Sizing!.PositionUnits);

        var changedTarget = trade with
        {
            TakeProfit = decimal.Parse(invalidTarget, System.Globalization.CultureInfo.InvariantCulture)
        };
        Assert.True((await Check(changedTarget)).IsValid);
        var failed = await CheckStrategy(changedTarget, rules);
        Assert.False(failed.IsValid);
        Assert.Null(failed.Sizing);
        Assert.Contains(failed.Errors, issue => issue.Code == "strategy_reward_to_risk_below_minimum");

        var aboveStrategyRisk = await CheckStrategy(trade with { ProposedRisk = 101m }, rules);
        Assert.Contains(aboveStrategyRisk.Errors, issue => issue.Code == "strategy_risk_limit_exceeded");
    }

    [Theory]
    [InlineData("null", "invalid_strategy")]
    [InlineData("""{"version":2,"type":"manual-trade","symbol":"EURUSD","maxRiskPercent":1,"minRewardToRisk":null}""", "invalid_strategy")]
    [InlineData("""{"version":1,"type":"manual-trade","symbol":"EURUSD","maxRiskPercent":3,"minRewardToRisk":null}""", "invalid_strategy_risk_cap")]
    [InlineData("""{"version":1,"type":"manual-trade","symbol":"EURUSD","maxRiskPercent":1,"minRewardToRisk":0.00001}""", "invalid_strategy_reward_to_risk")]
    [InlineData("""{"version":1,"type":"manual-trade","symbol":"EURUSD","maxRiskPercent":1,"minRewardToRisk":null,"accountEquity":10000}""", "invalid_strategy")]
    [InlineData("""{"version":1,"version":1,"type":"manual-trade","symbol":"EURUSD","maxRiskPercent":1,"minRewardToRisk":null}""", "invalid_strategy")]
    [InlineData("""{"version":1,"type":"manual-trade","symbol":"EURUSD","maxRiskPercent":1}""", "invalid_strategy")]
    public async Task Rejects_invalid_or_unsupported_manual_strategy(string rules, string code)
    {
        var result = await CheckStrategy(Trade(), rules);
        Assert.False(result.IsValid);
        Assert.Null(result.Sizing);
        Assert.Contains(result.Errors, issue => issue.Code == code);
    }

    private async Task<OrderValidationResult> CheckStrategy(TradeRequest trade, string rules)
    {
        var body = JsonSerializer.SerializeToNode(trade, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        body["strategy"] = System.Text.Json.Nodes.JsonNode.Parse(rules);
        using var response = await client.PostAsJsonAsync("/orders/validate", body);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<OrderValidationResult>())!;
    }

    private static TradeRequest Trade() => new("EURUSD", "buy", 1.1000m, 1.0900m, 1.1200m, "USD", 10_000m, 100m);

    private sealed record TradeRequest(string Symbol, string Direction, decimal EntryPrice, decimal StopLoss,
        decimal TakeProfit, string AccountCurrency, decimal AccountEquity, decimal ProposedRisk);
}
