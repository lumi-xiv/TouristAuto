namespace TouristAuto.Domain;

/// <summary>
/// Vistas #21 to #80 do not open when the first 20 are logged, but when the player then talks to Millith Ironheart
/// (Old Gridania). The game keeps it in the state of the sightseeing log: 0 closed, 1 for #1-20, 2 for #21-80.
/// </summary>
public static class ArrUnlock
{
    private const byte SecondPart = 2;

    /// <param name="state">PlayerState.SightseeingLogUnlockState.</param>
    /// <param name="anyLogged">One of #21-80 is logged: they are open, even if the state was not read right.</param>
    public static bool SecondPartOpen(byte state, bool anyLogged) => anyLogged || state >= SecondPart;
}
