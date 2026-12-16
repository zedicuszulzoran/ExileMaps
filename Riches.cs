using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;
using ExileMaps.Classes;
using Hexa.NET.ImGui;
using RectangleF = ExileCore2.Shared.RectangleF;

namespace ExileMaps;

/// <summary>Something worth going to on the Atlas.</summary>
public class RichThing
{
    public string Name { get; set; } = "";
    /// <summary>Found when any of these, separated by commas, is in the map's name, content or Atlas modifiers. Spaces and capitals don't matter.</summary>
    public string Words { get; set; } = "";
    public float Worth { get; set; } = 1f;
}

/// <summary>Options for the gold "rich area" guide. Saved per profile.</summary>
public class RichesSettings
{
    public bool Show { get; set; } = true;
    public bool ShowPath { get; set; } = true;
    public bool ShowGoButton { get; set; } = true;
    public int Areas { get; set; } = 3;
    /// <summary>How many maps apart things can be and still count as one area.</summary>
    public int Reach { get; set; } = 3;
    /// <summary>Higher prefers areas close to you. 0 ignores the distance.</summary>
    public float PreferNear { get; set; } = 1f;
    /// <summary>Multiplies the mechanic ticked in EndgameHelper.</summary>
    public float ChosenMechanicBonus { get; set; } = 2f;
    public float CircleSize { get; set; } = 1.35f;
    public float LineWidth { get; set; } = 5f;
    public Color AreaColor { get; set; } = Color.FromArgb(255, 255, 190, 40);
    public List<RichThing> Things { get; set; } // null until first used, so removing one sticks

    /// <summary>My own ranking, not measured prices. Every number can be changed in the settings.</summary>
    public static List<RichThing> Defaults() =>
    [
        new() { Name = "Grand Expedition", Words = "MapExpeditionLeague", Worth = 10f },
        new() { Name = "Moment of Zen", Words = "Moment of Zen", Worth = 9f },
        new() { Name = "Ruins of Kingsmarch", Words = "Ruins of Kingsmarch", Worth = 8f },
        new() { Name = "Special map", Words = "Untainted Paradise, Castaway, The Silent Cave, The Fractured Lake, The Jade Isles, The Ezomyte Megaliths, Sealed Vault", Worth = 7f },
        new() { Name = "Lots of Strongboxes", Words = "Monstrous Treasure", Worth = 7f },
        new() { Name = "Unique Strongbox", Words = "Ancient Trove", Worth = 6f },
        new() { Name = "Boss drops a unique", Words = "Behemoth's Bounty", Worth = 6f },
        new() { Name = "More item rarity", Words = "Affluent Armies", Worth = 6f },
        new() { Name = "Essences", Words = "Essence Trove, Crystalised Twinning, Indomitable Essence", Worth = 5f },
        new() { Name = "Copied rare monsters", Words = "Battle Buddies, Chaotic Cacophony", Worth = 4f },
        new() { Name = "Headhunters", Words = "Headhunters", Worth = 4f },
        new() { Name = "Great Beast", Words = "Great Beast", Worth = 3f },
        new() { Name = "Conquerors castle", Words = "Maraketh Castle, Karui Castle, Ezomyte Castle", Worth = 3f },
        new() { Name = "Ritual", Words = "MapAtlasNodeHasRitual", Worth = 2f },
        new() { Name = "Breach", Words = "MapAtlasNodeHasBreach", Worth = 2f },
        new() { Name = "Temple", Words = "MapAtlasNodeHasIncursion", Worth = 1.5f },
        new() { Name = "Delirium", Words = "MapAtlasNodeHasDelirium", Worth = 1.5f },
        new() { Name = "War Supplies", Words = "War Supplies", Worth = 1.5f },
        new() { Name = "Powerful boss", Words = "Powerful Map Boss", Worth = 1.5f }
    ];
}

/// <summary>Finds the areas of the Atlas with the most in them. No game access, so it can be tested on its own.</summary>
public static class RichesFinder
{
    private const float Falloff = 0.8f, SetOff = 4f;

    /// <param name="Maps">The maps worth running, best first.</param>
    /// <param name="Entry">The one you get to first.</param>
    /// <param name="Away">Maps to run until you reach it, including it.</param>
    public record Area<T>(IReadOnlyList<T> Maps, T Entry, int Away, float Worth);

