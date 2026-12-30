using System.Globalization;
using System.Text.RegularExpressions;
using MudBlazor;

namespace Materia.WebUi.Components.Shared;

/// <summary>
/// Reads and shows numbers the Indonesian way in <c>MudNumericField</c>, whose default is the
/// invariant culture (where <c>50.000</c> means fifty). Mirrors the rules of the Android app.
/// </summary>
public static partial class NumberText
{
    private static readonly NumberFormatInfo Indonesian = new()
    {
        NumberGroupSeparator = ".",
        NumberDecimalSeparator = ",",
    };

    public static IReversibleConverter<decimal, string?> Rupiah { get; } =
        Conversions.From<decimal, string?>(FormatRupiah, text => ParseRupiah(text) ?? 0m);

    public static IReversibleConverter<decimal?, string?> OptionalRupiah { get; } =
        Conversions.From<decimal?, string?>(
            value => value is { } amount ? FormatRupiah(amount) : null, ParseRupiah);

    public static IReversibleConverter<decimal, string?> Quantity { get; } =
        Conversions.From<decimal, string?>(FormatQuantity, text => ParseQuantity(text) ?? 0m);

    /// <summary>Whole rupiah: dots and commas only group digits, a trailing <c>,00</c> is dropped.</summary>
    public static decimal? ParseRupiah(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var whole = TrailingCents().Replace(text.Trim(), "");
        return decimal.Parse(NonDigits().Replace(whole, ""), NumberStyles.None, CultureInfo.InvariantCulture);
    }

    public static string FormatRupiah(decimal value) => value.ToString("N0", Indonesian);

    /// <summary>Accepts both <c>2,5</c> and <c>2.5</c>; quantities are never grouped.</summary>
    public static decimal? ParseQuantity(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? null
            : decimal.Parse(
                text.Trim().Replace(',', '.'),
                NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture);

    public static string FormatQuantity(decimal value) => value.ToString("0.###", Indonesian);

    [GeneratedRegex(@"[.,]\d{1,2}$")]
    private static partial Regex TrailingCents();

    [GeneratedRegex(@"\D")]
    private static partial Regex NonDigits();
}
