using Materia.Application.Common;
using Materia.Application.Contracts.Financials;

namespace Materia.Application.Financials.Queries;

/// <summary>The period is inclusive; callers send the instants their calendar days start and end.</summary>
public sealed record GetProfitAndLossQuery(DateTime From, DateTime To);

public sealed class GetProfitAndLossQueryHandler(IFinancialQueryRepository repository)
{
    public Task<ProfitAndLossDto> HandleAsync(
        GetProfitAndLossQuery query, CancellationToken ct = default)
    {
        if (query.From > query.To)
            throw new ArgumentException("From date must not be after To date.", nameof(query));

        return repository.GetProfitAndLossAsync(query.From.AsUtc(), query.To.AsUtc(), ct);
    }
}
