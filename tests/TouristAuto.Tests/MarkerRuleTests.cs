using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class MarkerRuleTests
{
    [Theory]
    // ARR vistas: the game shows no marker, the option decides, logged ones only when simulated.
    [InlineData(true, false, false, true, true)]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, true, true, true, true)]
    [InlineData(true, true, true, false, false)]
    // Later vistas: the game shows its own marker until they are logged, so only a simulated one needs ours.
    [InlineData(false, false, false, true, false)]
    [InlineData(false, false, true, true, false)]
    [InlineData(false, true, false, true, false)]
    [InlineData(false, true, true, true, true)]
    [InlineData(false, true, true, false, true)]
    public void Marker_is_shown(bool arr, bool logged, bool simulated, bool arrOption, bool shown) =>
        Assert.Equal(shown, MarkerRule.Shows(arr, logged, simulated, arrOption, target: false));

    [Theory]
    // The vista of the trip: always marked, by the plugin or by the game.
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, true, true)]
    [InlineData(false, false, true, false)] // the game marks it already
    public void The_vista_of_the_trip_is_marked(bool arr, bool logged, bool arrOption, bool shown) =>
        Assert.Equal(shown, MarkerRule.Shows(arr, logged, simulated: false, arrOption, target: true));
}
