using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;
using ExileMaps.Classes;
using GameOffsets2.Native;
using RectangleF = ExileCore2.Shared.RectangleF;

namespace ExileMaps;

/// <summary>Options for the numbered "next maps" route and the blue reachable maps. Saved per profile.</summary>
public class NextMapsSettings
{
    public bool ShowRoute { get; set; } = true;
    public int Steps { get; set; } = 10;
    public float LineWidth { get; set; } = 8f;
    public float CircleSize { get; set; } = 1f;
    public Color NextColor { get; set; } = Color.FromArgb(255, 255, 230, 40);
    public Color RouteColor { get; set; } = Color.FromArgb(255, 255, 60, 220);

    public bool BlueReachable { get; set; } = true;
    public Color ReachableColor { get; set; } = Color.FromArgb(210, 60, 150, 255);

    // Head straight for the next quest stop by the fewest maps, before anything else
    public bool QuestFirst { get; set; } = true;
    public bool FollowQuestLog { get; set; } = true;
    // While there are quest stops left, the route shows only them and the maps on the way
    public bool OnlyQuestWhileQuesting { get; set; } = true;
    // Maps with a mechanic you ticked in EndgameHelper's Mechanics tab
    public float MechanicValue { get; set; } = 2f;

    // What a map is worth to the route. The plan takes whatever gives the most per map run.
    public float RichAreaValue { get; set; } = 2f;
    public float ObjectiveValue { get; set; } = 10f;
    public float AtlasPointValue { get; set; } = 3f;
    public float TowerValue { get; set; } = 1.5f;
    public float NormalMapValue { get; set; } = 0.25f;
    // 0 ignores how long maps take. 1 plans by value per minute. Higher avoids slow maps even more.
    public float SpeedImportance { get; set; } = 1f;

    // Fortress stops in order. ";" separates stages, "," separates stops that can be done in any order.
    public string Objectives { get; set; } =
        "Ancient Gateway; Western Gateway, Eastern Gateway, Western Enigma Chamber, Eastern Enigma Chamber; " +
        "The Burning Monolith; The Matriarch Halls, The Patriarch Halls; The Origin Tower";

    // Fortress stops already finished, by league. The Atlas loads in pieces, so a finished stop isn't always there to see.
    public Dictionary<string, HashSet<string>> ObjectivesDone { get; set; } = new();

    // The bar beside the Atlas search box
    public bool ShowGoBar { get; set; } = true;

    // Where the labels for maps off the screen sit: the bottom middle of them, as a part of the screen. Just above the army panel.
    public bool ShowOffScreenBar { get; set; } = true;
    public float OffScreenBarX { get; set; } = 0.505f;
    public float OffScreenBarY { get; set; } = 0.83f;
}

/// <summary>Plans the order to run maps in. No game access, so it can be tested on its own.</summary>
public static class RoutePlanner
{
    private const float Tiny = 0.0001f, MinCost = 0.05f;

    public readonly record struct Step<T>(T Node, T From, bool IsGoal);

    /// <summary>The way to the nearest goal through the fewest maps. Equal lengths take the quicker maps. Empty when there's no way yet.</summary>
    public static List<Step<T>> Shortest<T>(IReadOnlyCollection<T> starts, Func<T, IEnumerable<T>> neighbours, Func<T, bool> canRun,
        Func<T, bool> isGoal, Func<T, float> cost, Func<T, bool> isFree = null) where T : class
    {
        var best = new Dictionary<T, (int Length, float Cost, T From)>();
        var done = new HashSet<T>();
        var queue = new PriorityQueue<T, (int Length, float Cost)>();
        void Reach(T node, T from, int length, float time)
        {
            if (node == null || done.Contains(node) || !canRun(node)) return;
            if (isFree?.Invoke(node) != true) { time += MathF.Max(cost(node), MinCost); length++; }
            if (best.TryGetValue(node, out var old) && (old.Length < length || (old.Length == length && old.Cost <= time))) return;
            best[node] = (length, time, from);
            queue.Enqueue(node, (length, time));
        }
        foreach (var s in starts) Reach(s, null, 0, 0f);
        while (queue.TryDequeue(out var node, out _))
        {
            if (!done.Add(node)) continue;
            if (isGoal(node))
            {
                var path = new List<Step<T>>();
                for (var n = node; n != null; n = best[n].From) path.Add(new Step<T>(n, best[n].From, ReferenceEquals(n, node)));
                path.Reverse();
                return path;
            }
            foreach (var n in neighbours(node)) Reach(n, node, best[node].Length, best[node].Cost);
        }
        return [];
    }

