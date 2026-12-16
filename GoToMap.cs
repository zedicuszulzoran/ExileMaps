using RectangleF = ExileCore2.Shared.RectangleF;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;
using System.Windows.Forms;
using ExileCore2;
using ExileMaps.Classes;

namespace ExileMaps;

/// <summary>Works out each drag. No game access, so it can be tested on its own.</summary>
public static class DragPlanner
{
    private const float MaxShareX = 0.4f, MaxShareY = 0.35f; // of the screen, per drag

    /// <summary>How far to drag so the target moves towards the middle of the screen.</summary>
    public static Vector2 Drag(Vector2 target, Vector2 screen)
    {
        var wanted = screen / 2f - target;
        float scale = MathF.Max(MathF.Abs(wanted.X) / (screen.X * MaxShareX), MathF.Abs(wanted.Y) / (screen.Y * MaxShareY));
        return scale > 1f ? wanted / scale : wanted;
    }

    /// <summary>A place to press where both ends of the drag stay clear of the edges and nothing is in the way.</summary>
    public static Vector2? Grab(Vector2 drag, Vector2 screen, Func<Vector2, bool> isFree)
    {
        var middle = screen / 2f - drag / 2f;
        foreach (float dy in new[] { 0f, 0.06f, -0.06f, 0.12f, -0.12f })
            foreach (float dx in new[] { 0f, 0.05f, -0.05f, 0.1f, -0.1f, 0.15f, -0.15f })
            {
                var start = middle + new Vector2(dx * screen.X, dy * screen.Y);
                if (Inside(start, screen) && Inside(start + drag, screen) && isFree(start)) return start;
            }
        return null;
    }

    private static bool Inside(Vector2 p, Vector2 screen) =>
        p.X > screen.X * 0.1f && p.X < screen.X * 0.9f && p.Y > screen.Y * 0.15f && p.Y < screen.Y * 0.85f;
}

/// <summary>The "go to next map" bar beside the Atlas search box. It moves the Atlas by dragging it with the mouse, the same way you would.</summary>
public partial class ExileMapsCore
{
    private const int MaxListed = 8, HighlightMs = 10_000;
    private const int MaxDrags = 60, MaxStuckDrags = 4, DragSteps = 8;
    private const int SettleBeforePressMs = 50, StepMs = 16, HoldMs = 70, AfterReleaseMs = 160;
    private const int FocusMs = 250;
    private const float ArrivedPx = 110f, NodeClearance = 1.2f;

    private enum DragStage { Focus, Aim, Press, Move, Release }

    private string goText = "";
    private (string, int, int) goListKey;
    private List<Node> goList = [];

    private Node goTarget, goHighlight;
    private long goHighlightUntil, dragNextAt;
    private DragStage dragStage;
    private Vector2 dragStart, dragBy, dragCursorBefore;
    private int dragStep, dragCount, dragStuck;
    private float dragBest;
    private bool dragHeld;

    private bool Going => goTarget != null;

    private void GoTo(Node node)
    {
        if (node == null) return;
        goHighlight = node;
        goHighlightUntil = Environment.TickCount64 + HighlightMs;
        if (HacksCameraPanReady) { GotoNode(node); return; }
        goTarget = node;
        dragStage = DragStage.Focus;
        dragCount = dragStuck = 0;
        dragBest = float.MaxValue;
        dragNextAt = 0;
        dragCursorBefore = Input.ForceMousePosition;
    }

    private void StopGoing(string problem = null)
    {
        if (dragHeld) { Input.LeftUp(); dragHeld = false; }
        if (goTarget == null) return;
        if (problem != null) LogMessage($"ExileMaps: stopped moving to {goTarget.Name}: {problem}");
        goTarget = null;
        Input.SetCursorPos(dragCursorBefore);
    }

    private bool TryMapPosition(Node node, out Vector2 position)
    {
        position = default;
        var project = frameWorldToScreen;
        if (project != null && node.HasWorldPos) position = project(node.WorldPos);
        else
        {
            var rect = GetNodeRect(node);
            if (rect.Width <= 0) return false;
            position = rect.Center;
        }
        return float.IsFinite(position.X) && float.IsFinite(position.Y);
    }

