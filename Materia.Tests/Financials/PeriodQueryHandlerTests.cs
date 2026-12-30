using FluentAssertions;
using Materia.Application.Contracts.Financials;
using Materia.Application.DTOs.Inventory;
using Materia.Application.Financials.Queries;
using Materia.Domain.Financials;

namespace Materia.Tests.Financials;

/// <summary>PostgreSQL only accepts UTC instants, and the requested instants must not be widened.</summary>
public class PeriodQueryHandlerTests
{
    // 1–29 December in Jakarta (UTC+7).
    private static readonly DateTime From = new(2026, 11, 30, 17, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime To = new DateTime(2026, 12, 29, 17, 0, 0, DateTimeKind.Utc).AddTicks(-1);

    private readonly FakeRepository _repository = new();

    [Fact]
    public async Task Profit_and_loss_uses_the_requested_instants()
    {
        await new GetProfitAndLossQueryHandler(_repository).HandleAsync(new(From, To));

        _repository.AssertPeriod(From, To);
    }

    [Fact]
    public async Task Cash_flow_uses_the_requested_instants()
    {
        await new GetCashFlowQueryHandler(_repository).HandleAsync(new(From, To));

        _repository.AssertPeriod(From, To);
    }

    [Fact]
    public async Task Petty_cash_uses_the_requested_instants()
    {
        await new GetPettyCashExpensesQueryHandler(_repository).HandleAsync(new(1, 20, From, To, null));

        _repository.AssertPeriod(From, To);
    }

    [Fact]
    public async Task A_date_without_a_time_zone_is_read_as_utc()
    {
        var from = new DateTime(2026, 12, 1);
        var to = new DateTime(2026, 12, 29);

        await new GetProfitAndLossQueryHandler(_repository).HandleAsync(new(from, to));

        _repository.AssertPeriod(from, to);
    }

    [Fact]
    public async Task Petty_cash_without_a_period_is_not_filtered()
    {
        await new GetPettyCashExpensesQueryHandler(_repository).HandleAsync(new(1, 20, null, null, null));

        _repository.From.Should().BeNull();
        _repository.To.Should().BeNull();
    }

    private sealed class FakeRepository : IFinancialQueryRepository, IPettyCashQueryRepository
    {
        public DateTime? From { get; private set; }
        public DateTime? To { get; private set; }

        public void AssertPeriod(DateTime from, DateTime to)
        {
            From.Should().Be(from);
            To.Should().Be(to);
            From!.Value.Kind.Should().Be(DateTimeKind.Utc);
            To!.Value.Kind.Should().Be(DateTimeKind.Utc);
        }

        public Task<ProfitAndLossDto> GetProfitAndLossAsync(
            DateTime from, DateTime to, CancellationToken ct = default)
        {
            (From, To) = (from, to);
            return Task.FromResult<ProfitAndLossDto>(null!);
        }

        public Task<CashFlowDto> GetCashFlowAsync(
            DateTime from, DateTime to, CancellationToken ct = default)
        {
            (From, To) = (from, to);
            return Task.FromResult<CashFlowDto>(null!);
        }

        public Task<PagedResult<PettyCashExpenseDto>> GetPagedAsync(
            int page, int pageSize, DateTime? from, DateTime? to,
            PettyCashCategory? category, CancellationToken ct = default)
        {
            (From, To) = (from, to);
            return Task.FromResult<PagedResult<PettyCashExpenseDto>>(null!);
        }

        public Task<PettyCashExpenseDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult<PettyCashExpenseDto?>(null);
    }
}