    /// <summary>The shortest way through every stage in order. Inside a stage, the nearest stop comes first. Maps already on the way are free to pass through again.</summary>
    public static List<Step<T>> Tour<T>(IReadOnlyCollection<T> starts, Func<T, IEnumerable<T>> neighbours, int stages, Func<T, int, bool> canRun,
        Func<T, int, bool> isGoal, Func<T, float> cost) where T : class
    {
        var route = new List<Step<T>>();
        var used = new HashSet<T>();
        for (int i = 0; i < stages; i++)
        {
            int stage = i;
            while (true)
            {
                var leg = Shortest([.. starts, .. route.Select(s => s.Node)], neighbours, n => used.Contains(n) || canRun(n, stage),
                    n => isGoal(n, stage) && !used.Contains(n), cost, used.Contains);
                if (leg.Count == 0) break;
                foreach (var step in leg.Where(s => used.Add(s.Node))) route.Add(step);
            }
        }
        return route;
    }

    /// <summary>Stops not done yet, stage by stage, with the ones the quest log names first.</summary>
    public static List<HashSet<string>> StagesLeft(string objectives, ISet<string> completed, ISet<string> first)
    {
        var all = (objectives ?? "").Split(';').Select(x => x.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).ToList();
        int reached = Math.Max(all.FindLastIndex(x => x.Any(completed.Contains)), 0);
        var left = all.Skip(reached).Select(x => x.Where(n => !completed.Contains(n) && !first.Contains(n)).ToHashSet(StringComparer.OrdinalIgnoreCase));
        return left.Prepend(first.ToHashSet(StringComparer.OrdinalIgnoreCase)).Where(x => x.Count > 0).ToList();
    }

    /// <summary>
    /// Repeatedly heads for the target with the best value for the time it takes, counting what is picked up on the way.
    /// <c>cost</c> is how long a map takes, where 1 is an average map.
    /// <c>starts</c> are maps you can run right now. Each step is a start, or is next to an earlier step.
    /// </summary>
    public static List<Step<T>> Plan<T>(IReadOnlyCollection<T> starts, Func<T, IEnumerable<T>> neighbours,
        Func<T, bool> canRun, Func<T, float> value, Func<T, float> cost, int steps, int maxDistance = 30, IReadOnlyList<Step<T>> first = null) where T : class
    {
        var route = new List<Step<T>>(first ?? []);
        var picked = route.Select(s => s.Node).ToHashSet();
        while (route.Count < steps)
        {
            // Quickest first, so every map is reached in the least time. Equal times keep the more valuable way there.
            var seen = new Dictionary<T, (int Length, float Cost, float Sum, T From)>();
            var done = new HashSet<T>();
            var queue = new PriorityQueue<T, (float Cost, float Loss)>();
            void Reach(T node, T from, int length, float costSoFar, float sum)
            {
                if (node == null || length > maxDistance || picked.Contains(node) || done.Contains(node) || !canRun(node)) return;
                float total = sum + value(node), time = costSoFar + MathF.Max(cost(node), MinCost);
                if (seen.TryGetValue(node, out var old) && (old.Cost < time - Tiny || (old.Cost <= time + Tiny && old.Sum >= total))) return;
                seen[node] = (length, time, total, from);
                queue.Enqueue(node, (time, -total));
            }
            foreach (var s in starts) Reach(s, null, 1, 0f, 0f);
            foreach (var p in route) foreach (var n in neighbours(p.Node)) Reach(n, p.Node, 1, 0f, 0f);

            T best = null;
            float bestScore = 0f;
            while (queue.TryDequeue(out var node, out _))
            {
                if (!done.Add(node)) continue; // an older, slower way here
                var info = seen[node];
                float score = info.Sum / info.Cost;
                if (best == null || score > bestScore + Tiny) { best = node; bestScore = score; }
                foreach (var n in neighbours(node)) Reach(n, node, info.Length + 1, info.Cost, info.Sum);
            }
            if (best == null) break;

            var path = new List<T>();
            for (var node = best; node != null && !picked.Contains(node); node = seen[node].From) path.Add(node);
            path.Reverse();
            foreach (var node in path.Take(steps - route.Count))
            {
                route.Add(new Step<T>(node, seen[node].From, ReferenceEquals(node, best)));
                picked.Add(node);
            }
        }
        return route;
    }

