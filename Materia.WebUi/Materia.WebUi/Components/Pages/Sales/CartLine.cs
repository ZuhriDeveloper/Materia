using Materia.WebUi.Services;

namespace Materia.WebUi.Components.Pages.Sales;

/// <summary>One product line in the cashier's cart.</summary>
public sealed class CartLine
{
    public Guid ProductId { get; init; }
    public Guid? VariantId { get; set; }
    public string ProductName { get; init; } = "";
    public string? ColorName { get; set; }
    public string Sku { get; init; } = "";
    public string UnitName { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }

    /// <summary>Units the product can be sold in. The first one is always the base unit.</summary>
    public IReadOnlyList<ProductUnitPriceDto> Units { get; init; } = [];
    public IReadOnlyList<ProductVariantSearchDto> Variants { get; init; } = [];

    public decimal Total => Quantity * UnitPrice;

    public void ChangeUnit(string unitName)
    {
        var unit = Units.FirstOrDefault(u => u.UnitName == unitName);
        if (unit is null) return;
        UnitName = unit.UnitName;
        UnitPrice = PriceFor(unit, CurrentVariant);
    }

    public void ChangeVariant(Guid? variantId)
    {
        var variant = Variants.FirstOrDefault(v => v.VariantId == variantId);
        if (variant is null) return;
        VariantId = variant.VariantId;
        ColorName = variant.ColorName;
        UnitPrice = PriceFor(variant);
    }

    /// <summary>List price of <paramref name="unit"/> in the line's current color.</summary>
    public decimal PriceFor(ProductUnitPriceDto unit) => PriceFor(unit, CurrentVariant);

    /// <summary>List price of <paramref name="variant"/> in the line's current unit.</summary>
    public decimal PriceFor(ProductVariantSearchDto variant)
    {
        var unit = Units.FirstOrDefault(u => u.UnitName == UnitName);
        return unit is null ? variant.EffectivePrice : PriceFor(unit, variant);
    }

    private ProductVariantSearchDto? CurrentVariant
        => Variants.FirstOrDefault(v => v.VariantId == VariantId);

    /// <summary>A color's price applies to the base unit only; other units keep their own price.</summary>
    private decimal PriceFor(ProductUnitPriceDto unit, ProductVariantSearchDto? variant)
        => variant is not null && unit.UnitName == Units[0].UnitName
            ? variant.EffectivePrice
            : unit.SalePrice;
}
