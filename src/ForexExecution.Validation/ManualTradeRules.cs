namespace ForexExecution.Domain;

public sealed record ManualTradeRules(decimal? MaxRiskPercent, decimal? MinRewardToRisk)
{
    public OrderValidationResult Apply(ForexOrder order, OrderValidationResult baseline, RiskLimits limits)
    {
        var errors = new List<OrderValidationIssue>(baseline.Errors);
        if (MaxRiskPercent is { } risk && (!IsSupported(risk) || risk > limits.MaxRiskPercent))
            errors.Add(new("strategy", "invalid_strategy_risk_cap",
                $"Strategy risk must be at least 0.0001 with up to four decimal places and at most the server cap ({limits.MaxRiskPercent}%)."));
        if (MinRewardToRisk is { } reward && !IsSupported(reward))
            errors.Add(new("strategy", "invalid_strategy_reward_to_risk",
                "Minimum reward-to-risk must be from 0.0001 to 100 with up to four decimal places."));

        if (errors.Count > 0)
            return new(false, errors);

        if (MaxRiskPercent is { } cap && order.ProposedRisk > order.AccountEquity * (cap / 100m))
            errors.Add(new("proposedRisk", "strategy_risk_limit_exceeded",
                "Planned risk exceeds the active strategy's share of account equity."));
        if (MinRewardToRisk is { } minimum && BelowMinimum(order, baseline.Sizing!.StopDistance, minimum))
            errors.Add(new("takeProfit", "strategy_reward_to_risk_below_minimum",
                "The take-profit distance is too small for the active strategy's minimum reward-to-risk ratio."));

        return errors.Count == 0 ? baseline : new(false, errors);
    }

    private static bool IsSupported(decimal value) =>
        value is >= 0.0001m and <= 100m && decimal.Round(value, 4) == value;

    private static bool BelowMinimum(ForexOrder order, decimal stopDistance, decimal minimum)
    {
        try
        {
            return Math.Abs(order.TakeProfit - order.EntryPrice) < stopDistance * minimum;
        }
        catch (OverflowException)
        {
            return true;
        }
    }
}