    /// <summary>
    /// The unfinished stops of the first stage that isn't complete, and the stops of all later stages.
    /// A stop that isn't on the loaded Atlas yet still holds its stage open, so later stages never come up early.
    /// </summary>
    /// Finishing a stop proves every earlier stage is finished too.
    public static (HashSet<string> Now, HashSet<string> Later) Stage(string objectives, ISet<string> completed)
    {
        var now = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var later = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stages = (objectives ?? "").Split(';').Select(x => x.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).ToList();
        int reached = stages.FindLastIndex(x => x.Any(completed.Contains));
        foreach (var stage in stages.Skip(Math.Max(reached, 0)))
        {
            var left = stage.Where(x => !completed.Contains(x)).ToList();
            (now.Count == 0 ? now : later).UnionWith(left);
        }
        return (now, later);
    }
}

public partial class ExileMapsCore
{
    private const int RouteRefreshMs = 1000;
    private const int SettleMs = 3000;
    private int lastMapCount = -1;
    private long mapCountAt;
    private List<RoutePlanner.Step<Node>> nextMaps = [];
    private (int map, int weights, int settings) nextMapsKey = (-1, -1, 0);
    private long nextMapsAt;
    private string nextMapsLogged;
    private HashSet<string> objectivesNow = [];
    private HashSet<Node> questPath = [], routeNodes = [];
    private string[] wantedMechanics = [];

    private bool ShowBlueReachable(Node node) => Settings.NextMaps.BlueReachable && node.IsUnlocked && !node.IsDone;

