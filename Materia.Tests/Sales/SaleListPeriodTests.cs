using FluentAssertions;
using Materia.Application.Contracts.Sales;
using Materia.Application.DTOs.Inventory;
using Materia.Application.DTOs.Sales;
using Materia.Application.Services;
using Materia.Domain.Sales;

namespace Materia.Tests.Sales;

public class SaleListPeriodTests
{
    [Fact]
    public async Task A_period_without_a_time_zone_reaches_the_database_as_utc()
    {
        var repository = new FakeSaleQueryRepository();
        var service = new SaleService(null!, repository, null!, null!, null!, null!);

        await service.GetPagedAsync(1, 20, from: new DateTime(2026, 12, 1), to: new DateTime(2026, 12, 29));

        repository.From.Should().Be(new DateTime(2026, 12, 1)).And.BeIn(DateTimeKind.Utc);
        repository.To.Should().Be(new DateTime(2026, 12, 29)).And.BeIn(DateTimeKind.Utc);
    }

    private sealed class FakeSaleQueryRepository : ISaleQueryRepository
    {
        public DateTime? From { get; private set; }
        public DateTime? To { get; private set; }

        public Task<SaleDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult<SaleDto?>(null);

        public Task<PagedResult<SaleDto>> GetPagedAsync(
            int page, int pageSize, SaleStatus? status, DateTime? from, DateTime? to,
            string? customerName = null, SaleType? saleType = null, string? referenceNo = null,
            CancellationToken ct = default)
        {
            (From, To) = (from, to);
            return Task.FromResult(new PagedResult<SaleDto>([], 0, page, pageSize));
        }
    }
}
