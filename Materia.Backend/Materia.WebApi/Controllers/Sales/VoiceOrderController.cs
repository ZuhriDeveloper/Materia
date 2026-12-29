using System.Security.Claims;
using Materia.Application.Commands.Inventory.LearnAlias;
using Materia.Application.Contracts.Sales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Materia.WebApi.Controllers.Sales;

/// <summary>
/// Voice ordering for the PoS cashier: spoken audio in, reviewable order lines out.
///
/// The pipeline is deliberately three separate steps — transcribe, parse, match — because only
/// the first two leave the building. Matching runs locally against the cached catalog, so the
/// model can never return a product that does not exist.
///
/// Nothing here is committed to the cart: the cashier always reviews and confirms first.
/// </summary>
[ApiController]
[Authorize(Roles = "Admin,Cashier")]
[Route("api/voice-order")]
public class VoiceOrderController(
    IAudioTranscriptionService transcription,
    IVoiceOrderParser parser,
    IVoiceProductMatcher matcher,
    LearnProductAliasCommandHandler learnAliasHandler,
    ILogger<VoiceOrderController> logger) : ControllerBase
{
    /// <summary>Roughly a minute of Opus audio — well beyond a spoken shopping list.</summary>
    private const int MaxAudioBytes = 8 * 1024 * 1024;

    private string CurrentUser =>
        User.FindFirstValue("fullName") is { Length: > 0 } fn ? fn :
        User.FindFirstValue(ClaimTypes.Email) ??
        User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";

    /// <summary>
    /// Audio → transcript → order lines → catalog candidates, in one round trip so the
    /// cashier waits once rather than three times.
    /// </summary>
    [HttpPost("transcribe")]
    public async Task<IActionResult> Transcribe(
        [FromBody] TranscribeVoiceOrderRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.AudioBase64))
            return BadRequest(new { error = "Rekaman suara kosong." });

        byte[] audio;
        try
        {
            audio = Convert.FromBase64String(request.AudioBase64);
        }
        catch (FormatException)
        {
            return BadRequest(new { error = "Format rekaman tidak valid." });
        }

        if (audio.Length == 0)
            return BadRequest(new { error = "Rekaman suara kosong." });
        if (audio.Length > MaxAudioBytes)
            return BadRequest(new { error = "Rekaman terlalu panjang. Coba sebutkan lebih ringkas." });

        try
        {
            var transcript = await transcription.TranscribeAsync(
                audio, request.MediaType ?? "audio/webm", ct);

            if (string.IsNullOrWhiteSpace(transcript))
                return Ok(new VoiceOrderResponse(string.Empty, []));

            return Ok(new VoiceOrderResponse(transcript, await BuildLinesAsync(transcript, ct)));
        }
        catch (InvalidOperationException ex)
        {
            // Provider outage or missing key: fail loudly enough to diagnose, but keep the
            // cashier on a usable message — they can still scan or type.
            logger.LogError(ex, "Voice order transcription failed.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Layanan suara sedang tidak tersedia. Gunakan pindai atau ketik manual." });
        }
    }

    /// <summary>
    /// Re-runs parsing and matching on text the cashier typed or edited, without recording
    /// again. Also the seam that makes the whole pipeline testable without audio.
    /// </summary>
    [HttpPost("match")]
    public async Task<IActionResult> Match(
        [FromBody] MatchVoiceOrderRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Transcript))
            return Ok(new VoiceOrderResponse(string.Empty, []));

        try
        {
            return Ok(new VoiceOrderResponse(
                request.Transcript, await BuildLinesAsync(request.Transcript, ct)));
        }
        catch (InvalidOperationException ex)
        {
            logger.LogError(ex, "Voice order parsing failed.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Layanan suara sedang tidak tersedia. Gunakan pindai atau ketik manual." });
        }
    }

    /// <summary>
    /// Teaches the matcher what the cashier actually said for a product they corrected by hand.
    /// Fire-and-forget from the UI's perspective — a failure here must never block a sale.
    /// </summary>
    [HttpPost("aliases")]
    public async Task<IActionResult> LearnAlias(
        [FromBody] LearnAliasRequest request, CancellationToken ct)
    {
        if (request.ProductId == Guid.Empty || string.IsNullOrWhiteSpace(request.Phrase))
            return BadRequest(new { error = "Produk dan frasa wajib diisi." });

        await learnAliasHandler.HandleAsync(
            new LearnProductAliasCommand(request.ProductId, request.Phrase, CurrentUser), ct);

        return NoContent();
    }

    private async Task<List<VoiceOrderLine>> BuildLinesAsync(string transcript, CancellationToken ct)
    {
        var spoken = await parser.ParseAsync(transcript, ct);

        var lines = new List<VoiceOrderLine>(spoken.Count);
        foreach (var item in spoken)
        {
            var candidates = await matcher.MatchAsync(item.SpokenName, ct: ct);
            lines.Add(new VoiceOrderLine(
                item.SpokenName,
                item.Quantity,
                item.Unit,
                candidates,
                IsConfident: candidates.FirstOrDefault()?.Score >= VoiceMatchConfidence.Confident));
        }

        return lines;
    }
}

public record TranscribeVoiceOrderRequest(string AudioBase64, string? MediaType);

public record MatchVoiceOrderRequest(string Transcript);

public record LearnAliasRequest(Guid ProductId, string Phrase);

public record VoiceOrderResponse(string Transcript, IReadOnlyList<VoiceOrderLine> Items);

/// <param name="IsConfident">
/// True when the top candidate is strong enough to pre-select in the review dialog. The
/// cashier still confirms — this only decides how much correcting they have to do.
/// </param>
public record VoiceOrderLine(
    string  SpokenName,
    decimal Quantity,
    string? Unit,
    IReadOnlyList<VoiceMatchCandidate> Candidates,
    bool    IsConfident);
