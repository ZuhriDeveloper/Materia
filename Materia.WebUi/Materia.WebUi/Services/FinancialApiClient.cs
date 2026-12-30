using System.Net.Http.Json;

namespace Materia.WebUi.Services;

public sealed class FinancialApiClient(HttpClient http)
{
    public Task<ProfitAndLossResult?> GetProfitAndLossAsync(
        DateTime from, DateTime to, CancellationToken ct = default)
        => http.GetFromJsonAsync<ProfitAndLossResult>(
            $"api/financials/pnl?from={DateQuery.StartOfDay(from)}&to={DateQuery.EndOfDay(to)}", ct);

    public Task<CashFlowResult?> GetCashFlowAsync(
        DateTime from, DateTime to, CancellationToken ct = default)
        => http.GetFromJsonAsync<CashFlowResult>(
            $"api/financials/cashflow?from={DateQuery.StartOfDay(from)}&to={DateQuery.EndOfDay(to)}", ct);
}
