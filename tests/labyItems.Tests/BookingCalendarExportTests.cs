using labyItems.Models.Calendar;
using labyItems.Services;
using System.Text;
using Xunit;

namespace labyItems.Tests;

public class BookingCalendarExportTests
{
    [Theory]
    [InlineData("{role}: {threshold}", true)]
    [InlineData("Laby", true)]
    [InlineData("caves - {role}: {threshold}", true)]
    [InlineData("{name}", false)]
    [InlineData("{role:format}", false)]
    [InlineData("{role", false)]
    [InlineData("{role}}", false)]
    [InlineData("{Role}", false)]
    [InlineData("{role}{threshold}", true)]
    [InlineData("Labyrinthe", true)]
    [InlineData(" ", false)]
    [InlineData("", false)]
    public void TemplateAllowsOnlySupportedPlaceholders(string template, bool expected)
        => Assert.Equal(expected, BookingCalendarExport.IsValidTemplate(template));

    [Fact]
    public void ExportsEveryBookingWithDateTimeAndEscapedTitle()
    {
        var bookings = new[]
        {
            new CalendarEventRecord { Id = "1", Date = new DateTime(2027, 1, 2), MyBookedRole = CalendarEventRole.Referee, Threshold = "Max 500, A; B" },
            new CalendarEventRecord { Id = "2", Date = new DateTime(2027, 7, 3), MyBookedRole = CalendarEventRole.Crew, Threshold = "No-Max" }
        };
        var ics = BookingCalendarExport.Create(bookings, BookingCalendarExport.DefaultTemplate, "account", DateTimeOffset.UnixEpoch);

        Assert.Equal(2, ics.Split("BEGIN:VEVENT").Length - 1);
        Assert.Contains("DTSTART:20270102T090000\r\nDTEND:20270102T180000", ics);
        Assert.Contains("SUMMARY:Ref: Max 500\\, A\\; B", ics);
        Assert.Contains("DTSTART:20270703T090000", ics);
        Assert.Contains("SUMMARY:Crew: No-Max", ics);
    }

    [Theory]
    [InlineData(CalendarEventRole.Player, "Player")]
    [InlineData(CalendarEventRole.Referee, "Ref")]
    [InlineData(CalendarEventRole.ARef, "A-ref")]
    [InlineData(CalendarEventRole.Crew, "Crew")]
    public void ExportsEachRole(CalendarEventRole role, string expected)
    {
        var booking = new CalendarEventRecord { Id = "1", Date = new DateTime(2027, 1, 2), MyBookedRole = role, Threshold = "500" };
        var ics = BookingCalendarExport.Create([booking], "caves - {role}: {threshold}", "account", DateTimeOffset.UnixEpoch);
        Assert.Contains($"SUMMARY:caves - {expected}: 500\r\n", ics);
    }

    [Fact]
    public void EventIdsAreStableAndSeparatedByAccount()
    {
        var booking = new CalendarEventRecord { Id = "1", Date = new DateTime(2027, 1, 2), MyBookedRole = CalendarEventRole.Player };
        string GetUid(string account, DateTimeOffset generatedAt) => BookingCalendarExport.Create([booking], "Laby", account, generatedAt)
            .Split("\r\n").Single(line => line.StartsWith("UID:", StringComparison.Ordinal));

        Assert.Equal(GetUid("account-a", DateTimeOffset.UnixEpoch), GetUid("account-a", DateTimeOffset.UtcNow));
        Assert.NotEqual(GetUid("account-a", DateTimeOffset.UnixEpoch), GetUid("account-b", DateTimeOffset.UnixEpoch));
        Assert.DoesNotContain("account-a", GetUid("account-a", DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void FoldsUtf8LinesAndEscapesNewlinesWithoutCreatingProperties()
    {
        var title = new string('a', 65) + "\u00e9;\\\r\nLOCATION:Injected";
        var booking = new CalendarEventRecord { Id = "1", Date = new DateTime(2027, 1, 2), MyBookedRole = CalendarEventRole.ARef, Threshold = title };
        var ics = BookingCalendarExport.Create([booking], "{threshold}", "account", DateTimeOffset.UnixEpoch);
        var lines = ics.Split("\r\n");
        Assert.All(lines, line => Assert.True(Encoding.UTF8.GetByteCount(line) <= 75));
        var unfolded = ics.Replace("\r\n ", "", StringComparison.Ordinal);
        Assert.Contains("SUMMARY:" + new string('a', 65) + "\u00e9\\;\\\\\\nLOCATION:Injected\r\n", unfolded);
        Assert.DoesNotContain("\r\nLOCATION:", ics);
    }

    [Fact]
    public void RejectsUnknownPlaceholdersAndSkipsUnbookedEvents()
    {
        var booking = new CalendarEventRecord { Id = "1", Date = new DateTime(2027, 1, 2) };
        Assert.Throws<ArgumentException>(() => BookingCalendarExport.Create([booking], "{name}", "account", DateTimeOffset.UnixEpoch));
        var ics = BookingCalendarExport.Create([booking], "Labyrinthe", "account", DateTimeOffset.UnixEpoch);
        Assert.DoesNotContain("BEGIN:VEVENT", ics);
    }
}