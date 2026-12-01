using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DataAccessLayer.Models;

namespace WebApi.Services.Schedule;

// решение: токен — позиция последней отданной строки (время начала и id) в base64url.
// Пагинация по ключу, а не по смещению: при сотнях тысяч занятий OFFSET дорог, а новые
// занятия не сдвигают уже пройденные страницы. id нужен, потому что время начала у занятий совпадает.
public static class ContinuationToken
{
    private const string Version = "v2";

    // решение: токен привязан к фильтрам запроса (from, to, roomId) через их отпечаток. Позиция
    // имеет смысл только в той выборке, где получена, поэтому токен с другими фильтрами — 400
    // «токен не разбирается». limit в отпечаток не входит: размер страницы менять между страницами можно.
    public static string Fingerprint(DateTime from, DateTime to, long? roomId)
    {
        var source = string.Create(
            CultureInfo.InvariantCulture,
            $"{from.Ticks}:{to.Ticks}:{roomId?.ToString(CultureInfo.InvariantCulture) ?? "-"}");

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)), 0, 8);
    }

    public static string Encode(ScheduleCursor cursor, string fingerprint)
    {
        var raw = string.Create(
            CultureInfo.InvariantCulture,
            $"{Version}:{cursor.StartsAt.Ticks}:{cursor.ClassId}:{fingerprint}");

        return Base64Url.EncodeToString(Encoding.UTF8.GetBytes(raw));
    }

    public static bool TryDecode(string? token, string fingerprint, out ScheduleCursor? cursor)
    {
        cursor = null;

        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        string raw;

        try
        {
            raw = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token));
        }
        catch (FormatException)
        {
            return false;
        }

        var parts = raw.Split(':');

        if (parts.Length != 4
            || parts[0] != Version
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var classId)
            || ticks > DateTime.MaxValue.Ticks
            || !string.Equals(parts[3], fingerprint, StringComparison.Ordinal))
        {
            return false;
        }

        cursor = new ScheduleCursor(new DateTime(ticks, DateTimeKind.Utc), classId);

        return true;
    }
}
