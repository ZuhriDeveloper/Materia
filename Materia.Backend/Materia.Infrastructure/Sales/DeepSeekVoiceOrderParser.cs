using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Materia.Application.Contracts.Ai;
using Materia.Application.Contracts.Sales;
using Materia.Infrastructure.Ai;
using Microsoft.Extensions.Logging;

namespace Materia.Infrastructure.Sales;

/// <summary>
/// Splits a spoken sentence into order lines using DeepSeek's chat API.
///
/// The catalog is deliberately NOT sent to the model. Its only job is linguistic: split the
/// sentence, turn Indonesian number words into decimals, and normalize units. Matching a
/// phrase to a real product happens locally in <see cref="VoiceProductMatcher"/>. That split
/// keeps the token cost per transaction negligible and — more importantly — makes it
/// impossible for the model to invent a product that is not in the catalog.
/// </summary>
public class DeepSeekVoiceOrderParser(
    IHttpClientFactory httpClientFactory,
    IAiCredentialProvider credentials,
    IAiUsageRecorder usageRecorder,
    ILogger<DeepSeekVoiceOrderParser> logger) : IVoiceOrderParser
{
    private const string Endpoint = "https://api.deepseek.com/chat/completions";
    private const string Model = "deepseek-v4-flash";

    private static readonly string SystemPrompt =
        """
        You split a spoken shopping request from an Indonesian building-materials store
        (toko bangunan) into individual order lines.
        Respond ONLY with a JSON object in this exact format (no markdown, no explanation):
        {
          "items": [
            { "name": "string", "quantity": number, "unit": "string or null" }
          ]
        }
        - "name" is the product phrase EXACTLY as spoken, minus the quantity and unit.
          Do NOT correct it, expand it, or guess a fuller product name.
        - Convert Indonesian number words to digits: "dua" -> 2, "setengah" -> 0.5,
          "seratus" -> 100, "dua setengah" -> 2.5, "selusin" -> 12.
        - If no quantity is stated, use 1.
        - "unit" is the spoken unit of measure (sak, pcs, dus, batang, lembar, kaleng,
          roll, m, kg, liter). Use null when none was stated.
        - Ignore filler words such as "sama", "terus", "tolong", "minta", "dong".
        - If the sentence contains no product at all, return {"items": []}.
        """;

    public async Task<IReadOnlyList<SpokenItem>> ParseAsync(
        string transcript, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return [];

        var apiKey = credentials.GetApiKey(AiProvider.DeepSeek);

        var payload = new
        {
            model = Model,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new { role = "system", content = SystemPrompt },
                new { role = "user", content = transcript },
            },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = JsonContent.Create(payload),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var http = httpClientFactory.CreateClient(nameof(DeepSeekVoiceOrderParser));
        var usage = new AiUsageEntry(AiFeature.VoiceParsing, AiProvider.DeepSeek, Model, AiOutcome.Unknown);
        var (status, body) = await http.SendMeteredAsync(request, usageRecorder, usage, ct);

        if (status is < HttpStatusCode.OK or >= HttpStatusCode.MultipleChoices)
        {
            await usageRecorder.RecordAsync(usage with { Outcome = AiOutcome.Failed });
            throw new InvalidOperationException(
                $"Voice order parsing failed ({(int)status}). "
                + (body.Length <= 300 ? body : body[..300]));
        }

        // Recorded before the content is read: a reply we cannot use is still billed.
        await usageRecorder.RecordAsync(WithTokens(usage, body));
        ct.ThrowIfCancellationRequested();

        return ParseItems(ExtractContent(body));
    }

    /// <summary>Adds the reply's token counts; without usable ones the outcome stays Unknown.</summary>
    private AiUsageEntry WithTokens(AiUsageEntry usage, string responseBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("usage", out var tokens)
                && tokens.ValueKind == JsonValueKind.Object)
            {
                var cached = ReadTokens(tokens, "prompt_cache_hit_tokens") ?? 0;
                // Without the cache fields the whole prompt is priced as uncached.
                var uncached = ReadTokens(tokens, "prompt_cache_miss_tokens")
                               ?? ReadTokens(tokens, "prompt_tokens") - cached;
                var output = ReadTokens(tokens, "completion_tokens");

                if (uncached >= 0 && output is not null)
                    return usage with
                    {
                        Outcome = AiOutcome.Succeeded,
                        InputTokens = uncached,
                        CachedInputTokens = cached,
                        OutputTokens = output,
                    };
            }
        }
        catch (JsonException)
        {
            // Not JSON, so there are no counts to read; reported below.
        }

        logger.LogWarning("DeepSeek reply carried no usable token usage; the call is recorded with unknown cost.");
        return usage;
    }

    /// <summary>A negative count is as unusable as a missing one: it would lower the store's total.</summary>
    private static int? ReadTokens(JsonElement usage, string property)
        => usage.TryGetProperty(property, out var value)
           && value.ValueKind == JsonValueKind.Number
           && value.TryGetInt32(out var tokens)
           && tokens >= 0
            ? tokens
            : null;

    /// <summary>Pulls the assistant message out of the OpenAI-compatible envelope.</summary>
    private static string ExtractContent(string responseBody)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            return doc.RootElement
                      .GetProperty("choices")[0]
                      .GetProperty("message")
                      .GetProperty("content")
                      .GetString() ?? "{}";
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException
                                      or IndexOutOfRangeException or InvalidOperationException)
        {
            return "{}";
        }
    }

    /// <summary>
    /// Parses the model's JSON into order lines. Exposed for testing because this is the part
    /// that has to stay calm when the model returns something unexpected — a malformed reply
    /// should yield "no items found" for the cashier, never an exception mid-sale.
    /// </summary>
    public static IReadOnlyList<SpokenItem> ParseItems(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("items", out var items)
                || items.ValueKind != JsonValueKind.Array)
                return [];

            var result = new List<SpokenItem>();
            foreach (var item in items.EnumerateArray())
            {
                var name = ReadString(item, "name");
                if (string.IsNullOrWhiteSpace(name)) continue;

                result.Add(new SpokenItem(
                    name.Trim(),
                    ReadQuantity(item),
                    ReadString(item, "unit")?.Trim() is { Length: > 0 } u ? u : null));
            }

            return result;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? ReadString(JsonElement item, string property)
        => item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>A missing, non-numeric, or non-positive quantity means "one of these".</summary>
    private static decimal ReadQuantity(JsonElement item)
    {
        if (!item.TryGetProperty("quantity", out var value)) return 1m;

        var quantity = value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var d) => d,
            // Models occasionally emit the number as a string despite the schema.
            JsonValueKind.String when decimal.TryParse(
                value.GetString(),
                System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture,
                out var s) => s,
            _ => 1m,
        };

        return quantity > 0m ? quantity : 1m;
    }
}
