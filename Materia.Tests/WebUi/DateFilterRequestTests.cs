using System.Globalization;
using System.Net;
using System.Text;
using FluentAssertions;
using Materia.WebUi.Services;
using Microsoft.AspNetCore.WebUtilities;

namespace Materia.Tests.WebUi;

/// <summary>Dates picked in the UI are the store's calendar days; the API takes UTC instants.</summary>
public class DateFilterRequestTests
{
    private static readonly DateTime From = new(2026, 12, 1);
    private static readonly DateTime To = new(2026, 12, 29);

    [Fact]
    public async Task Profit_and_loss_covers_whole_local_days()
        => AssertWholeLocalDays(await CaptureAsync(
            http => new FinancialApiClient(http).GetProfitAndLossAsync(From, To)));

    [Fact]
    public async Task Cash_flow_covers_whole_local_days()
        => AssertWholeLocalDays(await CaptureAsync(
            http => new FinancialApiClient(http).GetCashFlowAsync(From, To)));

    [Fact]
    public async Task A_local_kind_date_is_sent_the_same_way()
        => AssertWholeLocalDays(await CaptureAsync(
            http => new FinancialApiClient(http).GetProfitAndLossAsync(
                DateTime.SpecifyKind(From, DateTimeKind.Local),
                DateTime.SpecifyKind(To, DateTimeKind.Local))));

    [Fact]
    public async Task Sales_list_covers_whole_local_days()
        => AssertWholeLocalDays(await CaptureAsync(
            http => new SaleApiClient(http).GetSalesAsync(from: From, to: To)));

    [Fact]
    public async Task Petty_cash_covers_whole_local_days()
        => AssertWholeLocalDays(await CaptureAsync(
            http => new PettyCashApiClient(http).GetExpensesAsync(from: From, to: To)));

    private static void AssertWholeLocalDays(Uri uri)
    {
        var query = QueryHelpers.ParseQuery(uri.Query);

        ParseUtc(query["from"].ToString()).Should().Be(From.ToUniversalTime());
        ParseUtc(query["to"].ToString()).Should().Be(To.AddDays(1).AddTicks(-1).ToUniversalTime());
    }

    private static DateTime ParseUtc(string text)
    {
        text.Should().EndWith("Z", "the API must not have to guess the time zone");
        return DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    }

    private static async Task<Uri> CaptureAsync(Func<HttpClient, Task> call)
    {
        var handler = new CapturingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://api.test") };
        await call(http);
        return handler.RequestUri!;
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json"),
            });
        }
    }
}
