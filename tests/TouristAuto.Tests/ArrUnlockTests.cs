using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class ArrUnlockTests
{
    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, false, false)] // #1-20 may all be logged: the player has not talked to Millith Ironheart yet
    [InlineData(2, false, true)]
    [InlineData(0, true, true)] // one of #21-80 is logged: they are open, whatever the state read
    public void The_second_part_opens_after_the_talk_with_Millith(byte state, bool anyLogged, bool open)
    {
        Assert.Equal(open, ArrUnlock.SecondPartOpen(state, anyLogged));
    }
}
