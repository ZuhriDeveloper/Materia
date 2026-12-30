using FluentAssertions;
using Materia.WebUi.Components.Shared;

namespace Materia.Tests.WebUi;

public class NumberTextTests
{
    [Theory]
    [InlineData("50.000", 50_000)]
    [InlineData("50,000", 50_000)]
    [InlineData("50000", 50_000)]
    [InlineData("1.250.000", 1_250_000)]
    [InlineData("Rp 50.000", 50_000)]
    [InlineData("50.000,00", 50_000)]
    [InlineData("50,000.75", 50_000)]
    [InlineData("0", 0)]
    public void Rupiah_reads_separators_as_thousands(string text, int expected)
        => NumberText.ParseRupiah(text).Should().Be(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Empty_rupiah_text_has_no_value(string? text)
        => NumberText.ParseRupiah(text).Should().BeNull();

    [Theory]
    [InlineData(0, "0")]
    [InlineData(500, "500")]
    [InlineData(50_000, "50.000")]
    [InlineData(1_250_000, "1.250.000")]
    public void Rupiah_is_shown_with_dots_and_reads_back_unchanged(int amount, string expected)
    {
        NumberText.FormatRupiah(amount).Should().Be(expected);
        NumberText.ParseRupiah(expected).Should().Be(amount);
    }

    [Theory]
    [InlineData("2,5", "2.5")]
    [InlineData("2.5", "2.5")]
    [InlineData("0,25", "0.25")]
    [InlineData("12", "12")]
    public void Quantity_accepts_comma_or_dot_as_the_decimal_sign(string text, string expected)
        => NumberText.ParseQuantity(text).Should().Be(
            decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void Unreadable_quantity_is_reported_instead_of_guessed()
    {
        var act = () => NumberText.ParseQuantity("1.250,5");

        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Quantity_is_shown_with_a_comma_and_without_trailing_zeros()
    {
        NumberText.FormatQuantity(2.50m).Should().Be("2,5");
        NumberText.FormatQuantity(20m).Should().Be("20");
    }
}
