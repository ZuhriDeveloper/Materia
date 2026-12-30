namespace Materia.Application.Contracts.Ai;

/// <summary>The <c>Ai</c> configuration section: which model to call and what calls are estimated to cost.</summary>
public record AiSettings
{
    public const string DefaultInvoiceScanModel = "claude-sonnet-4-6";

    /// <summary>
    /// Claude model that reads invoices; it needs an entry in <see cref="Prices"/>. Development uses
    /// a cheaper one. Must accept having thinking turned off, which Sonnet and Opus 5.5 and later do not.
    /// </summary>
    public string InvoiceScanModel { get; init; } = DefaultInvoiceScanModel;

    /// <summary>Zero or below means not configured; rupiah costs are then recorded as 0.</summary>
    public decimal UsdToIdr { get; init; }

    /// <summary>
    /// Selling price as a multiple of cost. Set per deployment (<c>Ai__PriceMultiplier</c>); zero or
    /// below means not configured, and the price then equals the cost.
    /// </summary>
    public decimal PriceMultiplier { get; init; }

    /// <summary>Keyed by model name as sent to the provider.</summary>
    public Dictionary<string, AiModelPrice> Prices { get; init; } = [];
}

/// <summary>USD prices. A model is billed by tokens or by audio; unused prices stay 0.</summary>
public record AiModelPrice
{
    public decimal InputPerMillion { get; init; }
    public decimal CachedInputPerMillion { get; init; }
    public decimal OutputPerMillion { get; init; }
    public decimal PerAudioHour { get; init; }
    public decimal MinimumAudioSeconds { get; init; }
}
