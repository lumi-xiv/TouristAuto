using System.Collections.Generic;
using System.Linq;

namespace TouristAuto.Routes;

/// <summary>
/// Whether the game runs fast enough for jumps. A jump and its forward move are sent together; at the 15 fps the game
/// falls to in the background they no longer start together, and the jump goes straight up or off its line (4 trips
/// out of 4 fell, 22 and 23/12/2026: 67-71 ms from the request to the takeoff instead of about 20).
/// </summary>
public sealed class FramePace
{
    private const int Frames = 5;

    /// <summary>Longest frame jumps are made with. Known to fail: 15 fps (67 ms), and 20 fps (50 ms), where the same routes as at
    /// 50 fps fell on every try (vistas 165, 263 and 300, 27/12/2026). 30 fps, a setting of the game, was never seen.</summary>
    private const double MaxFrameMs = 40;

    private readonly Queue<double> _last = new();

    /// <summary>Enough frames were seen to tell.</summary>
    public bool Known => _last.Count == Frames;

    public bool Ready => Known && Median <= MaxFrameMs;

    public int FramesPerSecond => Known && Median > 0 ? (int)System.Math.Round(1000 / Median) : 0;

    /// <summary>The median: a single hitch (loading, another plugin) says nothing of the pace.</summary>
    private double Median => _last.Order().ElementAt(Frames / 2);

    public void Add(double milliseconds)
    {
        if (Known)
        {
            _last.Dequeue();
        }

        _last.Enqueue(milliseconds);
    }

    public void Reset() => _last.Clear();
}
