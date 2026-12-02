using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using labyItems.Models.Calendar;

namespace labyItems.Services;

public static class BookingCalendarExport
{
    public const string DefaultTemplate = "{role}: {threshold}";
    public const string TemplatePreferenceKey = "calendar.export.title-template";

    public static bool IsValidTemplate(string? template)
    {
        if (string.IsNullOrWhiteSpace(template)) return false;
        for (var index = 0; index < template.Length; index++)
        {
            if (template[index] == '}') return false;
            if (template[index] != '{') continue;
            if (template.AsSpan(index).StartsWith("{role}", StringComparison.Ordinal)) index += 5;
            else if (template.AsSpan(index).StartsWith("{threshold}", StringComparison.Ordinal)) index += 10;
            else return false;
        }
        return true;
    }

    public static string Create(IEnumerable<CalendarEventRecord> bookings, string template, string accountKey, DateTimeOffset generatedAt)
    {
        if (!IsValidTemplate(template)) throw new ArgumentException("Invalid calendar title template.", nameof(template));
        if (string.IsNullOrWhiteSpace(accountKey)) throw new ArgumentException("An account is required.", nameof(accountKey));

        var result = new StringBuilder();
        AppendLine(result, "BEGIN:VCALENDAR");
        AppendLine(result, "VERSION:2.0");
        AppendLine(result, "PRODID:-//labyItems//Bookings//EN");
        AppendLine(result, "CALSCALE:GREGORIAN");
        foreach (var booking in bookings.Where(booking => booking.MyBookedRole.HasValue))
        {
            var role = booking.MyBookedRole!.Value switch
            {
                CalendarEventRole.Referee => "Ref",
                CalendarEventRole.ARef => "A-ref",
                CalendarEventRole.Crew => "Crew",
                _ => "Player"
            };
            var title = template.Replace("{role}", role, StringComparison.Ordinal)
                .Replace("{threshold}", booking.Threshold ?? string.Empty, StringComparison.Ordinal);
            var uid = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(accountKey + "\n" + booking.Id)));
            AppendLine(result, "BEGIN:VEVENT");
            AppendLine(result, "UID:" + uid + "@labyitems");
            AppendLine(result, "DTSTAMP:" + generatedAt.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture));
            AppendLine(result, "DTSTART:" + booking.Date.Date.AddHours(9).ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture));
            AppendLine(result, "DTEND:" + booking.Date.Date.AddHours(18).ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture));
            AppendLine(result, "SUMMARY:" + Escape(title));
            AppendLine(result, "END:VEVENT");
        }
        AppendLine(result, "END:VCALENDAR");
        return result.ToString();
    }

    private static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal).Replace(",", "\\,", StringComparison.Ordinal)
        .Replace(";", "\\;", StringComparison.Ordinal);

    private static void AppendLine(StringBuilder output, string line)
    {
        var bytes = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > 75)
            {
                output.Append("\r\n ");
                bytes = 1;
            }
            output.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
        }
        output.Append("\r\n");
    }
}