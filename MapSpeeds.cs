using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ExileMaps.Classes;
using Newtonsoft.Json;

namespace ExileMaps;

/// <summary>Guesses how long each map takes from your own times, with a layout rating for maps you haven't run much.</summary>
public class MapSpeeds
{
    public class Ratings
    {
        public float Fast { get; set; } = 0.8f;
        public float Slow { get; set; } = 1.3f;
        public List<string> FastMaps { get; set; } = [];
        public List<string> SlowMaps { get; set; } = [];
    }

    private const float MinRatio = 0.4f, MaxRatio = 2.5f; // one odd run can't make a map look free or impossible
    private const float RatingWeight = 1f; // the layout rating counts as much as this many of your runs
    private readonly Ratings _ratings;
    private readonly Dictionary<string, List<float>> _times = new(StringComparer.OrdinalIgnoreCase);
    private readonly float _typical;

    public int Runs { get; }

    public MapSpeeds(Ratings ratings, IEnumerable<string> csvLines)
    {
        _ratings = ratings ?? new Ratings();
        foreach (var line in csvLines)
        {
            var p = line.Split(',');
            if (p.Length < 5 || !float.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0) continue;
            var id = BaseId(p[1]);
            if (id.Length == 0) continue;
            if (!_times.TryGetValue(id, out var list)) _times[id] = list = [];
            list.Add(seconds);
            Runs++;
        }
        _typical = Runs > 0 ? Median(_times.Values.SelectMany(x => x)) : 0f;
    }

    // The same layout with and without a boss
    private static string BaseId(string id) => (id ?? "").Trim().Replace("_NoBoss", "", StringComparison.OrdinalIgnoreCase);

    /// <summary>Your usual time in seconds, or null if you haven't finished this map yet.</summary>
    public float? YourTime(string id) => _times.TryGetValue(BaseId(id), out var t) ? Median(t) : null;

    /// <summary>1 is an average map, 0.5 takes half as long.</summary>
    public float Ratio(string id, string name)
    {
        float rating = Has(_ratings.FastMaps, name) ? _ratings.Fast : Has(_ratings.SlowMaps, name) ? _ratings.Slow : 1f;
        if (!_times.TryGetValue(BaseId(id), out var t)) return rating;
        float mine = Median(t) / _typical;
        return Math.Clamp((mine * t.Count + rating * RatingWeight) / (t.Count + RatingWeight), MinRatio, MaxRatio);
    }

    private static bool Has(List<string> names, string name) => names?.Contains(name, StringComparer.OrdinalIgnoreCase) == true;

    private static float Median(IEnumerable<float> values)
    {
        var v = values.OrderBy(x => x).ToList();
        return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2f;
    }
}

public partial class ExileMapsCore
{
    private const string RatingsFile = "json\\map_speeds.json";
    private const string TimesFile = "map_times.csv"; // written by MapTracker
    private MapSpeeds mapSpeeds = new(null, []);
    private DateTime mapTimesRead = DateTime.MinValue;
    private int mapSpeedsVersion;

    /// <summary>Reads the map times again when MapTracker has added one. Returns a number that changes when they do.</summary>
    private int RefreshMapSpeeds()
    {
        try
        {
            var path = Path.Combine(ConfigDirectory, "..", "MapTracker", TimesFile);
            var changed = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MaxValue; // MaxValue: no times yet
            if (changed == mapTimesRead) return mapSpeedsVersion;
            mapTimesRead = changed;
            var ratingsPath = Path.Combine(DirectoryFullName, RatingsFile);
            var ratings = File.Exists(ratingsPath) ? JsonConvert.DeserializeObject<MapSpeeds.Ratings>(File.ReadAllText(ratingsPath)) : null;
            mapSpeeds = new MapSpeeds(ratings, File.Exists(path) ? File.ReadAllLines(path) : []);
            mapSpeedsVersion++;
            LogMessage($"ExileMaps: route uses {mapSpeeds.Runs} of your map times");
        }
        catch (Exception e) { LogError($"ExileMaps: could not read map times: {e.Message}"); }
        return mapSpeedsVersion;
    }

    private float SpeedCost(Node n, float importance) => MathF.Pow(mapSpeeds.Ratio(n.Id, n.Name), importance);

    private string TimeText(Node n) => mapSpeeds.YourTime(n.Id) is { } s ? $"  ~{MathF.Max(1f, MathF.Round(s / 60f)):0}m" : "";
}
