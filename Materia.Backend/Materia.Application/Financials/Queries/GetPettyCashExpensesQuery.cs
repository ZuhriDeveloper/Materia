using Materia.Application.Common;
using Materia.Application.Contracts.Financials;
using Materia.Application.DTOs.Inventory;
using Materia.Domain.Financials;

namespace Materia.Application.Financials.Queries;

/// <summary>The period is inclusive; callers send the instants their calendar days start and end.</summary>
public sealed record GetPettyCashExpensesQuery(
    int                Page,
    int                PageSize,
    DateTime?          From,
    DateTime?          To,
    PettyCashCategory? Category);

public sealed class GetPettyCashExpensesQueryHandler(IPettyCashQueryRepository repository)
{
    public Task<PagedResult<PettyCashExpenseDto>> HandleAsync(
        GetPettyCashExpensesQuery query, CancellationToken ct = default)
    {
        if (query.From > query.To)
            throw new ArgumentException("From date must not be after To date.", nameof(query));

        return repository.GetPagedAsync(
            query.Page, query.PageSize, query.From?.AsUtc(), query.To?.AsUtc(), query.Category, ct);
    }
}
