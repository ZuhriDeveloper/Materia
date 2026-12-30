using System.Net;
using System.Text.Json;
using Anthropic.Exceptions;
using FluentAssertions;
using Materia.Application.Contracts.Ai;
using Materia.Application.Contracts.Inventory;
using Materia.Application.Contracts.Purchasing;
using Materia.Application.DTOs.Inventory;
using Materia.Application.Queries.Purchasing;
using Microsoft.Extensions.Logging;

namespace Materia.Tests.Ai;

public class ClaudeUsageTests
{
    private static Task<OcrInvoiceScanResult> Scan(AiTestHost host, CancellationToken ct = default)
        => host.Claude.ScanAsync([1, 2, 3], "image/png", ct);

    [Fact]
    public async Task ScanInvoice_ThroughTheQueryHandler_RecordsOneRowForTheCallersStore()
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.Anthropic, ProviderReplies.Claude());
        var handler = new ScanPurchaseInvoiceQueryHandler(host.Claude, new NoSuppliers(), new NoProducts());

        var result = await handler.HandleAsync([1, 2, 3], "image/png");

        result.SupplierName.Should().Be("PT Semen");
        var row = host.Rows.Should().ContainSingle().Subject;
        row.StoreId.Should().Be(host.StoreId!.Value);
        row.Feature.Should().Be(AiFeature.InvoiceScan);
        row.Provider.Should().Be(AiProvider.Anthropic);
        row.Model.Should().Be("claude-sonnet-4-6");
        row.Outcome.Should().Be(AiOutcome.Succeeded);
        row.InputTokens.Should().Be(1000);
        row.OutputTokens.Should().Be(200);
        row.CostUsd.Should().Be(0.006m);
        host.Providers.Requests.Single().Body.Should().Contain("claude-sonnet-4-6");
    }

    [Fact]
    public async Task Scan_WithAnotherModelConfigured_SendsRecordsAndPricesThatModel()
    {
        using var host = new AiTestHost(
            settings: AiTestHost.Prices() with { InvoiceScanModel = "claude-haiku-5-5" });
        host.Providers.Reply(FakeProviders.Anthropic, ProviderReplies.Claude());

        await Scan(host);

        SentToClaude(host).GetProperty("model").GetString().Should().Be("claude-haiku-5-5");
        var row = host.Rows.Should().ContainSingle().Subject;
        row.Model.Should().Be("claude-haiku-5-5");
        row.CostUsd.Should().Be(0.0002m);
    }

    /// <summary>Haiku 5.5 thinks unless told not to, which would use up the short output limit.</summary>
    [Theory]
    [InlineData("claude-sonnet-4-6")]
    [InlineData("claude-haiku-5-5")]
    public async Task Scan_TurnsThinkingOff(string model)
    {
        using var host = new AiTestHost(settings: AiTestHost.Prices() with { InvoiceScanModel = model });
        host.Providers.Reply(FakeProviders.Anthropic, ProviderReplies.Claude());

        await Scan(host);

        SentToClaude(host).GetProperty("thinking").GetProperty("type").GetString().Should().Be("disabled");
    }

    private static JsonElement SentToClaude(AiTestHost host)
        => JsonDocument.Parse(host.Providers.Requests.Single().Body).RootElement;

    [Fact]
    public async Task Scan_ReplyContentThatIsNotJson_IsStillRecordedAtFullCost()
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.Anthropic, ProviderReplies.Claude("this is not an invoice"));

        var result = await Scan(host);

        result.LineItems.Should().BeEmpty();
        host.Rows.Single().CostUsd.Should().Be(0.006m);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"input_tokens":5000000000,"output_tokens":200}""")]   // would wrap in an int
    [InlineData("""{"input_tokens":1000,"output_tokens":-1}""")]
    public async Task Scan_SuccessWithoutUsableUsage_RecordsUnknownAndWarns(string? usage)
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.Anthropic, ProviderReplies.Claude(usage: usage));

        var result = await Scan(host);

        result.SupplierName.Should().Be("PT Semen");
        var row = host.Rows.Single();
        row.Outcome.Should().Be(AiOutcome.Unknown);
        row.CostUsd.Should().Be(0m);
        host.Logs.At(LogLevel.Warning).Should().ContainSingle();
    }

    [Fact]
    public async Task Scan_ErrorStatusRetriedByTheSdk_RecordsOneFailedRow()
    {
        using var host = new AiTestHost();
        host.Providers.Reply(FakeProviders.Anthropic, "{}", HttpStatusCode.InternalServerError);

        await FluentActions.Awaiting(() => Scan(host)).Should().ThrowAsync<Anthropic5xxException>();

        host.Providers.CallsTo(FakeProviders.Anthropic).Should().BeGreaterThan(1);
        var row = host.Rows.Should().ContainSingle().Subject;
        row.Outcome.Should().Be(AiOutcome.Failed);
        row.CostUsd.Should().Be(0m);
    }

    [Fact]
    public async Task Scan_DroppedConnection_RecordsUnknownAndRethrows()
    {
        using var host = new AiTestHost();
        host.Providers.Fail(FakeProviders.Anthropic, _ => new HttpRequestException("connection reset"));

        await FluentActions.Awaiting(() => Scan(host)).Should().ThrowAsync<AnthropicIOException>();

        host.Rows.Should().ContainSingle().Which.Outcome.Should().Be(AiOutcome.Unknown);
    }

    [Fact]
    public async Task Scan_CancelledWhileWaiting_RecordsTheFullCostAndThenStops()
    {
        using var host = new AiTestHost();
        using var request = new CancellationTokenSource();
        host.Providers.ReplyAfterCancelling(FakeProviders.Anthropic, request, ProviderReplies.Claude());

        await FluentActions.Awaiting(() => Scan(host, request.Token))
            .Should().ThrowAsync<OperationCanceledException>();

        var row = host.Rows.Should().ContainSingle().Subject;
        row.Outcome.Should().Be(AiOutcome.Succeeded);
        row.CostUsd.Should().Be(0.006m);
    }

    [Fact]
    public async Task Scan_AlreadyCancelled_SendsAndRecordsNothing()
    {
        using var host = new AiTestHost();

        await FluentActions.Awaiting(() => Scan(host, new CancellationToken(canceled: true)))
            .Should().ThrowAsync<OperationCanceledException>();

        host.Providers.Requests.Should().BeEmpty();
        host.Rows.Should().BeEmpty();
    }

    private sealed class NoSuppliers : ISupplierQueryRepository
    {
        public Task<IReadOnlyList<SupplierDto>> GetAllAsync(bool activeOnly, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<SupplierDto>>([]);

        public Task<SupplierDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<SupplierBestPriceResult?> GetBestPriceForProductAsync(Guid productId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<PagedResult<SupplierDto>> SearchAsync(
            string? search, bool activeOnly, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class NoProducts : IProductQueryRepository
    {
        public Task<PagedResult<ProductDto>> GetPagedAsync(
            int page, int pageSize, bool? isActive, string? search = null, Guid? categoryId = null,
            CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ProductDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<IReadOnlyList<ProductDto>> GetAllAsync(
            bool? isActive, string? search = null, Guid? categoryId = null, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(
            IReadOnlyCollection<Guid> ids, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> ExistsByNameAsync(string name, Guid? excludeId = null, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<bool> ExistsByBarcodeAsync(string barcode, Guid? excludeId = null, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
