using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;

namespace TouristAuto.Routes;

/// <summary>
/// Draws a route over the game: lines between its points (green walking, yellow jumping), a dot per point coloured by
/// its kind (see <see cref="PointKind"/>) with its number, a blinking ring on the point selected in the editor and a
/// ring on the next point of a replay. Only in the route's zone, only the points within <see cref="Range"/> of the
/// player. The place the route must reach is marked at any distance, on the screen's edge when out of view. Drawn behind the game's own windows, not hidden by walls.
/// </summary>
public sealed class RouteOverlay(IGameGui gameGui, IClientState clientState, IObjectTable objects,
    Func<string, RouteGoal?> goalOf)
{
    /// <summary>Points farther than this from the player are not drawn (yalms).</summary>
    public const float Range = 50f;

    private static readonly uint WalkLine = Color(0.20f, 0.90f, 0.30f, 0.90f);
    private static readonly uint JumpLine = Color(1.00f, 0.90f, 0.10f, 0.95f);
    private static readonly uint WalkDot = Color(0.70f, 0.70f, 0.70f, 0.90f);
    private static readonly uint TakeoffDot = Color(0.95f, 0.15f, 0.15f, 1.00f);
    private static readonly uint StandingDot = Color(1.00f, 0.55f, 0.05f, 1.00f);
    private static readonly uint SprintDot = Color(0.20f, 0.50f, 1.00f, 1.00f);
    private static readonly uint RunUpDot = Color(0.75f, 0.30f, 1.00f, 1.00f);
    private static readonly uint LandingDot = Color(0.20f, 0.90f, 0.30f, 1.00f);
    private static readonly uint GoalMark = Color(1.00f, 0.80f, 0.20f, 1.00f);
    private static readonly uint Ring = Color(1f, 1f, 1f, 1f);
    private static readonly uint Number = Color(1f, 1f, 1f, 0.95f);
    private static readonly uint Shadow = Color(0f, 0f, 0f, 0.8f);

    private Func<IReadOnlyList<RoutePoint>>? _points;
    private uint _territory;
    private RouteGoal? _goal;

    public bool Visible => _points is not null;

    /// <summary>Name of the route shown, or null.</summary>
    public string? Name { get; private set; }

    /// <summary>Index of the point selected in the editor (blinking ring), or null.</summary>
    public int? Selected { get; set; }

    /// <summary>Index of the next point of a replay (ring), or null.</summary>
    public int? Next { get; set; }

    /// <param name="points">Read at each frame: a route being recorded or edited shows as it changes.</param>
    public void Show(string name, uint territory, Func<IReadOnlyList<RoutePoint>> points)
    {
        Name = name;
        _territory = territory;
        _points = points;
        _goal = goalOf(name);
        Selected = null;
        Next = null;
    }

    public void Hide()
    {
        Name = null;
        _points = null;
        _goal = null;
        Selected = null;
        Next = null;
    }

    public void Draw()
    {
        if (_points is null || clientState.TerritoryType != _territory || objects.LocalPlayer is not { } player)
        {
            return;
        }

        if (_goal is { } goal)
        {
            DrawGoal(goal, player.Position);
        }

        var route = _points();
        if (route.Count == 0)
        {
            return;
        }

        var near = new bool[route.Count];
        var screen = new Vector2?[route.Count];
        for (var i = 0; i < route.Count; i++)
        {
            near[i] = Vector3.Distance(route[i].At, player.Position) <= Range;
            if (near[i] && gameGui.WorldToScreen(route[i].At, out var at, out _))
            {
                screen[i] = at;
            }
        }

        var draw = ImGui.GetBackgroundDrawList();
        for (var i = 0; i + 1 < route.Count; i++)
        {
            if (screen[i] is { } from && screen[i + 1] is { } to)
            {
                draw.AddLine(from, to, PointStyle.IsJumpSegment(route, i) ? JumpLine : WalkLine, 2.5f);
            }
        }

        var blinkOn = Environment.TickCount64 / 400 % 2 == 0;
        for (var i = 0; i < route.Count; i++)
        {
            if (screen[i] is not { } at)
            {
                continue;
            }

            var kind = PointStyle.Of(route, i);
            var (colour, radius) = kind switch
            {
                PointKind.Takeoff => (TakeoffDot, 6f),
                PointKind.StandingTakeoff => (StandingDot, 6f),
                PointKind.SprintTakeoff => (SprintDot, 6f),
                PointKind.RunUpTakeoff => (RunUpDot, 6f),
                PointKind.Landing => (LandingDot, 5f),
                _ => (WalkDot, 3f),
            };
            draw.AddCircleFilled(at, radius, colour);
            if (i == Next)
            {
                draw.AddCircle(at, radius + 5f, Ring, 2f);
            }

            if (i == Selected && blinkOn)
            {
                draw.AddCircle(at, radius + 9f, Ring, 3f);
            }

            var label = (i + 1).ToString(CultureInfo.InvariantCulture);
            var textAt = at + new Vector2(radius + 3f, -8f);
            draw.AddText(textAt + Vector2.One, Shadow, label);
            draw.AddText(textAt, Number, label);
        }
    }

    /// <summary>The goal, with its distance and height from the player. Walls do not hide it.</summary>
    private void DrawGoal(RouteGoal goal, Vector3 from)
    {
        var viewport = ImGui.GetMainViewport();
        var inFront = gameGui.WorldToScreen(goal.At, out var at, out var inView);
        if (!inFront || !inView)
        {
            at = ScreenEdge.Towards(at, viewport.Pos, viewport.Size, 60f);
        }

        var flat = new Vector2(goal.At.X - from.X, goal.At.Z - from.Z).Length();
        var up = goal.At.Y - from.Y;
        var label = string.Create(CultureInfo.InvariantCulture,
            $"{goal.Label}: {flat:0}y away, {MathF.Abs(up):0}y {(up >= 0f ? "up" : "down")}");

        var draw = ImGui.GetBackgroundDrawList();
        draw.AddCircleFilled(at, 7f, GoalMark);
        draw.AddCircle(at, 13f, GoalMark, 3f);
        // Centred under the mark: stays on screen on the left and right edges.
        var textSize = ImGui.CalcTextSize(label);
        var textX = Math.Clamp(at.X - textSize.X / 2f, viewport.Pos.X + 5f,
            Math.Max(viewport.Pos.X + 5f, viewport.Pos.X + viewport.Size.X - textSize.X - 5f));
        var textAt = new Vector2(textX, at.Y + 17f);
        draw.AddText(textAt + Vector2.One, Shadow, label);
        draw.AddText(textAt, GoalMark, label);
    }

    /// <summary>ImGui's packed colour (ABGR), computed without ImGui so that it does not depend on the style's alpha.</summary>
    private static uint Color(float r, float g, float b, float a) =>
        (uint)(a * 255f + 0.5f) << 24 | (uint)(b * 255f + 0.5f) << 16 | (uint)(g * 255f + 0.5f) << 8 | (uint)(r * 255f + 0.5f);
}

/// <summary>The place a route must reach, drawn as a guide while recording and editing.</summary>
public readonly record struct RouteGoal(Vector3 At, string Label);
