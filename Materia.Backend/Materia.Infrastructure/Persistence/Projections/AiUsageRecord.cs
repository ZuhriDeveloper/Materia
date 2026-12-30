using Materia.Application.Contracts.Ai;

namespace Materia.Infrastructure.Persistence.Projections;

/// <summary>
/// One AI provider call and its estimated cost. Insert-only, and intentionally NOT event-sourced:
/// it is a metering fact, not aggregate state. Never holds audio, transcripts, images or replies.
/// </summary>
public class AiUsageRecord
{
    public Guid Id { get; set; }
    public Guid StoreId { get; set; }
    public string? UserId { get; set; }
    public string UserName { get; set; } = default!;
    public AiFeature Feature { get; set; }
    public AiProvider Provider { get; set; }
    public string Model { get; set; } = default!;
    public AiOutcome Outcome { get; set; }

    /// <summary>Uncached input tokens only; see <see cref="CachedInputTokens"/>.</summary>
    public int? InputTokens { get; set; }

    /// <summary>Input tokens served from the provider's cache, not included in <see cref="InputTokens"/>.</summary>
    public int? CachedInputTokens { get; set; }

    public int? OutputTokens { get; set; }
    public decimal? AudioSeconds { get; set; }

    /// <summary>Fixed at the time of the call, so a later price change does not rewrite history.</summary>
    public decimal CostUsd { get; set; }

    /// <summary>Fixed at the time of the call, like <see cref="CostUsd"/>.</summary>
    public decimal CostIdr { get; set; }

    /// <summary>
    /// What the call is sold for: the cost times the configured multiplier. Fixed at the time of
    /// the call; the cost columns stay the true cost.
    /// </summary>
    public decimal PriceIdr { get; set; }

    public DateTime OccurredAt { get; set; }
}
