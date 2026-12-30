using FluentAssertions;
using Materia.Application.Contracts.Ai;
using Materia.Application.Services;

namespace Materia.Tests.Ai;

public class AiCostCalculatorTests
{
    private static AiUsageEntry DeepSeek(AiOutcome outcome = AiOutcome.Succeeded) => new(
        AiFeature.VoiceParsing, AiProvider.DeepSeek, "deepseek-v4-flash", outcome,
        InputTokens: 300, CachedInputTokens: 100, OutputTokens: 500);

    private static AiUsageEntry Audio(decimal seconds) => new(
        AiFeature.VoiceTranscription, AiProvider.Groq, "whisper-large-v3-turbo", AiOutcome.Succeeded,
        AudioSeconds: seconds);

    [Fact]
    public void Calculate_DeepSeekTokens_PricesCachedUncachedAndOutputSeparately()
    {
        var cost = AiCostCalculator.Calculate(DeepSeek(), AiTestHost.Prices(usdToIdr: 16_500m));

        cost.Usd.Should().Be(0.0006906m);
        cost.Idr.Should().Be(0.0006906m * 16_500m);
    }

    [Fact]
    public void Calculate_Price_IsTheUnroundedCostTimesTheMultiplier()
    {
        var cost = AiCostCalculator.Calculate(DeepSeek(), AiTestHost.Prices(priceMultiplier: 1.5m));

        // 11.3949 rupiah has not been rounded before multiplying.
        cost.Idr.Should().Be(11.3949m);
        cost.PriceIdr.Should().Be(17.09235m);
        cost.Usd.Should().Be(0.0006906m);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1.5)]
    public void Calculate_WithoutAPositiveMultiplier_PricesAtCost(double multiplier)
    {
        var cost = AiCostCalculator.Calculate(
            DeepSeek(), AiTestHost.Prices(priceMultiplier: (decimal)multiplier));

        cost.PriceIdr.Should().Be(11.3949m);
        cost.Idr.Should().Be(11.3949m);
    }

    [Theory]
    [InlineData(4, 10)]
    [InlineData(10, 10)]
    [InlineData(25, 25)]
    public void Calculate_Audio_BillsAtLeastTenSeconds(int measured, int billed)
    {
        var cost = AiCostCalculator.Calculate(Audio(measured), AiTestHost.Prices());

        cost.Usd.Should().Be(billed * 0.04m / 3600m);
    }

    [Theory]
    [InlineData(AiOutcome.Failed)]
    [InlineData(AiOutcome.Unknown)]
    public void Calculate_CallThatDidNotSucceed_CostsNothing(AiOutcome outcome)
    {
        var cost = AiCostCalculator.Calculate(DeepSeek(outcome), AiTestHost.Prices());

        cost.Should().Be(new AiCost(0m, 0m, 0m));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Calculate_WithoutAnExchangeRate_KeepsUsdAndZeroesRupiah(int rate)
    {
        var cost = AiCostCalculator.Calculate(DeepSeek(), AiTestHost.Prices(usdToIdr: rate));

        cost.Should().Be(new AiCost(0.0006906m, 0m, 0m));
    }

    [Fact]
    public void Calculate_ModelWithoutAPrice_CostsNothing()
    {
        var cost = AiCostCalculator.Calculate(DeepSeek() with { Model = "new-model" }, AiTestHost.Prices());

        cost.Should().Be(new AiCost(0m, 0m, 0m));
    }
}
