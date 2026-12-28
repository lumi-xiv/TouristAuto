using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class VistaAlertsTests
{
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)] // already in the sightseeing log: nothing to warn about
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    public void Completed_vistas_are_skipped_when_asked(bool completed, bool skipCompleted, bool alerts) =>
        Assert.Equal(alerts, VistaAlerts.Wants(completed, skipCompleted));

    private static readonly DateTimeOffset Start = EorzeaClockTests.DayStart;
    private static readonly AvailabilityWindow Window = new(Start, Start.AddMinutes(10));
    private static readonly TimeSpan Lead = TimeSpan.FromSeconds(60);

    private static AlertKind? At(DateTimeOffset moment) => VistaAlerts.Due(Window, Lead, moment.AddSeconds(-1), moment);

    [Fact]
    public void Warns_once_before_the_opening_and_once_before_the_closing()
    {
        Assert.Null(At(Start.AddSeconds(-61)));
        Assert.Equal(AlertKind.Opens, At(Start.AddSeconds(-60)));
        Assert.Null(At(Start.AddSeconds(-59)));
        Assert.Null(At(Start));
        Assert.Equal(AlertKind.Closes, At(Window.End.AddSeconds(-60)));
        Assert.Null(At(Window.End.AddSeconds(-59)));
    }

    [Fact]
    public void Opening_missed_by_a_long_freeze_is_not_announced_late() =>
        Assert.Null(VistaAlerts.Due(Window, Lead, Start.AddSeconds(-70), Start.AddSeconds(5)));

    [Fact]
    public void Closing_is_not_announced_before_the_opening()
    {
        // A window shorter than the lead: its closing minus the lead comes before it opens.
        var lead = TimeSpan.FromMinutes(12);
        var moment = Window.End - lead;
        Assert.Null(VistaAlerts.Due(Window, lead, moment.AddSeconds(-1), moment));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(60, 60)]
    [InlineData(9999, 300)]
    public void Lead_stays_in_its_limits(int asked, int used) =>
        Assert.Equal(TimeSpan.FromSeconds(used), VistaAlerts.LeadOf(asked));

    [Fact]
    public void Text_tells_the_vista_and_the_time_left()
    {
        Assert.Equal("#009 Somewhere opens in 01:00", VistaAlerts.Text(AlertKind.Opens, 9, "Somewhere", TimeSpan.FromSeconds(60)));
        Assert.Equal("#009 Somewhere closes in 00:30", VistaAlerts.Text(AlertKind.Closes, 9, "Somewhere", TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void Only_the_default_colour_leaves_the_text_as_it_is()
    {
        foreach (var color in Enum.GetValues<AlertColor>())
        {
            Assert.Equal(color == AlertColor.Default, VistaAlerts.GameColorOf(color) == 0);
        }

        Assert.Equal(6, Enum.GetValues<AlertColor>().Select(VistaAlerts.GameColorOf).Distinct().Count());
    }
}

public class SnoozeTests
{
    private static readonly DateTimeOffset Now = EorzeaClockTests.DayStart;

    [Fact]
    public void Runs_for_the_time_asked_then_ends_by_itself()
    {
        var snooze = new Snooze();
        Assert.Null(snooze.Left(Now));

        snooze.Start(TimeSpan.FromMinutes(30), Now);
        Assert.Equal(TimeSpan.FromMinutes(30), snooze.Left(Now));
        Assert.Equal(TimeSpan.FromMinutes(1), snooze.Left(Now.AddMinutes(29)));
        Assert.Null(snooze.Left(Now.AddMinutes(30)));
    }

    [Fact]
    public void Can_be_ended_early()
    {
        var snooze = new Snooze();
        snooze.Start(TimeSpan.FromMinutes(30), Now);
        snooze.Stop();
        Assert.Null(snooze.Left(Now.AddMinutes(1)));
    }

    [Theory]
    [InlineData(5, "5 min")]
    [InlineData(30, "30 min")]
    [InlineData(60, "1 h")]
    [InlineData(120, "2 h")]
    public void Duration_reads_in_minutes_or_hours(int minutes, string text) => Assert.Equal(text, Snooze.NameOf(minutes));
}
