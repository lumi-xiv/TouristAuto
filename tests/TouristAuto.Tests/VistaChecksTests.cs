using System.Numerics;
using TouristAuto.Domain;
using TouristAuto.Routes;
using Xunit;

namespace TouristAuto.Tests;

public class VistaChecksTests
{
    private const string Here = "1.00,2.00,3.00";
    private const string Elsewhere = "9.00,2.00,3.00";

    private static readonly DateTimeOffset Monday = new(2026, 12, 21, 20, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Tuesday = Monday.AddDays(1);

    private readonly Dictionary<int, VistaCheck> _local = [];
    private readonly Dictionary<int, VistaCheck> _shipped = [];
    private int _saves;

    private VistaChecks Checks => new(_local, _shipped, () => _saves++);

    private static TourResult Result(TourOutcome outcome, float? margin = null, string? reason = null) =>
        new(38, "Vista", outcome, "check", TimeSpan.FromSeconds(40), reason, Margin: margin);

    private static VistaCheck Proof(ProvenBy by, string way = Here) => new() { Way = way, By = by, ProvenAt = Monday, Margin = 0.5f };

    [Fact]
    public void A_vista_never_tried_is_unknown() => Assert.Equal(CheckState.Unknown, Checks.StatusOf(38, Here).State);

    [Fact]
    public void Logged_by_the_game_is_verified_and_saved()
    {
        Checks.Record(Here, Result(TourOutcome.Logged, 0.31f), Monday);

        Assert.Equal(new CheckStatus(CheckState.Verified, Monday, 0.31f, null, null), Checks.StatusOf(38, Here));
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void Logged_by_the_game_is_verified_even_out_of_the_zone_we_know()
    {
        Checks.Record(Here, Result(TourOutcome.Logged, -0.2f), Monday);

        Assert.Equal(CheckState.Verified, Checks.StatusOf(38, Here).State);
    }

    [Fact]
    public void Replayed_in_the_zone_is_checked()
    {
        Checks.Record(Here, Result(TourOutcome.SimulatedOk, 0f), Monday);

        Assert.Equal(new CheckStatus(CheckState.Checked, Monday, 0f, null, null), Checks.StatusOf(38, Here));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-0.01f)]
    public void Replayed_without_a_zone_or_out_of_it_proves_nothing(float? margin)
    {
        Checks.Record(Here, Result(TourOutcome.SimulatedOk, margin), Monday);

        Assert.Equal(CheckState.Unknown, Checks.StatusOf(38, Here).State);
        Assert.Equal(0, _saves);
    }

    [Theory]
    [InlineData(TourOutcome.Skipped)]
    [InlineData(TourOutcome.Stopped)]
    [InlineData(TourOutcome.Interrupted)]
    [InlineData(TourOutcome.PuzzleStart)]
    public void What_says_nothing_about_the_vista_changes_nothing(TourOutcome outcome)
    {
        Checks.Record(Here, Result(TourOutcome.SimulatedOk, 0.5f), Monday);
        Checks.Record(Here, Result(outcome, null, "a fight"), Tuesday);

        Assert.Equal(new CheckStatus(CheckState.Checked, Monday, 0.5f, null, null), Checks.StatusOf(38, Here));
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void A_failure_is_to_fix_with_its_reason()
    {
        Checks.Record(Here, Result(TourOutcome.Failed, null, "stuck 6y away"), Monday);

        Assert.Equal(new CheckStatus(CheckState.ToFix, null, null, "stuck 6y away", Monday), Checks.StatusOf(38, Here));
    }

    [Fact]
    public void A_failure_without_a_reason_still_says_where_it_ended()
    {
        Checks.Record(Here, Result(TourOutcome.Failed), Monday);

        Assert.Equal("failed at check", Checks.StatusOf(38, Here).Problem);
    }

    [Fact]
    public void A_failure_that_is_not_about_the_vista_changes_nothing()
    {
        // 26/12/2026: seated on the chair of vista 36, every teleport was refused.
        Checks.Record(Here, Result(TourOutcome.Failed, null, "the teleport did not happen") with { Unrelated = true }, Monday);

        Assert.Equal(CheckState.Unknown, Checks.StatusOf(38, Here).State);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void The_last_try_decides_for_a_checked_vista()
    {
        Checks.Record(Here, Result(TourOutcome.SimulatedOk, 0.5f), Monday);
        Checks.Record(Here, Result(TourOutcome.Failed, null, "stuck"), Tuesday);
        Assert.Equal(CheckState.ToFix, Checks.StatusOf(38, Here).State);

        Checks.Record(Here, Result(TourOutcome.SimulatedOk, 0.4f), Tuesday);
        Assert.Equal(new CheckStatus(CheckState.Checked, Tuesday, 0.4f, null, null), Checks.StatusOf(38, Here));
    }

    [Fact]
    public void The_proof_of_the_game_survives_a_failed_replay_which_stays_visible()
    {
        Checks.Record(Here, Result(TourOutcome.Logged, 0.31f), Monday);
        Checks.Record(Here, Result(TourOutcome.Failed, -1f, "stuck"), Tuesday);
        Assert.Equal(new CheckStatus(CheckState.Verified, Monday, 0.31f, "stuck", Tuesday), Checks.StatusOf(38, Here));

        Checks.Record(Here, Result(TourOutcome.SimulatedOk, 0.1f), Tuesday);
        Assert.Equal(new CheckStatus(CheckState.Verified, Monday, 0.31f, null, null), Checks.StatusOf(38, Here));
    }

    [Fact]
    public void A_proof_does_not_hold_for_another_goal()
    {
        Checks.Record(Here, Result(TourOutcome.Logged, 0.31f), Monday);
        Assert.Equal(CheckState.Unknown, Checks.StatusOf(38, Elsewhere).State);

        // Nor does it come back with the first result at the new goal.
        Checks.Record(Elsewhere, Result(TourOutcome.Failed, null, "stuck"), Tuesday);
        Assert.Equal(new CheckStatus(CheckState.ToFix, null, null, "stuck", Tuesday), Checks.StatusOf(38, Elsewhere));
    }

    [Fact]
    public void A_shipped_proof_counts_until_a_try_here_says_otherwise()
    {
        _shipped[38] = Proof(ProvenBy.Zone);
        Assert.Equal(CheckState.Checked, Checks.StatusOf(38, Here).State);

        Checks.Record(Here, Result(TourOutcome.Failed, null, "stuck"), Tuesday);
        Assert.Equal(CheckState.ToFix, Checks.StatusOf(38, Here).State);
    }

    [Fact]
    public void The_best_proof_of_the_two_is_kept()
    {
        _shipped[38] = Proof(ProvenBy.Game);
        Checks.Record(Here, Result(TourOutcome.SimulatedOk, 0.1f), Tuesday);
        Assert.Equal(new CheckStatus(CheckState.Verified, Monday, 0.5f, null, null), Checks.StatusOf(38, Here));

        Checks.Record(Here, Result(TourOutcome.Failed, null, "stuck"), Tuesday);
        Assert.Equal(new CheckStatus(CheckState.Verified, Monday, 0.5f, "stuck", Tuesday), Checks.StatusOf(38, Here));
    }

    [Fact]
    public void A_shipped_proof_for_another_goal_does_not_count()
    {
        _shipped[38] = Proof(ProvenBy.Game, Elsewhere);

        Assert.Equal(CheckState.Unknown, Checks.StatusOf(38, Here).State);
    }

    [Fact]
    public void The_way_changes_with_the_goal_or_the_route_only()
    {
        List<RoutePoint> route = [new(new Vector3(1, 2, 3), false), new(new Vector3(4, 2, 3), true)];
        List<RoutePoint> moved = [new(new Vector3(1, 2, 3), false), new(new Vector3(4.5f, 2, 3), true)];

        Assert.Equal("1.00,-2.50,3.00", VistaChecks.WayOf(new Vector3(1.001f, -2.5f, 3), null));
        Assert.Equal("0.00,0.00,0.00", VistaChecks.WayOf(new Vector3(-0.001f, 0, 0), null));
        // The end of a route is one of its points: the goal of the vista does not matter then.
        Assert.Equal(VistaChecks.WayOf(Vector3.Zero, route), VistaChecks.WayOf(Vector3.One, route));
        Assert.NotEqual(VistaChecks.WayOf(Vector3.Zero, route), VistaChecks.WayOf(Vector3.Zero, moved));
        Assert.StartsWith("route ", VistaChecks.WayOf(Vector3.Zero, route));
    }
}
