using System;
using System.Collections.Generic;

namespace TouristAuto.Domain;

/// <summary>
/// Caches <see cref="VistaConditions.FindWindow"/> per vista: a found window stays valid until it ends;
/// "nothing found" is retried after <see cref="RetryWhenNotFound"/>.
/// </summary>
public sealed class AvailabilityCache
{
    public static readonly TimeSpan RetryWhenNotFound = TimeSpan.FromMinutes(1);

    private readonly Dictionary<int, (AvailabilityWindow? Window, DateTimeOffset ValidUntil)> _entries = [];

    public AvailabilityWindow? Get(int key, VistaConditions conditions, DateTimeOffset now)
    {
        if (conditions.IsUnconditional)
        {
            return null;
        }

        if (_entries.TryGetValue(key, out var entry) && now < entry.ValidUntil)
        {
            return entry.Window;
        }

        var window = conditions.FindWindow(now);
        _entries[key] = (window, window?.End ?? now + RetryWhenNotFound);
        return window;
    }

    public void Clear() => _entries.Clear();
}
