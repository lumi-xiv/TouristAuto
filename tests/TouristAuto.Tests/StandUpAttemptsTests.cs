using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class StandUpAttemptsTests
{
    private static TimeSpan T(double seconds) => TimeSpan.FromSeconds(100 + seconds);

    [Fact]
    public void Standing_needs_nothing() => Assert.Equal(StandUpAction.Standing, new StandUpAttempts().Next(seated: false, T(0)));

    [Fact]
    public void The_same_emote_first_then_a_jump_then_it_gives_up()
    {
        var attempts = new StandUpAttempts();

        Assert.Equal(StandUpAction.Emote, attempts.Next(true, T(0)));
        Assert.Equal(StandUpAction.Wait, attempts.Next(true, T(1.9)));
        Assert.Equal(StandUpAction.Jump, attempts.Next(true, T(2)));
        Assert.Equal(StandUpAction.Wait, attempts.Next(true, T(3.9)));
        Assert.Equal(StandUpAction.GiveUp, attempts.Next(true, T(4)));
    }

    [Fact]
    public void The_emote_is_not_played_again_while_the_player_gets_up()
    {
        var attempts = new StandUpAttempts();
        attempts.Next(true, T(0));

        Assert.Equal(StandUpAction.Wait, attempts.Next(true, T(0.5)));
        Assert.Equal(StandUpAction.Standing, attempts.Next(false, T(1)));
    }

    [Fact]
    public void Seated_again_later_starts_over()
    {
        var attempts = new StandUpAttempts();
        attempts.Next(true, T(0));
        attempts.Next(false, T(1));

        Assert.Equal(StandUpAction.Emote, attempts.Next(true, T(60)));
    }

    [Fact]
    public void Giving_up_starts_over_too()
    {
        var attempts = new StandUpAttempts();
        attempts.Next(true, T(0));
        attempts.Next(true, T(2));
        Assert.Equal(StandUpAction.GiveUp, attempts.Next(true, T(4)));

        Assert.Equal(StandUpAction.Emote, attempts.Next(true, T(30)));
    }
}
