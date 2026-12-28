namespace TouristAuto.Domain;

/// <summary>The order of a check tour: what is most likely to fail first, so that a tour stopped early is still worth it.</summary>
public static class CheckOrder
{
    /// <summary>In a check tour, failures are what is looked for: more of them in a row are normal.</summary>
    public const int MaxFailuresInARow = 10;

    private const float Narrow = 1f;

    /// <param name="hasApproach">A position was given for the vista, out of its zone.</param>
    /// <returns>0: its position was wrong; 1: a side of its zone is under 1 yalm from the centre; 2: the others.</returns>
    public static int Of(VistaZone? zone, bool hasApproach) =>
        hasApproach ? 0
        : zone is { HalfSize: var half } && float.Min(half.Y, float.Min(half.X, half.Z)) < Narrow ? 1
        : 2;
}
