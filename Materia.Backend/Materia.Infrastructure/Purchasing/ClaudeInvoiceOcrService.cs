using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Materia.Application.Contracts.Ai;
using Materia.Application.Contracts.Purchasing;
using Materia.Infrastructure.Ai;
using Microsoft.Extensions.Logging;

namespace Materia.Infrastructure.Purchasing;

public class ClaudeInvoiceOcrService(
    IHttpClientFactory httpClientFactory,
    IAiCredentialProvider credentials,
    IAiUsageRecorder usageRecorder,
    AiSettings settings,
    ILogger<ClaudeInvoiceOcrService> logger) : IInvoiceOcrService
{
    /// <summary>
    /// Covers the SDK's retries too. As long as the web admin waits for a reply, so nothing slower
    /// would be seen anyway; the SDK's own default is ten minutes per attempt.
    /// </summary>
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(100);

    private static readonly string SystemPrompt =
        """
        You are an invoice scanning assistant for a building materials store.
        Extract purchase order data from the provided invoice image.
        Respond ONLY with a JSON object in this exact format (no markdown, no explanation):
        {
          "supplierName": "string or null",
          "items": [
            { "productName": "string", "quantity": number, "unit": "string", "unitPrice": number }
          ]
        }
        - Use the original language found on the invoice for product names and supplier names.
        - If a field cannot be determined, use null for strings and 0 for numbers.
        - "unit" should be the unit of measure (e.g. pcs, kg, m, roll, sak).
        - "unitPrice" should be price per unit (not total).
        """;

    public async Task<OcrInvoiceScanResult> ScanAsync(
        byte[] imageBytes, string mediaType, CancellationToken ct = default)
    {
        var apiKey = credentials.GetApiKey(AiProvider.Anthropic);

        // ResponseTimeout below applies instead, so lift HttpClient's 100 second default as its own client does.
        var http = httpClientFactory.CreateClient(nameof(ClaudeInvoiceOcrService));
        http.Timeout = Timeout.InfiniteTimeSpan;
        var client = new AnthropicClient().WithOptions(
            opts => opts with { ApiKey = apiKey, HttpClient = http });

        var base64Data = Convert.ToBase64String(imageBytes);

        ContentBlockParam documentBlock = mediaType == "application/pdf"
            ? new(new DocumentBlockParam(new DocumentBlockParamSource(
                new Base64PdfSource { Data = base64Data })))
            : new(new ImageBlockParam(new ImageBlockParamSource(
                new Base64ImageSource { Data = base64Data, MediaType = mediaType })));

        var messageParams = new MessageCreateParams
        {
            Model = settings.InvoiceScanModel,
            MaxTokens = 1024,
            // Newer models think by default, and that counts towards MaxTokens.
            Thinking = new ThinkingConfigDisabled(),
            System = SystemPrompt,
            Messages =
            [
                new()
                {
                    Role = Role.User,
                    Content = new MessageParamContent(new List<ContentBlockParam>
                    {
                        documentBlock,
                        new(new TextBlockParam { Text = "Extract the purchase order data from this invoice." }),
                    }),
                },
            ],
        };

        var usage = new AiUsageEntry(
            AiFeature.InvoiceScan, AiProvider.Anthropic, settings.InvoiceScanModel, AiOutcome.Unknown);

        // Nothing has been sent yet, so there is nothing to record.
        ct.ThrowIfCancellationRequested();

        // Once sent, the call is billed even if the caller gives up, so it is not tied to their token.
        using var timeout = new CancellationTokenSource(ResponseTimeout);

        Message response;
        try
        {
            response = await client.Messages.Create(messageParams, timeout.Token);
        }
        catch (AnthropicApiException)
        {
            await usageRecorder.RecordAsync(usage with { Outcome = AiOutcome.Failed });
            throw;
        }
        catch
        {
            await usageRecorder.RecordAsync(usage);
            throw;
        }

        await usageRecorder.RecordAsync(WithTokens(usage, response));
        ct.ThrowIfCancellationRequested();

        string text = "{}";
        foreach (var block in response.Content)
        {
            if (block.TryPickText(out var textBlock))
            {
                text = textBlock.Text;
                break;
            }
        }

        return ParseResponse(text);
    }

    /// <summary>Adds the reply's token counts; without usable ones the outcome stays Unknown.</summary>
    private AiUsageEntry WithTokens(AiUsageEntry usage, Message response)
    {
        try
        {
            var input = response.Usage.InputTokens;
            var output = response.Usage.OutputTokens;
            if (input is >= 0 and <= int.MaxValue && output is >= 0 and <= int.MaxValue)
                return usage with
                {
                    Outcome = AiOutcome.Succeeded,
                    InputTokens = (int)input,
                    OutputTokens = (int)output,
                };
        }
        catch (AnthropicInvalidDataException)
        {
            // The reply has no usage to read; reported below.
        }

        logger.LogWarning("Claude reply carried no usable token usage; the call is recorded with unknown cost.");
        return usage;
    }

    private static OcrInvoiceScanResult ParseResponse(string json)
    {
        try
        {
            var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var supplierName = root.TryGetProperty("supplierName", out var sn) && sn.ValueKind != JsonValueKind.Null
                ? sn.GetString()
                : null;

            var items = new List<OcrLineItem>();
            if (root.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in itemsEl.EnumerateArray())
                {
                    var productName = item.TryGetProperty("productName", out var pn) ? pn.GetString() ?? "" : "";
                    var quantity    = item.TryGetProperty("quantity",    out var q)  ? q.GetDecimal()        : 0m;
                    var unit        = item.TryGetProperty("unit",        out var u)  ? u.GetString() ?? ""   : "";
                    var unitPrice   = item.TryGetProperty("unitPrice",   out var up) ? up.GetDecimal()       : 0m;
                    items.Add(new OcrLineItem(productName, quantity, unit, unitPrice));
                }
            }

            return new OcrInvoiceScanResult(supplierName, items);
        }
        catch
        {
            return new OcrInvoiceScanResult(null, []);
        }
    }
}
