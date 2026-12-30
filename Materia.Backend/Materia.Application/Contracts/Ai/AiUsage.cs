namespace Materia.Application.Contracts.Ai;

public enum AiFeature
{
    VoiceTranscription,
    VoiceParsing,
    InvoiceScan,
}

public enum AiProvider
{
    Groq,
    DeepSeek,
    Anthropic,
}

public enum AiOutcome
{
    /// <summary>The provider answered and reported what it used.</summary>
    Succeeded,

    /// <summary>The provider answered with an error status; assumed not billed.</summary>
    Failed,

    /// <summary>The call may or may not have been billed: no answer, or an answer without usage.</summary>
    Unknown,
}

/// <summary>What one provider call consumed.</summary>
/// <param name="InputTokens">
/// Uncached input tokens only. Cache hits are counted in <paramref name="CachedInputTokens"/>,
/// never in both, for every provider.
/// </param>
/// <param name="AudioSeconds">Measured length of the recording, before any billing minimum.</param>
public record AiUsageEntry(
    AiFeature Feature,
    AiProvider Provider,
    string Model,
    AiOutcome Outcome,
    int? InputTokens = null,
    int? CachedInputTokens = null,
    int? OutputTokens = null,
    decimal? AudioSeconds = null);
