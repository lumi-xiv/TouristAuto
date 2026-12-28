using System;
using System.Collections.Generic;

namespace TouristAuto.Domain;

/// <summary>
/// Vistas the player already logged but wants to replay: they count as not done everywhere in the plugin
/// (list, markers, tours), except for the alerts (see <see cref="VistaAlerts.Wants"/>). The game will not log them again, so a replay succeeds once the
/// player arrived and the emote was played.
/// </summary>
/// <param name="store">0-based vista indices, kept in the configuration.</param>
/// <param name="onChanged">Called after every change (saves the configuration).</param>
public sealed class SimulationSet(ICollection<int> store, Action onChanged)
{
    public int Count => store.Count;

    public IEnumerable<int> Indices => store;

    public bool IsSimulated(int index) => store.Contains(index);

    public void Toggle(int index)
    {
        if (!store.Remove(index))
        {
            store.Add(index);
        }

        onChanged();
    }

    public void Clear()
    {
        store.Clear();
        onChanged();
    }

    public bool EffectiveComplete(int index, bool loggedByGame) => loggedByGame && !IsSimulated(index);
}