    // One small step per frame, so the game and the overlay never wait for it
    private void TickGoing()
    {
        if (goTarget == null) return;
        long now = Environment.TickCount64;
        if (now < dragNextAt) return;
        var game = GameController.Window.Process.MainWindowHandle;
        if (!GameController.Window.IsForeground() && !GameFocus.IsHere(game)) { StopGoing("another program is in front"); return; }
        if (Input.IsKeyDown(Keys.Escape) || Input.IsKeyDown(Keys.RButton)) { StopGoing("you cancelled it"); return; }

        var window = GameController.Window.GetWindowRectangleTimeCache;
        var screen = new Vector2(window.Width, window.Height);
        var corner = new Vector2(window.X, window.Y);
        switch (dragStage)
        {
            case DragStage.Focus: // the click on GO left the overlay in front, and the game ignores drags until it's back
                GameFocus.Give(game);
                Wait(DragStage.Aim, FocusMs);
                break;
            case DragStage.Aim:
                if (!TryMapPosition(goTarget, out var target)) { StopGoing("the game hasn't loaded that map"); return; }
                float left = Vector2.Distance(target, screen / 2f);
                if (left < ArrivedPx) { goHighlightUntil = now + HighlightMs; StopGoing(); return; }
                dragStuck = left < dragBest - 10f ? 0 : dragStuck + 1;
                dragBest = MathF.Min(dragBest, left);
                if (dragStuck > MaxStuckDrags) { StopGoing("the Atlas won't move any closer"); return; }
                if (++dragCount > MaxDrags) { StopGoing("it's too far away"); return; }
                dragBy = DragPlanner.Drag(target, screen);
                if (DragPlanner.Grab(dragBy, screen, IsFreeOfMaps) is not { } start) { StopGoing("no empty spot to drag from"); return; }
                dragStart = start;
                Input.SetCursorPos(corner + dragStart);
                Wait(DragStage.Press, SettleBeforePressMs);
                break;
            case DragStage.Press:
                if (ImGui.GetIO().WantCaptureMouse) { StopGoing("a plugin window is in the way"); return; }
                Input.LeftDown();
                dragHeld = true;
                dragStep = 0;
                Wait(DragStage.Move, StepMs);
                break;
            case DragStage.Move:
                dragStep++;
                Input.SetCursorPos(corner + dragStart + dragBy * dragStep / DragSteps);
                if (dragStep < DragSteps) Wait(DragStage.Move, StepMs); else Wait(DragStage.Release, HoldMs); // pausing first stops it sliding on
                break;
            case DragStage.Release:
                Input.LeftUp();
                dragHeld = false;
                Wait(DragStage.Aim, AfterReleaseMs);
                break;
        }

        void Wait(DragStage next, int ms) { dragStage = next; dragNextAt = now + ms; }
    }

    // Pressing on a map could open it, so drags only start on empty ground
    private bool IsFreeOfMaps(Vector2 spot) =>
        nodePositions.All(x => Vector2.Distance(x.Item2.Center, spot) > MathF.Max(x.Item2.Width, x.Item2.Height) * NodeClearance);

    private List<Node> GoMatches()
    {
        var key = (goText.Trim(), mapCacheVersion, weightsRecalcVersion);
        if (key == goListKey) return goList;
        goListKey = key;
        var steps = ComputeStepCounts();
        List<Node> nodes;
        lock (mapCacheLock) nodes = mapCache.Values.Where(n => !n.IsDone).ToList();
        return goList = nodes
            .Where(n => MapSearchText(n).Contains(key.Item1, StringComparison.OrdinalIgnoreCase) || RouteReason(n)?.Contains(key.Item1, StringComparison.OrdinalIgnoreCase) == true)
            .OrderBy(n => steps.TryGetValue(n.Coordinates, out int s) ? s : int.MaxValue).ThenBy(n => n.Name).Take(MaxListed).ToList();
    }

    // Where the search box sits on a 16:9 screen, for when the game's own one can't be found
    private const float SearchLeft = 0.302f, SearchTop = 0.012f, SearchWidth = 0.083f, SearchHeight = 0.034f;
    private bool searchBoxLogged;

    private RectangleF SearchBoxRect()
    {
        if (AtlasSearchBox() is { IsVisible: true } box && box.GetClientRect() is { Width: > 0 } found) return found;
        if (!searchBoxLogged)
        {
            searchBoxLogged = true;
            LogMessage("ExileMaps: search box not found, using its usual place. Seen: " + string.Join(", ", (UI.WorldMap?.Children ?? []).Where(c => !string.IsNullOrEmpty(c.TextureNameRaw)).Select(c => c.TextureNameRaw).Distinct().Take(20)));
        }
        var screen = GameController.Window.GetWindowRectangleTimeCache;
        return new RectangleF(screen.Width * SearchLeft, screen.Height * SearchTop, screen.Width * SearchWidth, screen.Height * SearchHeight);
    }

