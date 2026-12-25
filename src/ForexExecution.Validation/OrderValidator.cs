namespace ForexExecution.Domain;

public sealed class OrderValidator
{
    private readonly RiskLimits limits;

    public OrderValidator(RiskLimits limits)
    {
        if (limits.MaxRiskPercent is <= 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(limits), "MaxRiskPercent must be greater than 0 and at most 100.");

        this.limits = limits;
    }

    public OrderValidationResult Validate(ForexOrder order)
    {
        var errors = new List<OrderValidationIssue>();
        var symbol = order.Symbol?.Trim().ToUpperInvariant();
        var accountCurrency = order.AccountCurrency?.Trim().ToUpperInvariant();
        if (!IsCurrencyCodePair(symbol))
            errors.Add(new("symbol", "invalid_symbol", "Use six letters for distinct base and quote currency codes, such as EURUSD."));
        if (!IsCurrencyCode(accountCurrency))
            errors.Add(new("accountCurrency", "invalid_currency", "Use a three-letter account currency code."));
        if (order.Direction is not (OrderDirection.Buy or OrderDirection.Sell))
            errors.Add(new("direction", "invalid_direction", "Use buy or sell."));

        RequirePositive(order.EntryPrice, "entryPrice", errors);
        RequirePositive(order.StopLoss, "stopLoss", errors);
        RequirePositive(order.TakeProfit, "takeProfit", errors);
        RequirePositive(order.AccountEquity, "accountEquity", errors);
        RequirePositive(order.ProposedRisk, "proposedRisk", errors);
        if (order.ProposedPositionUnits is { } proposedUnits)
            RequirePositive(proposedUnits, "proposedPositionUnits", errors);

        if (errors.Count > 0)
            return new(false, errors);

        var isBuy = order.Direction == OrderDirection.Buy;
        if (isBuy ? order.StopLoss >= order.EntryPrice : order.StopLoss <= order.EntryPrice)
            errors.Add(new("stopLoss", "invalid_stop_side", "A buy stop-loss must be below entry and a sell stop-loss must be above entry."));
        if (isBuy ? order.TakeProfit <= order.EntryPrice : order.TakeProfit >= order.EntryPrice)
            errors.Add(new("takeProfit", "invalid_target_side", "A buy take-profit must be above entry and a sell take-profit must be below entry."));

        var sameCurrency = symbol![3..] == accountCurrency;
        var conversionRate = order.QuoteToAccountRate ?? (sameCurrency ? 1m : 0m);
        if (conversionRate <= 0 || (sameCurrency && conversionRate != 1))
            errors.Add(new("quoteToAccountRate", "invalid_conversion_rate",
                "Provide a positive quote-to-account rate when currencies differ. For matching currencies, omit the rate or use 1."));

        var riskLimit = order.AccountEquity * (limits.MaxRiskPercent / 100m);
        if (order.ProposedRisk > riskLimit)
            errors.Add(new("proposedRisk", "risk_limit_exceeded", "Proposed risk exceeds the configured share of account equity."));

        if (errors.Count > 0)
            return new(false, errors);

        try
        {
            var stopDistance = Math.Abs(order.EntryPrice - order.StopLoss);
            var riskPerUnit = stopDistance * conversionRate;
            if (riskPerUnit <= 0)
                return SizingError("risk_below_precision", "Risk per unit is below decimal precision.");

            // Use whole base units for automatic sizing. An explicit size can use fractional units.
            var units = order.ProposedPositionUnits ?? decimal.Floor(order.ProposedRisk / riskPerUnit);
            var estimatedRisk = units * riskPerUnit;
            // Decimal division can round up to a whole unit near an integer boundary.
            if (order.ProposedPositionUnits is null && estimatedRisk > order.ProposedRisk)
            {
                units -= 1;
                estimatedRisk = units * riskPerUnit;
            }

            if (units <= 0 || estimatedRisk <= 0)
                return SizingError("size_below_precision", "The risk budget cannot size a whole unit, or the requested size has risk below decimal precision.");
            if (estimatedRisk > order.ProposedRisk)
                return SizingError("size_exceeds_risk", "The position size exceeds the proposed risk budget.");

            return new(true, [], new(units, stopDistance, riskPerUnit, estimatedRisk, riskLimit));
        }
        catch (OverflowException)
        {
            return SizingError("sizing_out_of_range", "The position sizing inputs exceed the supported decimal range.");
        }
    }

    private static OrderValidationResult SizingError(string code, string message) =>
        new(false, [new("proposedPositionUnits", code, message)]);

    private static void RequirePositive(decimal value, string field, List<OrderValidationIssue> errors)
    {
        if (value <= 0)
            errors.Add(new(field, "must_be_positive", "Value must be greater than zero."));
    }

    private static bool IsCurrencyCode(string? code) =>
        code is { Length: 3 } && code.All(character => character is >= 'A' and <= 'Z');

    private static bool IsCurrencyCodePair(string? symbol) =>
        symbol is { Length: 6 } && IsCurrencyCode(symbol[..3]) &&
        IsCurrencyCode(symbol[3..]) && symbol[..3] != symbol[3..];
}
