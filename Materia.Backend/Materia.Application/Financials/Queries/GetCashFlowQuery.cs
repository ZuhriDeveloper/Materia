using Materia.Application.Common;
using Materia.Application.Contracts.Financials;

namespace Materia.Application.Financials.Queries;

/// <summary>The period is inclusive; callers send the instants their calendar days start and end.</summary>
public sealed record GetCashFlowQuery(DateTime From, DateTime To);

public sealed class GetCashFlowQueryHandler(IFinancialQueryRepository repository)
{
    public Task<CashFlowDto> HandleAsync(
        GetCashFlowQuery query, CancellationToken ct = default)
    {
        if (query.From > query.To)
            throw new ArgumentException("From date must not be after To date.", nameof(query));

        return repository.GetCashFlowAsync(query.From.AsUtc(), query.To.AsUtc(), ct);
    }
}