    /// <summary>
    /// Scores every worthwhile map by what's within reach of it, then divides by the time to get there. Takes the best, and looks again without its maps.
    /// <c>away</c> is null for maps with no way there yet.
    /// </summary>
    public static List<Area<T>> Find<T>(IReadOnlyCollection<T> maps, Func<T, IEnumerable<T>> neighbours, Func<T, float> worth, Func<T, int?> away,
        int areas, int reach, float preferNear) where T : class
    {
        var values = maps.Where(m => away(m) != null).Select(m => (Map: m, Worth: worth(m))).Where(x => x.Worth > 0f).ToDictionary(x => x.Map, x => x.Worth);
        var around = values.Keys.ToDictionary(m => m, m => Around(m, neighbours, reach).Where(x => values.ContainsKey(x.Map)).ToList());
        var found = new List<Area<T>>();
        while (found.Count < areas && values.Count > 0)
        {
            Area<T> best = null;
            float bestScore = 0f;
            foreach (var centre in values.Keys)
            {
                var near = around[centre].Where(x => values.ContainsKey(x.Map)).ToList();
                float total = near.Sum(x => values[x.Map] * MathF.Pow(Falloff, x.Distance));
                var entry = near.MinBy(x => away(x.Map)).Map;
                float score = total / MathF.Pow(away(entry).Value + SetOff, preferNear);
                if (best != null && score <= bestScore) continue;
                bestScore = score;
                best = new Area<T>(near.Select(x => x.Map).OrderByDescending(m => values[m]).ToList(), entry, away(entry).Value, total);
            }
            found.Add(best);
            foreach (var map in best.Maps) values.Remove(map);
        }
        return found;
    }

    private static List<(T Map, int Distance)> Around<T>(T centre, Func<T, IEnumerable<T>> neighbours, int reach) where T : class
    {
        var seen = new HashSet<T> { centre };
        var list = new List<(T, int)> { (centre, 0) };
        for (int i = 0; i < list.Count; i++)
        {
            var (map, distance) = list[i];
            if (distance == reach) continue;
            foreach (var next in neighbours(map))
                if (next != null && seen.Add(next)) list.Add((next, distance + 1));
        }
        return list;
    }

