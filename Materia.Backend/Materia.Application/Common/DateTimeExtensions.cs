namespace Materia.Application.Common;

public static class DateTimeExtensions
{
    /// <summary>
    /// The same instant in UTC, the only kind PostgreSQL accepts for <c>timestamptz</c>.
    /// A value without a time zone is taken to be UTC already.
    /// </summary>
    public static DateTime AsUtc(this DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
