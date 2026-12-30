using Materia.Application.Contracts.Ai;

namespace Materia.Application.Services;

public record AiCost(decimal Usd, decimal Idr, decimal PriceIdr);

/// <summary>Estimates what one provider call cost, from its quantities and the configured prices.</summary>
public static class AiCostCalculator
{
    private const decimal TokensPerPrice = 1_000_000m;
    private const decimal SecondsPerHour = 3600m;

    /// <summary>
    /// Zero for a call that did not succeed or a model without a price. Rupiah cost and price are
    /// also zero until an exchange rate is configured. Without a positive multiplier the price
    /// equals the cost.
    /// </summary>
    public static AiCost Calculate(AiUsageEntry entry, AiSettings settings)
    {
        if (entry.Outcome != AiOutcome.Succeeded || !settings.Prices.TryGetValue(entry.Model, out var price))
            return new AiCost(0m, 0m, 0m);

        var billedSeconds = entry.AudioSeconds is decimal measured
            ? Math.Max(measured, price.MinimumAudioSeconds)
            : 0m;

        var usd =
            ((entry.InputTokens ?? 0) * price.InputPerMillion
             + (entry.CachedInputTokens ?? 0) * price.CachedInputPerMillion
             + (entry.OutputTokens ?? 0) * price.OutputPerMillion) / TokensPerPrice
            + billedSeconds * price.PerAudioHour / SecondsPerHour;

        var idr = settings.UsdToIdr > 0m ? usd * settings.UsdToIdr : 0m;
        var multiplier = settings.PriceMultiplier > 0m ? settings.PriceMultiplier : 1m;

        return new AiCost(usd, idr, idr * multiplier);
    }
}
