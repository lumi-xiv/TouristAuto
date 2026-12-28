using System.Numerics;

namespace TouristAuto.Domain;

/// <summary>
/// The place asked to MappingTheRealm: it may stop anywhere within <paramref name="Radius"/> of
/// <paramref name="Center"/>, height included, and prefers the side it comes from. A wide radius therefore sends it to
/// the edge of a narrow spot (#214 Fort Jobb, 26/12/2026: 1.4 yalms, it came down beside the ledge).
/// </summary>
public readonly record struct DriverGoal(Vector3 Center, float Radius)
{
    /// <summary>No more than the distance at which the emote is played.</summary>
    private const float StopRadius = 1f;

    /// <summary>After A Realm Reborn, the ground was measured from 0.2 yalm above the vista points to 1.4 below: aim at the
    /// middle.</summary>
    private const float GroundBelowVista = 0.6f;

    /// <param name="onGround">The vista point is on the ground itself, as for the vistas of A Realm Reborn. Aiming lower
    /// leads to the foot of the step they stand on (#001 Barracuda Piers, 26/12/2026).</param>
    public static DriverGoal ForVista(Vector3 point, bool onGround = false) =>
        new(onGround ? point : point - new Vector3(0, GroundBelowVista, 0), StopRadius);

    /// <summary>The first point of a recorded route is where the player stood: on the ground.</summary>
    public static DriverGoal ForRouteStart(Vector3 point) => new(point, StopRadius);
}
