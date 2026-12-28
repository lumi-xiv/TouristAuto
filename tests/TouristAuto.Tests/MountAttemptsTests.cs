using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class MountAttemptsTests
{
    private static TimeSpan T(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Ready_character_asks_at_once()
    {
        Assert.Equal(MountAction.Request, MountAttempts.CreateDefault().Next(T(0), ready: true, busy: false));
    }

    [Fact]
    public void Waits_for_the_character_to_be_ready()
    {
        var attempts = MountAttempts.CreateDefault();
        Assert.Equal(MountAction.Wait, attempts.Next(T(0.05), ready: false, busy: false));
        Assert.Equal(0, attempts.Requests);
        Assert.Equal(MountAction.Request, attempts.Next(T(0.3), ready: true, busy: false));
        Assert.Equal(1, attempts.Requests);
    }

    /// <summary>Vista 35, 23/12/2026: the only request was refused ("Invalid target") and never made again.</summary>
    [Fact]
    public void Asks_again_a_second_after_a_dropped_request()
    {
        var attempts = MountAttempts.CreateDefault();
        attempts.Next(T(0), ready: true, busy: false);
        Assert.Equal(MountAction.Wait, attempts.Next(T(0.9), ready: true, busy: false));
        Assert.Equal(MountAction.Request, attempts.Next(T(1), ready: true, busy: false));
    }

    [Fact]
    public void Never_asks_while_the_mount_is_being_called()
    {
        var attempts = MountAttempts.CreateDefault();
        attempts.Next(T(0), ready: true, busy: false);
        Assert.Equal(MountAction.Wait, attempts.Next(T(1.2), ready: true, busy: true));
        Assert.Equal(1, attempts.Requests);
    }

    [Fact]
    public void Gives_up_after_eight_seconds_and_several_requests()
    {
        var attempts = MountAttempts.CreateDefault();
        for (var i = 0; i < 8; i++)
        {
            Assert.Equal(MountAction.Request, attempts.Next(T(i), ready: true, busy: false));
        }

        Assert.Equal(MountAction.GiveUp, attempts.Next(T(8), ready: true, busy: false));
        Assert.Equal(8, attempts.Requests);
    }

    [Fact]
    public void Gives_up_when_the_character_never_gets_ready()
    {
        Assert.Equal(MountAction.GiveUp, MountAttempts.CreateDefault().Next(T(8), ready: false, busy: false));
    }

    [Fact]
    public void A_call_started_late_may_finish_but_not_last_forever()
    {
        var attempts = MountAttempts.CreateDefault();
        Assert.Equal(MountAction.Wait, attempts.Next(T(8.5), ready: true, busy: true));
        Assert.Equal(MountAction.GiveUp, attempts.Next(T(12), ready: true, busy: true));
    }

    [Fact]
    public void Reset_starts_over_for_the_next_trip()
    {
        var attempts = MountAttempts.CreateDefault();
        attempts.Next(T(5), ready: true, busy: false);
        attempts.Reset();
        Assert.Equal(0, attempts.Requests);
        Assert.Equal(MountAction.Request, attempts.Next(T(0), ready: true, busy: false));
    }
}
