using FluentAssertions;
using Materia.WebUi.Components.Pages.Sales;
using Materia.WebUi.Services;

namespace Materia.Tests.Sales;

public class CartLineTests
{
    private static readonly ProductVariantSearchDto White = new(Guid.NewGuid(), "Putih", null, null, 50_000m);
    private static readonly ProductVariantSearchDto Red = new(Guid.NewGuid(), "Merah", null, null, 60_000m);

    private static CartLine PaintLine() => new()
    {
        ProductName = "Cat Tembok",
        VariantId = White.VariantId,
        ColorName = White.ColorName,
        UnitName = "Kaleng",
        Quantity = 2,
        UnitPrice = White.EffectivePrice,
        Units = [new("Kaleng", 50_000m), new("Dus", 550_000m)],
        Variants = [White, Red],
    };

    [Fact]
    public void Changing_color_on_the_base_unit_uses_the_color_price()
    {
        var line = PaintLine();

        line.ChangeVariant(Red.VariantId);

        line.ColorName.Should().Be("Merah");
        line.UnitPrice.Should().Be(60_000m);
        line.Total.Should().Be(120_000m);
    }

    [Fact]
    public void Changing_color_on_another_unit_keeps_that_units_price()
    {
        var line = PaintLine();
        line.ChangeUnit("Dus");

        line.ChangeVariant(Red.VariantId);

        line.VariantId.Should().Be(Red.VariantId);
        line.UnitName.Should().Be("Dus");
        line.UnitPrice.Should().Be(550_000m);
    }

    [Fact]
    public void Returning_to_the_base_unit_restores_the_color_price()
    {
        var line = PaintLine();
        line.ChangeVariant(Red.VariantId);
        line.ChangeUnit("Dus");

        line.ChangeUnit("Kaleng");

        line.UnitPrice.Should().Be(60_000m);
    }

    [Fact]
    public void Listed_prices_match_the_price_each_choice_would_apply()
    {
        var line = PaintLine();
        line.ChangeVariant(Red.VariantId);

        line.PriceFor(line.Units[0]).Should().Be(60_000m);
        line.PriceFor(line.Units[1]).Should().Be(550_000m);
        line.PriceFor(White).Should().Be(50_000m);

        line.ChangeUnit("Dus");

        line.PriceFor(White).Should().Be(550_000m);
    }

    [Fact]
    public void A_product_without_colors_uses_each_units_own_price()
    {
        var line = new CartLine
        {
            UnitName = "Sak",
            Quantity = 1,
            UnitPrice = 65_000m,
            Units = [new("Sak", 65_000m), new("Palet", 2_500_000m)],
        };

        line.ChangeUnit("Palet");
        line.UnitPrice.Should().Be(2_500_000m);

        line.ChangeUnit("Sak");
        line.UnitPrice.Should().Be(65_000m);
    }

    [Fact]
    public void An_unknown_unit_or_color_leaves_the_line_unchanged()
    {
        var line = PaintLine();

        line.ChangeUnit("Lusin");
        line.ChangeVariant(Guid.NewGuid());

        line.UnitName.Should().Be("Kaleng");
        line.VariantId.Should().Be(White.VariantId);
        line.UnitPrice.Should().Be(50_000m);
    }
}
