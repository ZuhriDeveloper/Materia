namespace Materia.WebUi.Services;

/// <summary>
/// Turns a calendar day picked in the UI into a query-string value for the API: a UTC instant,
/// escaped because the <c>+</c> of a time zone offset would otherwise arrive as a space.
/// </summary>
internal static class DateQuery
{
    public static string StartOfDay(DateTime day) => Format(day.Date);

    /// <summary>The last instant of the day, so an inclusive "to" filter covers all of it.</summary>
    public static string EndOfDay(DateTime day) => Format(day.Date.AddDays(1).AddTicks(-1));

    private static string Format(DateTime local) => Uri.EscapeDataString(local.ToUniversalTime().ToString("O"));
}