    private void RefreshNextMaps()
    {
        var s = Settings.NextMaps;
        var key = (mapCacheVersion, weightsRecalcVersion, HashCode.Combine(s.Steps, s.ObjectiveValue, s.AtlasPointValue, s.TowerValue, s.NormalMapValue, s.Objectives, HashCode.Combine(s.SpeedImportance, RefreshMapSpeeds(), s.QuestFirst, s.OnlyQuestWhileQuesting, s.MechanicValue, string.Join(",", RefreshMechanics()), string.Join(",", s.FollowQuestLog ? ReadQuestTargets(StopNames(s.Objectives)) : []))));
        long now = Environment.TickCount64;
        if (key == nextMapsKey || refreshingCache || now - nextMapsAt < RouteRefreshMs) return;
        nextMapsAt = now;

        List<Node> nodes;
        lock (mapCacheLock) nodes = mapCache.Values.ToList();
        // The Atlas loads in pieces. Wait until the number of maps holds still, so the route doesn't jump around.
        if (nodes.Count != lastMapCount) { lastMapCount = nodes.Count; mapCountAt = now; return; }
        if (now - mapCountAt < SettleMs) return;
        nextMapsKey = key;
        // Visited isn't enough here: the Burning Monolith is visited long before its boss can be fought
        // Only quest copies count. Ordinary maps share these names.
        var completed = FinishedObjectives(nodes);
        var (wanted, later) = RoutePlanner.Stage(s.Objectives, completed);
        if (s.FollowQuestLog && questTargets.Where(x => !completed.Contains(x)).ToHashSet(StringComparer.OrdinalIgnoreCase) is { Count: > 0 } fromLog)
        {
            later.ExceptWith(fromLog);
            wanted = fromLog;
        }
        objectivesNow = wanted;
        // The quest log's stop first, then the rest of the Fortress in order
        var stages = RoutePlanner.StagesLeft(s.Objectives, completed, wanted);
        int StageOf(Node n) => n.IsQuestMap && n.Name != null ? stages.FindIndex(x => x.Contains(n.Name)) : -1;
        bool IsObjective(Node n) => StageOf(n) == 0;
        bool IsFinished(Node n) => StageOf(n) >= 0 ? n.IsCompleted : n.IsDone;
        float range = maxMapWeight - minMapWeight;

        float Value(Node n)
        {
            float normal = s.NormalMapValue * (range > 0.0001f ? 0.2f + 0.8f * Math.Clamp((n.Weight - minMapWeight) / range, 0f, 1f) : 1f);
            if (IsObjective(n)) return normal + s.ObjectiveValue;
            if (n.GivesAtlasPoint || n.HasAtlasQuest) return normal + s.AtlasPointValue;
            if (MechanicOn(n) != null) normal += s.MechanicValue;
            if (Settings.Riches.Show && richNames.ContainsKey(n)) normal += s.RichAreaValue;
            return IsTower(n) ? normal + s.TowerValue : normal;
        }

        var starts = nodes.Where(n => !IsFinished(n) && (n.IsUnlocked || n.IsVisited)).ToList();
        bool CanRunIn(Node n, int stage) => !IsFinished(n) && n.IsNavigable && StageOf(n) <= stage;
        bool CanRun(Node n) => CanRunIn(n, 0);
        float Cost(Node n) => SpeedCost(n, s.SpeedImportance);
        var quest = s.QuestFirst ? RoutePlanner.Tour(starts, n => n.Neighbors.Values, stages.Count, CanRunIn, (n, stage) => StageOf(n) == stage, Cost) : [];
        questPath = quest.Select(x => x.Node).ToHashSet();
        nextMaps = quest.Count > 0 && s.OnlyQuestWhileQuesting ? quest : RoutePlanner.Plan(starts, n => n.Neighbors.Values, CanRun, Value, Cost, s.Steps, first: quest);
        routeNodes = nextMaps.Select(x => x.Node).ToHashSet();
        LogNextMaps(nodes);
        SaveAtlasScan(nodes);
    }

