using System;
using System.Collections.Generic;
using System.Linq;
using TouristAuto.Domain;
using TouristAuto.Routes;

namespace TouristAuto.Game;

/// <summary>
/// The jump puzzles that lead to a vista, for the "Jump puzzles" window: those of vistas.jsonc and those recorded in
/// game. A route without a jump is not one of them. The route files are read again at most once a second, and never while the player is being moved: a longer
/// frame changes the length of a jump with a run-up.
/// </summary>
/// <param name="moving">A trip, a tour, a replay or a recording is running.</param>
public sealed class VistaPuzzles(VistaCatalog catalog, VistaRoutes routes, PlayerProgress progress, Func<bool> moving)
{
    private static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(1);

    private readonly Dictionary<string, Vista> _byRoute = [];
    private IReadOnlyList<PuzzleEntry>? _entries;
    private DateTime _readAt;

    public IReadOnlyList<PuzzleEntry> Entries
    {
        get
        {
            if (_entries is null || (DateTime.UtcNow - _readAt > ReadEvery && !moving()))
            {
                _entries = Read();
                _readAt = DateTime.UtcNow;
            }

            return _entries;
        }
    }

    public bool IsPuzzle(Vista vista) => Entries.Count > 0 && _byRoute.ContainsKey(VistaRoutes.NameOf(vista));

    public Vista? VistaOf(PuzzleEntry entry) => _byRoute.GetValueOrDefault(entry.RouteName);

    private List<PuzzleEntry> Read()
    {
        var local = routes.Store.LocalNames().ToHashSet();
        _byRoute.Clear();
        var entries = new List<PuzzleEntry>();
        foreach (var vista in catalog.Vistas)
        {
            var name = VistaRoutes.NameOf(vista);
            if (vista.JumpPuzzle is null && !local.Contains(name))
            {
                continue;
            }

            // Not VistaRoutes.Resolve: it reports a bad file in chat each time.
            var found = routes.Store.Get(name, vista.TerritoryId);
            if (!RouteNaming.IsJumpPuzzle(found.Route?.Points, vista.JumpPuzzle?.After is not null))
            {
                continue;
            }

            _byRoute[name] = vista;
            entries.Add(new PuzzleEntry(PuzzleFamily.Vistas, name, vista.TerritoryId, vista.Number, vista.Name, vista.ZoneName,
                PuzzleEnding.Emote, !progress.IsUnlocked(vista))
            {
                Points = found.Route?.Points,
                Fingerprint = found.Route is { } tried ? RouteFile.Fingerprint(tried.Points) : null,
                Credit = found.Route is { } route ? RouteCredit.Line(route) : null,
                After = vista.JumpPuzzle?.After is { } before ? VistaRouteName.Of(before) : null,
                Guide = vista.JumpPuzzle?.Guide,
                Problem = found.Error,
            });
        }

        return entries;
    }
}
