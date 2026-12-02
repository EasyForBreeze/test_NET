using System.Globalization;

namespace WebApi.Http;

public static class IsoParsing
{
    private static readonly string[] DateTimeFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mmK",
        "yyyy-MM-dd"
    ];

    // решение: принимаем только ISO 8601. Значение без смещения считается UTC, со смещением
    // приводится к UTC — Kind всегда Utc, чего требует Npgsql для timestamptz.
    public static bool TryParseUtcDateTime(string? value, out DateTime result)
    {
        result = default;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var timestamp = value.Trim().Replace(',', '.');
        var separator = timestamp.IndexOf('.');
        if (separator >= 0 && (separator + 1 == timestamp.Length || !char.IsAsciiDigit(timestamp[separator + 1])))
        {
            return false;
        }

        if (!DateTimeOffset.TryParseExact(
                timestamp,
                DateTimeFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var parsed))
        {
            return false;
        }

        result = parsed.UtcDateTime;

        return true;
    }

    public static bool TryParseDate(string? value, out DateOnly result)
    {
        result = default;

        return !string.IsNullOrWhiteSpace(value)
            && DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out result);
    }

    public static bool TryParseId(string? value, out long result)
    {
        result = default;

        return !string.IsNullOrWhiteSpace(value)
            && long.TryParse(value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result);
    }
}
