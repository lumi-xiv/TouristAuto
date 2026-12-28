using System.Numerics;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class SpotCheckTests
{
    [Fact]
    public void Vista_point_on_a_shelf_needs_a_jump()
    {
        // #9 Old Gridania (20/12/2026): vista point on top of a shelf, walkable ground at its foot.
        var problem = SpotCheck.Problem(new Vector3(81.59f, 12.70f, -167.38f), new Vector3(80.62f, 10.0f, -167.96f));
        Assert.Equal("vista point is 2.7y above the walkable ground, it probably needs a jump", problem);
    }

    [Fact]
    public void Usual_level_point_one_yalm_above_ground_is_fine() =>
        Assert.Null(SpotCheck.Problem(new Vector3(10, 11, 10), new Vector3(10.5f, 10, 10)));

    [Fact]
    public void Far_reachable_spot_is_reported() =>
        Assert.Equal("reachable spot 10y from the vista point, check the position",
            SpotCheck.Problem(new Vector3(0, 10, 0), new Vector3(10, 10, 0)));

    private static readonly Vector3 Vista9 = new(81.59f, 12.70f, -167.375f);

    [Fact]
    public void Emote_on_the_shelf_of_vista_9_is_fine() =>
        // Last point of the replay of 20/12/2026, 03:41 (Lumi confirmed the character stood on the shelf).
        Assert.Null(SpotCheck.EmoteProblem(Vista9, new Vector3(81.38f, 12.70f, -167.51f)));

    [Fact]
    public void Emote_at_the_foot_of_the_shelf_is_reported() =>
        Assert.Equal("emote played 2.7y below the vista point",
            SpotCheck.EmoteProblem(Vista9, new Vector3(80.62f, 10.0f, -167.96f)));

    [Fact]
    public void Emote_on_the_ground_under_a_usual_point_is_fine() =>
        Assert.Null(SpotCheck.EmoteProblem(new Vector3(10, 11, 10), new Vector3(10, 10, 10.5f)));

    [Fact]
    public void Emote_away_from_the_point_is_reported() =>
        Assert.Equal("emote played 3.0y from the vista point",
            SpotCheck.EmoteProblem(new Vector3(10, 11, 10), new Vector3(13, 10, 10)));
}
