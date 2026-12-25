namespace ForexExecution.Domain;

public enum OrderDirection
{
    Buy = 1,
    Sell = 2
}

public sealed record ForexOrder(
    string? Symbol,
    OrderDirection Direction,
    decimal EntryPrice,
    decimal StopLoss,
    decimal TakeProfit,
    string? AccountCurrency,
    decimal AccountEquity,
    decimal ProposedRisk,
    decimal? QuoteToAccountRate = null,
    decimal? ProposedPositionUnits = null);

public sealed record RiskLimits(decimal MaxRiskPercent);

public sealed record OrderValidationIssue(string Field, string Code, string Message);

public sealed record PositionSizing(
    decimal PositionUnits,
    decimal StopDistance,
    decimal RiskPerUnit,
    decimal EstimatedRisk,
    decimal RiskBudgetLimit);

public sealed record OrderValidationResult(
    bool IsValid,
    IReadOnlyList<OrderValidationIssue> Errors,
    PositionSizing? Sizing = null);