    public static string Plain(string text) => new((text ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}

public partial class ExileMapsCore
{
    private const int RichesRefreshMs = 2000, MostThingsNamed = 3;
    private List<RichesFinder.Area<Node>> riches = [];
    private Dictionary<Node, string> richNames = [];
    private List<string> richLabels = [];
    private List<Node> richPath = [];
    private (int map, int settings) richesKey = (-1, 0);
    private long richesAt;

    private List<RichThing> RichThings => Settings.Riches.Things ??= RichesSettings.Defaults();

    private void RefreshRiches()
    {
        var s = Settings.Riches;
        long now = Environment.TickCount64;
        if (refreshingCache || now - richesAt < RichesRefreshMs) return;
        richesAt = now;
        int settings = HashCode.Combine(s.Areas, s.Reach, s.PreferNear, s.ChosenMechanicBonus, string.Join(",", RefreshMechanics()),
            string.Join("|", RichThings.Select(t => $"{t.Name};{t.Words};{t.Worth}")));
        if ((mapCacheVersion, settings) == richesKey) return;
        richesKey = (mapCacheVersion, settings);

        List<Node> nodes;
        lock (mapCacheLock) nodes = mapCache.Values.Where(n => !n.IsDone).ToList();
        var steps = ComputeStepCounts();
        var rules = RichThings.Where(t => t.Worth > 0f).Select(t => (Thing: t, Words: t.Words.Split(',').Select(RichesFinder.Plain).Where(w => w != "").ToArray())).ToList();
        var worth = new Dictionary<Node, float>();
        richNames = [];
        foreach (var node in nodes)
        {
            var text = RichesFinder.Plain(MapSearchText(node) + " | " + string.Join(" | ", node.AtlasMods.Select(m => m.Key)));
            var here = rules.Where(r => r.Words.Any(text.Contains)).Select(r => r.Thing).OrderByDescending(t => t.Worth).ToList();
            if (here.Count == 0) continue;
            worth[node] = here.Sum(t => t.Worth * (wantedMechanics.Any(m => t.Name.Contains(m, StringComparison.OrdinalIgnoreCase)) ? s.ChosenMechanicBonus : 1f));
            richNames[node] = string.Join(" + ", here.Take(2).Select(t => t.Name));
        }
        riches = RichesFinder.Find(nodes, n => n.Neighbors.Values.Where(x => x is { IsNavigable: true }), n => worth.GetValueOrDefault(n),
            n => steps.TryGetValue(n.Coordinates, out int away) ? away : null, s.Areas, s.Reach, s.PreferNear);
        richLabels = riches.Select(Describe).ToList();
        richPath = riches.Count == 0 ? [] : RoutePlanner.Shortest(nodes.Where(n => n.IsUnlocked).ToList(), n => n.Neighbors.Values, n => !n.IsDone && n.IsNavigable,
            n => ReferenceEquals(n, riches[0].Entry), n => SpeedCost(n, Settings.NextMaps.SpeedImportance)).Select(x => x.Node).ToList();
        LogMessage("ExileMaps rich areas: " + string.Join(" / ", richLabels));
    }

    private string Describe(RichesFinder.Area<Node> area)
    {
        var things = area.Maps.Select(m => richNames[m].Split(" + ")[0]).GroupBy(x => x).Select(g => g.Count() > 1 ? $"{g.Count()}x {g.Key}" : g.Key).ToList();
        string more = things.Count > MostThingsNamed ? " and more" : "";
        return $"{string.Join(", ", things.Take(MostThingsNamed))}{more}, {area.Away} map{(area.Away == 1 ? "" : "s")} away";
    }

    private void DrawRiches()
    {
        var s = Settings.Riches;
        if (!s.Show) return;
        RefreshRiches();

        if (s.ShowPath && richPath.Count > 1)
        {
            DrawPath(richPath, Color.FromArgb(200, 0, 0, 0), s.LineWidth + 4f);
            DrawPath(richPath, s.AreaColor, s.LineWidth);
        }
        for (int i = riches.Count - 1; i >= 0; i--) // the best one last, so it sits on top
            DrawRichArea(riches[i], i, s);
    }

    private void DrawRichArea(RichesFinder.Area<Node> area, int index, RichesSettings s)
    {
        string title = $"RICH AREA {index + 1}: {richLabels[index]}";
        bool anyOnScreen = false;
        foreach (var map in area.Maps)
        {
            if (map.MapNode?.Element == null) continue;
            var rect = GetNodeRect(map);
            if (rect.Width <= 0 || !IsOnScreen(rect.Center)) continue;
            anyOnScreen = true;
            float radius = MathF.Max(rect.Width, rect.Height) * 0.6f * s.CircleSize;
            Graphics.DrawCircle(rect.Center, radius, Color.Black, 8f, 40);
            Graphics.DrawCircle(rect.Center, radius, s.AreaColor, 4f, 40);
            // The area's name goes over its best map, and each other map says what's on it underneath, clear of the route's labels
            using var _ = TextSizing.TextSize.Use(Graphics, Settings.Graphics.TextSizes.RichAreas);
            bool top = ReferenceEquals(map, area.Maps[0]);
            if (top) DrawCenteredTextWithBackground(title, rect.Center - new Vector2(0f, radius + 46f), Color.Black, s.AreaColor, true, 10, 4);
            DrawCenteredTextWithBackground(richNames[map], rect.Center + new Vector2(0f, radius + 40f), s.AreaColor, Color.FromArgb(220, 0, 0, 0), true, 8, 3);
        }
        if (anyOnScreen || area.Entry.MapNode?.Element == null) return;
        DrawWaypointArrow(new Waypoint { Name = title, Color = s.AreaColor, PathFromStart = [area.Entry, area.Entry] }, area.Entry, arrowOnly: true);
        offScreen.Insert(0, (title, s.AreaColor, area.Entry));
    }

    /// <summary>For the bar beside the Atlas search box.</summary>
    private void DrawRichButton()
    {
        if (!Settings.Riches.Show || !Settings.Riches.ShowGoButton || riches.Count == 0) return;
        var c = Settings.Riches.AreaColor;
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(c.R / 255f, c.G / 255f, c.B / 255f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0f, 0f, 0f, 1f));
        bool go = ImGui.Button("GO TO RICHEST");
        ImGui.PopStyleColor(2);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(richLabels[0] + ". Moves the Atlas there.");
        if (go) GoTo(riches[0].Entry);
        ImGui.SameLine();
    }
}