    private static string[] StopNames(string objectives) => (objectives ?? "").Split([';', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>For EndgameHelper: the Fortress stops finished in this league.</summary>
    private string[] QuestStopsDone() => Settings.NextMaps.ObjectivesDone.TryGetValue(GameController.IngameState.ServerData?.League ?? "", out var done) ? [.. done] : [];

    // Ticked in EndgameHelper. Empty when that plugin is off.
    private string[] RefreshMechanics()
    {
        try { wantedMechanics = GameController.PluginBridge.GetMethod<Func<string[]>>("EndgameHelper.GetMechanics")?.Invoke() ?? []; }
        catch (Exception e) { DebugSwallow("Read mechanics", e); }
        return wantedMechanics;
    }

    private string MechanicOn(Node n) => wantedMechanics.Length == 0 ? null
        : wantedMechanics.FirstOrDefault(m => MapSearchText(n).Contains(m, StringComparison.OrdinalIgnoreCase));

    /// <summary>The reason shown on the route. Maps that are only on the way say where they lead.</summary>
    private string WhyNext(Node n)
    {
        if (!questPath.Contains(n)) return RouteReason(n);
        int here = nextMaps.FindIndex(x => ReferenceEquals(x.Node, n));
        int goal = here < 0 ? -1 : nextMaps.FindIndex(here, x => x.IsGoal);
        return goal < 0 ? null : goal == here ? "Quest" : $"on the way to {nextMaps[goal].Node.Name}, {goal - here} more";
    }

    private HashSet<string> FinishedObjectives(List<Node> nodes)
    {
        string league = GameController.IngameState.ServerData?.League ?? "";
        var saved = Settings.NextMaps.ObjectivesDone;
        if (!saved.TryGetValue(league, out var done)) saved[league] = done = [];
        done.UnionWith(nodes.Where(n => n.IsQuestMap && n.IsCompleted && n.Name != null).Select(n => n.Name));
        return done.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsTower(Node n) => string.Equals(n.Name, "Precursor Tower", StringComparison.OrdinalIgnoreCase);

    private string RouteReason(Node n) =>
        n.IsQuestMap && n.Name != null && objectivesNow.Contains(n.Name) ? "Quest"
        : n.GivesAtlasPoint || n.HasAtlasQuest ? "Atlas point, kill the boss"
        : IsTower(n) ? "Reveals maps" : MechanicOn(n);

    // One line in the log whenever the route changes, so it can be checked without a screenshot
    private void LogNextMaps(List<Node> nodes)
    {
        var text = string.Join(" > ", nextMaps.Select(x => x.Node.Name + ((questPath.Contains(x.Node) ? x.IsGoal ? "Quest" : null : RouteReason(x.Node)) is { } why ? $" ({why})" : "") + TimeText(x.Node)));
        if (text == nextMapsLogged) return;
        nextMapsLogged = text;
        LogMessage($"ExileMaps route, {nodes.Count} maps, {nodes.Count(n => n.IsUnlocked && !n.IsDone)} reachable, {nodes.Count(n => n.GivesAtlasPoint)} with Atlas points: {text}" + $" | Fortress stage: {StageStatus(nodes)}");
    }

    private string StageStatus(List<Node> nodes) => string.Join(", ", objectivesNow.Select(name =>
        nodes.Any(n => n.IsQuestMap && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase)) ? name : $"{name} (not on the loaded Atlas)"));

    private void DrawNextMaps()
    {
        var s = Settings.NextMaps;
        if (!s.ShowRoute) return;
        RefreshNextMaps();
        if (nextMaps.Count == 0) return;

        for (int i = nextMaps.Count - 1; i >= 0; i--)
        {
            var (node, from, _) = nextMaps[i];
            var start = from ?? node.Neighbors.Values.FirstOrDefault(n => n is { IsDone: true });
            if (start == null) continue;
            var color = i == 0 ? s.NextColor : s.RouteColor;
            DrawPath([start, node], Color.FromArgb(220, 0, 0, 0), s.LineWidth + 6f);
            DrawPath([start, node], color, s.LineWidth);
        }

        for (int i = nextMaps.Count - 1; i >= 0; i--) // the next map last, so it sits on top
            DrawNextMap(nextMaps[i].Node, i, s);
    }

    private void DrawNextMap(Node node, int index, NextMapsSettings s)
    {
        if (node?.MapNode?.Element == null) return;
        bool first = index == 0;
        var color = first ? s.NextColor : s.RouteColor;
        RectangleF rect = GetNodeRect(node);
        if (rect.Width <= 0 || !IsOnScreen(rect.Center))
        {
            if (!first) return;
            DrawWaypointArrow(new Waypoint { Name = node.Name, Color = color, PathFromStart = [node, node] }, node, arrowOnly: true);
            offScreen.Insert(0, ($"NEXT: {node.Name}{(WhyNext(node) is { } reason ? $" - {reason}" : "")}", color, node));
            return;
        }

        float radius = MathF.Max(rect.Width, rect.Height) * 0.6f * s.CircleSize;
        if (first) radius *= 1.1f + 0.1f * MathF.Sin(Environment.TickCount64 % 100000 / 250f);
        Graphics.DrawCircle(rect.Center, radius, Color.Black, first ? 9f : 7f, 40);
        Graphics.DrawCircle(rect.Center, radius, color, first ? 5f : 3.5f, 40);

        // Maps that are only on the way get just their number, so the labels don't cover each other
        bool passing = !first && questPath.Contains(node) && !nextMaps[index].IsGoal;
        var why = passing ? null : WhyNext(node);
        string label = passing ? $"{index + 1}" : (first ? $"NEXT: {node.Name}{(why == null ? "" : $" - {why}")}" : $"{index + 1}{(why == null ? "" : $"  {why}")}") + TimeText(node);
        using (TextSizing.TextSize.Use(Graphics, Settings.Graphics.TextSizes.NextMapsRoute))
            DrawCenteredTextWithBackground(label, rect.Center - new Vector2(0f, radius + 14f), Color.Black, color, true, 10, 4);
    }
}
