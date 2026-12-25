using System.Text.Json;
using System.Text.Json.Serialization;
using FastEndpoints;
using ForexExecution.Domain;

namespace ForexExecution.Validator.Api;

public sealed class ValidateOrderEndpoint(OrderValidator validator, RiskLimits limits)
    : Endpoint<ValidateOrderRequest, OrderValidationResult>
{
    public override void Configure()
    {
        Post("/orders/validate");
        Options(builder => builder.RequireRateLimiting(Program.TradeLimit));
        AllowAnonymous();
    }

    public override async Task HandleAsync(ValidateOrderRequest request, CancellationToken ct)
    {
        var errors = new List<OrderValidationIssue>();
        if (!string.Equals(request.Symbol?.Trim(), "EURUSD", StringComparison.OrdinalIgnoreCase))
            errors.Add(new("symbol", "unsupported_symbol", "Enter an EUR/USD trade."));
        if (!string.Equals(request.AccountCurrency?.Trim(), "USD", StringComparison.OrdinalIgnoreCase))
            errors.Add(new("accountCurrency", "unsupported_currency", "Only USD accounts are supported."));

        if (errors.Count > 0)
        {
            await Send.OkAsync(new(false, errors), ct);
            return;
        }

        var direction = request.Direction?.Trim().ToLowerInvariant() switch
        {
            "buy" => OrderDirection.Buy,
            "sell" => OrderDirection.Sell,
            _ => (OrderDirection)0
        };
        var order = new ForexOrder("EURUSD", direction, request.EntryPrice, request.StopLoss,
            request.TakeProfit, "USD", request.AccountEquity, request.ProposedRisk);
        var baseline = validator.Validate(order);
        if (request.Strategy.ValueKind == JsonValueKind.Undefined)
        {
            await Send.OkAsync(baseline, ct);
            return;
        }

        if (!TryReadStrategy(request.Strategy, out var rules))
        {
            await Send.OkAsync(new(false, [new("strategy", "invalid_strategy",
                "Expected a version 1 EURUSD manual-trade strategy with supported numeric rules or null.")]), ct);
            return;
        }

        await Send.OkAsync(rules.Apply(order, baseline, limits), ct);
    }

    private static bool TryReadStrategy(JsonElement json, out ManualTradeRules rules)
    {
        rules = new(null, null);
        if (json.ValueKind != JsonValueKind.Object)
            return false;

        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in json.EnumerateObject())
            if (!fields.TryAdd(property.Name, property.Value))
                return false;

        if (fields.Count != 5 ||
            !fields.TryGetValue("version", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out var number) || number != 1 ||
            !IsString(fields, "type", "manual-trade") || !IsString(fields, "symbol", "EURUSD") ||
            !TryReadRule(fields, "maxRiskPercent", out var maxRisk) ||
            !TryReadRule(fields, "minRewardToRisk", out var minReward))
            return false;

        rules = new(maxRisk, minReward);
        return true;
    }

    private static bool IsString(Dictionary<string, JsonElement> fields, string key, string value) =>
        fields.TryGetValue(key, out var element) && element.ValueKind == JsonValueKind.String &&
        element.GetString() == value;

    private static bool TryReadRule(Dictionary<string, JsonElement> fields, string key, out decimal? rule)
    {
        rule = null;
        if (!fields.TryGetValue(key, out var value))
            return false;
        if (value.ValueKind == JsonValueKind.Null)
            return true;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var number))
            return false;

        rule = number;
        return true;
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ValidateOrderRequest
{
    public string? Symbol { get; init; }
    public string? Direction { get; init; }
    public decimal EntryPrice { get; init; }
    public decimal StopLoss { get; init; }
    public decimal TakeProfit { get; init; }
    public string? AccountCurrency { get; init; }
    public decimal AccountEquity { get; init; }
    public decimal ProposedRisk { get; init; }
    public JsonElement Strategy { get; init; }
}
