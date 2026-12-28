namespace TouristAuto.Domain;

/// <summary>Which vistas get a marker from the plugin.</summary>
public static class MarkerRule
{
    /// <param name="arr">The game never marks ARR vistas; it marks the later ones until they are logged.</param>
    /// <param name="loggedByGame">Really logged, whatever the simulation says.</param>
    /// <param name="arrOption">Option "Add markers for ARR vistas not logged yet".</param>
    /// <param name="target">The plugin is going there: always marked, logged or not.</param>
    public static bool Shows(bool arr, bool loggedByGame, bool simulated, bool arrOption, bool target) =>
        target ? arr || loggedByGame
        : arr ? arrOption && (!loggedByGame || simulated) : loggedByGame && simulated;
}
