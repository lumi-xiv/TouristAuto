using System;

namespace TouristAuto.Domain;

public enum MountAction
{
    Wait,
    Request,
    GiveUp,
}

/// <summary>
/// Decides when to ask for the mount. The game may drop a request made right after a loading screen (vista 35,
/// 23/12/2026: 49 ms after, "Invalid target"), so it waits for the character to be ready and asks again until the
/// mount is being called. Times are counted from the start of the mount step.
/// </summary>
public sealed class MountAttempts(TimeSpan retry, TimeSpan timeout, TimeSpan busyTimeout)
{
    private TimeSpan? _lastRequest;

    /// <summary>
    /// One request per second for 8 s. A call takes about 2 s: one that starts late may finish, up to 12 s in all.
    /// </summary>
    public static MountAttempts CreateDefault() => new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(12));

    public int Requests { get; private set; }

    public void Reset()
    {
        _lastRequest = null;
        Requests = 0;
    }

    /// <param name="elapsed">Time since the start of the mount step.</param>
    /// <param name="ready">The character is loaded and can be targeted (a mount is cast on oneself).</param>
    /// <param name="busy">The mount is being called.</param>
    public MountAction Next(TimeSpan elapsed, bool ready, bool busy)
    {
        if (elapsed >= (busy ? busyTimeout : timeout))
        {
            return MountAction.GiveUp;
        }

        if (busy || !ready || (_lastRequest is { } last && elapsed - last < retry))
        {
            return MountAction.Wait;
        }

        _lastRequest = elapsed;
        Requests++;
        return MountAction.Request;
    }
}
