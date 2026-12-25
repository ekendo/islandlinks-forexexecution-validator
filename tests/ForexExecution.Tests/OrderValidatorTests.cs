using ForexExecution.Domain;
using Xunit;

namespace ForexExecution.Tests;

public sealed class OrderValidatorTests
{
    private static readonly ForexOrder Buy = new("EURUSD", OrderDirection.Buy,
        1.10m, 1.09m, 1.12m, "USD", 10_000m, 100m);

    private readonly OrderValidator validator = new(new RiskLimits(2m));

    [Fact]
    public void Buy_computes_base_units_and_account_currency_risk()
    {
        var result = validator.Validate(Buy);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Equal(new PositionSizing(10_000m, 0.01m, 0.01m, 100m, 200m), result.Sizing);
    }

    [Fact]
    public void Sell_converts_quote_currency_and_rounds_down()
    {
        var sell = new ForexOrder("USDJPY", OrderDirection.Sell,
            150m, 151m, 148m, "USD", 10_000m, 100m, 0.007m);

        var result = validator.Validate(sell);

        Assert.True(result.IsValid);
        Assert.Equal(new PositionSizing(14_285m, 1m, 0.007m, 99.995m, 200m), result.Sizing);
    }

    [Fact]
    public void Allows_risk_equal_to_configured_cap()
    {
        Assert.True(validator.Validate(Buy with { ProposedRisk = 200m }).IsValid);
    }

    [Fact]
    public void Applies_configured_cap()
    {
        var strictValidator = new OrderValidator(new RiskLimits(0.5m));

        AssertError(strictValidator.Validate(Buy), "proposedRisk", "risk_limit_exceeded");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Rejects_invalid_risk_configuration(int percent)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OrderValidator(new RiskLimits(percent)));
    }

    [Theory]
    [InlineData(OrderDirection.Buy)]
    [InlineData(OrderDirection.Sell)]
    public void Rejects_stop_and_target_on_wrong_sides(OrderDirection direction)
    {
        var order = direction == OrderDirection.Buy
            ? Buy with { StopLoss = 1.11m, TakeProfit = 1.08m }
            : Buy with { Direction = direction };

        var result = validator.Validate(order);

        AssertError(result, "stopLoss", "invalid_stop_side");
        AssertError(result, "takeProfit", "invalid_target_side");
    }

    [Fact]
    public void Rejects_stop_and_target_equal_to_entry()
    {
        var result = validator.Validate(Buy with { StopLoss = Buy.EntryPrice, TakeProfit = Buy.EntryPrice });

        AssertError(result, "stopLoss", "invalid_stop_side");
        AssertError(result, "takeProfit", "invalid_target_side");
    }

    [Fact]
    public void Rejects_invalid_symbol_currency_direction_and_nonpositive_values()
    {
        var result = validator.Validate(new("USDUSD", (OrderDirection)99, 0, 0, 0, "US", 0, 0, null, 0));

        AssertError(result, "symbol", "invalid_symbol");
        AssertError(result, "accountCurrency", "invalid_currency");
        AssertError(result, "direction", "invalid_direction");
        foreach (var field in new[] { "entryPrice", "stopLoss", "takeProfit", "accountEquity", "proposedRisk", "proposedPositionUnits" })
            AssertError(result, field, "must_be_positive");
    }

    [Fact]
    public void Requires_cross_currency_rate_and_rejects_nonidentity_same_currency_rate()
    {
        AssertError(validator.Validate(Buy with { AccountCurrency = "CAD" }),
            "quoteToAccountRate", "invalid_conversion_rate");
        AssertError(validator.Validate(Buy with { QuoteToAccountRate = 2m }),
            "quoteToAccountRate", "invalid_conversion_rate");
    }

    [Fact]
    public void Validates_explicit_fractional_size()
    {
        var accepted = validator.Validate(Buy with { ProposedPositionUnits = 9000.5m });
        var rejected = validator.Validate(Buy with { ProposedPositionUnits = 10_000.01m });

        Assert.True(accepted.IsValid);
        Assert.Equal(90.005m, accepted.Sizing!.EstimatedRisk);
        AssertError(rejected, "proposedPositionUnits", "size_exceeds_risk");
    }

    [Fact]
    public void Rejects_budget_too_small_for_automatic_sizing()
    {
        AssertError(validator.Validate(Buy with { ProposedRisk = 0.001m }),
            "proposedPositionUnits", "size_below_precision");
    }

    [Fact]
    public void Returns_structured_error_on_decimal_overflow()
    {
        var order = Buy with { AccountCurrency = "CAD", EntryPrice = 10m, TakeProfit = 11m,
            QuoteToAccountRate = decimal.MaxValue };

        AssertError(validator.Validate(order), "proposedPositionUnits", "sizing_out_of_range");
    }

    private static void AssertError(OrderValidationResult result, string field, string code)
    {
        Assert.False(result.IsValid);
        Assert.Null(result.Sizing);
        Assert.Contains(result.Errors, error => error.Field == field && error.Code == code);
    }
}
