namespace Materia.Application.Contracts.Sales;

/// <summary>
/// Turns recorded cashier audio into text. Implemented against an external speech-to-text
/// provider; the audio itself is never persisted.
/// </summary>
public interface IAudioTranscriptionService
{
    Task<string> TranscribeAsync(byte[] audio, string mediaType, CancellationToken ct = default);
}

/// <summary>
/// Splits a spoken sentence into individual order lines. Purely linguistic — it converts
/// Indonesian number words to decimals and normalizes units, but never sees the product
/// catalog, so it cannot invent a product that does not exist.
/// </summary>
public interface IVoiceOrderParser
{
    Task<IReadOnlyList<SpokenItem>> ParseAsync(string transcript, CancellationToken ct = default);
}

/// <param name="SpokenName">The product phrase exactly as the cashier said it.</param>
/// <param name="Quantity">Defaults to 1 when the speaker did not state an amount.</param>
/// <param name="Unit">Spoken unit (sak, dus, batang…), or null when not stated.</param>
public record SpokenItem(string SpokenName, decimal Quantity, string? Unit);

/// <summary>
/// Resolves a spoken product phrase to real catalog products. Runs entirely in-process
/// against the cached catalog — no network call, no embeddings.
/// </summary>
public interface IVoiceProductMatcher
{
    Task<IReadOnlyList<VoiceMatchCandidate>> MatchAsync(
        string spokenName, int limit = 5, CancellationToken ct = default);
}

/// <param name="Score">0-100. See <c>VoiceMatchConfidence</c> for the thresholds.</param>
/// <param name="Strategy">Which layer produced the score — surfaced for debugging.</param>
public record VoiceMatchCandidate(
    Guid    ProductId,
    string  Name,
    string  Sku,
    string  BaseUnit,
    decimal SalePrice,
    string? Barcode,
    int     Score,
    string  Strategy);

public static class VoiceMatchConfidence
{
    /// <summary>At or above this the top candidate is pre-selected in the review dialog.</summary>
    public const int Confident = 85;

    /// <summary>Below this a candidate is dropped rather than shown as noise.</summary>
    public const int Floor = 60;
}
