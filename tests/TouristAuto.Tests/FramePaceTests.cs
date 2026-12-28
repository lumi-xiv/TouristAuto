using System.Linq;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class FramePaceTests
{
    private static FramePace After(params double[] frames)
    {
        var pace = new FramePace();
        foreach (var ms in frames)
        {
            pace.Add(ms);
        }

        return pace;
    }

    [Fact]
    public void Not_known_before_a_few_frames()
    {
        Assert.False(After(16, 16, 16, 16).Known);
        Assert.False(After(16, 16, 16, 16).Ready);
        Assert.True(After(16, 16, 16, 16, 16).Ready);
    }

    [Fact]
    public void The_background_limit_of_the_game_is_too_slow_for_jumps()
    {
        // Vista 165, 23/12/2026 23:04:30: 67 ms per frame, the jump went straight up.
        var pace = After(67, 67, 67, 67, 67);
        Assert.True(pace.Known);
        Assert.False(pace.Ready);
        Assert.Equal(15, pace.FramesPerSecond);
    }

    [Fact] // vistas 165, 263 and 300, 27/12/2026, screen off: 24 falls out of 24 tries
    public void The_20_fps_of_a_screen_turned_off_are_too_slow_for_jumps()
    {
        var pace = After(50, 50, 50, 50, 50);
        Assert.False(pace.Ready);
        Assert.Equal(20, pace.FramesPerSecond);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(33.3)] // the 30 fps setting of the game
    public void Slow_but_steady_games_can_jump(double ms) => Assert.True(After([.. Enumerable.Repeat(ms, 5)]).Ready);

    [Fact]
    public void A_single_hitch_changes_nothing() => Assert.True(After(16, 16, 300, 16, 16).Ready);

    [Fact]
    public void Ready_again_a_few_frames_after_the_limit_is_gone()
    {
        var pace = After(67, 67, 67, 67, 67, 16, 16);
        Assert.False(pace.Ready);
        pace.Add(16);
        Assert.True(pace.Ready);
    }

    [Fact]
    public void Reset_forgets_everything()
    {
        var pace = After(16, 16, 16, 16, 16);
        pace.Reset();
        Assert.False(pace.Known);
    }
}
