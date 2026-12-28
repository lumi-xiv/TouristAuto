using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using TouristAuto.Domain;

namespace TouristAuto.Game;

/// <summary>
/// Does a list of vistas once, one after the other with the <see cref="Navigator"/>, in the given order (the
/// tour that waits for the time and weather is <see cref="AutoTour"/>). Combat, duty, cutscene or the Stop button end the tour.
/// </summary>
public sealed class TourRunner : IDisposable
{
    private static readonly TimeSpan PauseBetweenVistas = TimeSpan.FromSeconds(3);

    private readonly IFramework _framework;
    private readonly Navigator _navigator;
    private readonly PlayerProgress _progress;
    private readonly SimulationSet _simulation;
    private readonly ReportLog _report;
    private readonly IChatGui _chat;

    private Dictionary<int, Vista> _vistas = [];
    private bool _waitingNavigator;

    /// <summary>The trip that starts now is the tour's own.</summary>
    private bool _starting;
    private DateTime _nextAt;
    private IReadOnlyList<TourResult> _lastResults = [];

    public TourRunner(IFramework framework, Navigator navigator, PlayerProgress progress, SimulationSet simulation, ReportLog report, IChatGui chat)
    {
        _framework = framework;
        _navigator = navigator;
        _progress = progress;
        _simulation = simulation;
        _report = report;
        _chat = chat;
        _navigator.Finished += OnFinished;
        _navigator.TripStarting += OnTripStarting;
        _framework.Update += OnUpdate;
    }

    /// <summary>A "Run all" of the jump puzzles ended, with its summary.</summary>
    public event Action<string>? PuzzleRunEnded;

    /// <summary>Raised when a tour starts.</summary>
    public event Action? Started;

    public bool IsRunning => Current is not null;

    /// <summary>The tour running is a "Run all" of the jump puzzles.</summary>
    public bool IsPuzzleRun { get; private set; }

    public TourQueue? Current { get; private set; }

    public IReadOnlyList<TourResult> LastResults => Current?.Results ?? _lastResults;

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        _navigator.Finished -= OnFinished;
        _navigator.TripStarting -= OnTripStarting;
    }

    /// <param name="puzzleRun">"Run all" of the jump puzzles: logged vistas are replayed, a puzzle that starts from one
    /// that failed is skipped, and the summary tells which ones failed.</param>
    public void Start(IReadOnlyList<Vista> vistas, string label, bool puzzleRun = false)
    {
        if (IsRunning)
        {
            Stop();
        }

        IsPuzzleRun = puzzleRun;
        _vistas = vistas.ToDictionary(v => v.Index);
        Current = new TourQueue(vistas.Select(v => v.Index).ToList(), label);
        _waitingNavigator = false;
        _nextAt = DateTime.UtcNow;
        _chat.Print($"Tour \"{label}\" started: {vistas.Count} vistas.", "TouristAuto");
        _report.Add(ReportLevel.Info, "Tour", $"\"{label}\" started: {vistas.Count} vistas", DateTimeOffset.Now);
        Started?.Invoke();
    }

    public void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        if (_waitingNavigator && _navigator.IsActive)
        {
            // The navigator reports the trip as Stopped, which ends the tour in OnFinished.
            _navigator.Stop();
        }

        // Whatever happened to the trip, the tour must end (never a tour stuck on screen).
        Finish("stopped by the player");
    }

    private void OnUpdate(IFramework framework)
    {
        if (Current is not { } queue)
        {
            return;
        }

        if (_waitingNavigator)
        {
            if (!_navigator.IsActive)
            {
                // The trip ended without reporting a result (should not happen): never wait forever.
                _waitingNavigator = false;
                Record(queue, queue.Current, TourOutcome.Failed, "the trip ended without a result");
                _nextAt = DateTime.UtcNow + PauseBetweenVistas;
            }

            return;
        }

        if (DateTime.UtcNow < _nextAt)
        {
            return;
        }

        if (queue.MoveNext() is not { } index)
        {
            Finish(null);
            return;
        }

        var vista = _vistas[index];
        var skip = TourPolicy.PreCheck(
            _progress.IsLoggedByGame(vista),
            _simulation.IsSimulated(vista.Index),
            _progress.IsUnlocked(vista),
            vista.Conditions.IsAvailableAt(DateTimeOffset.UtcNow),
            replayLogged: IsPuzzleRun);
        if (skip is null && IsPuzzleRun)
        {
            skip = PuzzleRun.SkipAfter(vista.JumpPuzzle?.After, queue.Results);
        }

        if (skip is not null)
        {
            Record(queue, index, TourOutcome.Skipped, skip);
            _nextAt = DateTime.UtcNow;
            return;
        }

        _waitingNavigator = true;
        _starting = true;
        try
        {
            _navigator.Go(vista);
        }
        catch (Exception e)
        {
            _waitingNavigator = false;
            _report.Add(ReportLevel.Error, "Tour", $"#{vista.Number:000}: exception when starting the trip: {e}", DateTimeOffset.Now);
            Record(queue, index, TourOutcome.Failed, $"could not start the trip ({e.Message})");
            _nextAt = DateTime.UtcNow + PauseBetweenVistas;
        }
        finally
        {
            _starting = false;
        }
    }

    /// <summary>The player starts a trip between two vistas of the tour: the tour ends, it must not replace that trip.
    /// During a trip of the tour, the navigator reports it as Stopped, which ends the tour in <see cref="OnFinished"/>.</summary>
    private void OnTripStarting()
    {
        if (IsRunning && !_starting && !_waitingNavigator)
        {
            Finish("another trip was started");
        }
    }

    private void Record(TourQueue queue, int? index, TourOutcome outcome, string reason)
    {
        var vista = index is { } i && _vistas.TryGetValue(i, out var v) ? v : null;
        var result = new TourResult(vista?.Number ?? 0, vista?.Name ?? "?", outcome, "start", TimeSpan.Zero, reason);
        queue.Record(result);
        _report.Add(outcome == TourOutcome.Skipped ? ReportLevel.Info : ReportLevel.Warning, "Tour", ReportFormatter.Line(result), DateTimeOffset.Now);
    }

    private void OnFinished(TourResult result)
    {
        if (!_waitingNavigator || Current is not { } queue)
        {
            return; // a trip the player started by hand
        }

        _waitingNavigator = false;
        queue.Record(result);
        if (!TourPolicy.ShouldContinue(result.Outcome))
        {
            Finish($"{result.Outcome.ToString().ToLowerInvariant()} at #{result.Number:000}");
            return;
        }

        _nextAt = DateTime.UtcNow + PauseBetweenVistas;
    }

    private void Finish(string? why)
    {
        if (Current is not { } queue)
        {
            return;
        }

        _lastResults = queue.Results.ToList();
        Current = null;
        _waitingNavigator = false;

        var puzzleRun = IsPuzzleRun;
        IsPuzzleRun = false;
        var summary = puzzleRun ? PuzzleRun.Summary(_lastResults, queue.Total) : ReportFormatter.Summary(_lastResults.ToList());
        var message = puzzleRun
            ? $"Jump puzzles: {summary}."
            : $"Tour \"{queue.Label}\" " + (why is null ? "finished" : $"ended ({why})") + $": {summary}.";
        _chat.Print(message + " Details in the report window.", "TouristAuto");
        _report.Add(why is null ? ReportLevel.Info : ReportLevel.Warning, "Tour", message, DateTimeOffset.Now);
        if (puzzleRun)
        {
            PuzzleRunEnded?.Invoke(summary);
        }
    }
}