    private void DrawGoBar()
    {
        if (!Settings.NextMaps.ShowGoBar) return;
        using var _ = TextSizing.TextSize.Window(Settings.Graphics.TextSizes.GoBar);

        // Left of the search box, and left of the ExileMaps button when that sits on the same row
        var search = SearchBoxRect();
        float right = search.Left;
        var button = Settings.Features.AtlasButtonPos;
        if (Settings.Features.ShowAtlasButton && button != Vector2.Zero && button.X < right && MathF.Abs(button.Y - search.Top) < search.Height * 1.5f) right = button.X;

        ImGui.SetNextWindowPos(new Vector2(MathF.Max(right - 8f, 0f), search.Top), ImGuiCond.Always, new Vector2(1f, 0f));
        ImGui.SetNextWindowBgAlpha(0.9f);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollbar
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.AlwaysAutoResize;
        if (ImGui.Begin("##exilemaps_go", flags))
        {
            var next = nextMaps.Count > 0 ? nextMaps[0].Node : null;
            if (Going) { if (ImGui.Button("STOP")) StopGoing("you cancelled it"); }
            else if (next == null) ImGui.TextDisabled("Planning route...");
            else
            {
                if (ImGui.Button($"GO TO NEXT ({Settings.Keybinds.JumpToNextMapHotkey.Value.Key}): {next.Name}")) GoTo(next);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip((WhyNext(next) ?? "Best map to run next") + ". Moves the Atlas there.");
            }
            ImGui.SameLine();
            DrawRichButton();
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 13f);
            bool enter = ImGui.InputTextWithHint("##go", "Type a map or mechanic", ref goText, 64, ImGuiInputTextFlags.EnterReturnsTrue);
            if (!string.IsNullOrWhiteSpace(goText)) DrawGoMatches(enter);
        }
        ImGui.End();
    }

    private void DrawGoMatches(bool enter)
    {
        var matches = GoMatches();
        if (matches.Count == 0) { ImGui.TextDisabled("Nothing found on the loaded Atlas"); return; }
        var steps = ComputeStepCounts();
        Node chosen = enter ? matches[0] : null;
        for (int i = 0; i < matches.Count; i++)
        {
            var n = matches[i];
            string away = steps.TryGetValue(n.Coordinates, out int s) ? $"{s} map{(s == 1 ? "" : "s")} away" : "no path yet";
            if (ImGui.Selectable($"{n.Name}  -  {away}{(RouteReason(n) is { } why ? $"  -  {why}" : "")}##go{i}")) chosen = n;
        }
        if (chosen == null) return;
        goText = "";
        GoTo(chosen);
    }

    // Filled while drawing, best first, for maps that are off the screen
    private readonly List<(string Text, Color Color, Node Node)> offScreen = [];

    /// <summary>Labels with a GO button for maps off the screen, all in one place above the army panel. Their arrows show the direction.</summary>
    private void DrawOffScreenBar()
    {
        var s = Settings.NextMaps;
        if (!s.ShowOffScreenBar || offScreen.Count == 0) return;
        using var _ = TextSizing.TextSize.Window(Settings.Graphics.TextSizes.NextMapsRoute);
        var screen = GameController.Window.GetWindowRectangleTimeCache;
        ImGui.SetNextWindowPos(new Vector2(screen.Width * s.OffScreenBarX, screen.Height * s.OffScreenBarY), ImGuiCond.Always, new Vector2(0.5f, 1f));
        ImGui.SetNextWindowBgAlpha(0.85f);
        if (ImGui.Begin("##exilemaps_offscreen", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.AlwaysAutoResize))
            for (int i = 0; i < offScreen.Count; i++)
            {
                var (text, color, node) = offScreen[i];
                if (!Going) { if (ImGui.Button($"GO##off{i}")) GoTo(node); ImGui.SameLine(); }
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, 1f), text);
            }
        ImGui.End();
    }

    private void HighlightGoTarget()
    {
        if (goHighlight != null && Environment.TickCount64 < goHighlightUntil) searchHighlight.Add(goHighlight.Coordinates);
    }
}
