using FluentAssertions;
using Materia.Infrastructure.Persistence.Projections;

namespace Materia.Tests.Financials;

/// <summary>What a sale adds to the drawer in the cash flow report.</summary>
public class SaleCashReceivedTests
{
    [Fact]
    public void Change_handed_back_is_not_income()
        => SaleReadModel.CashReceived(paidAmount: 200_000m, change: 41_000m, grandTotal: 159_000m)
            .Should().Be(159_000m);

    [Fact]
    public void Exact_payment_counts_in_full()
        => SaleReadModel.CashReceived(paidAmount: 159_000m, change: 0m, grandTotal: 159_000m)
            .Should().Be(159_000m);

    [Fact]
    public void Credit_sale_counts_only_the_down_payment()
        => SaleReadModel.CashReceived(paidAmount: 50_000m, change: 0m, grandTotal: 212_000m)
            .Should().Be(50_000m);

    [Fact]
    public void Credit_sale_without_a_down_payment_adds_nothing()
        => SaleReadModel.CashReceived(paidAmount: 0m, change: 0m, grandTotal: 212_000m)
            .Should().Be(0m);

    [Fact]
    public void Sale_without_payment_details_counts_its_total()
        => SaleReadModel.CashReceived(paidAmount: null, change: null, grandTotal: 159_000m)
            .Should().Be(159_000m);
}
