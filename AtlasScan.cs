using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using ExileMaps.Classes;

namespace ExileMaps;

/// <summary>
/// Saves what the game says about every loaded Atlas map to config\ExileMaps\atlas_scan.txt.
/// Comparing a scan from before and after a map shows what marks the maps that really give Atlas points.
/// </summary>
public partial class ExileMapsCore
{
    private const int ScanEveryMs = 60_000;
    // Scans closer together than this are the same look at the Atlas, so the "before" scan is kept
    private static readonly TimeSpan SameVisit = TimeSpan.FromMinutes(3);
    private const string ScanFile = "atlas_scan.txt";
    private const string PreviousScanFile = "atlas_scan_previous.txt";
    private long nextScanAt;
    private Task scanTask;

    private void SaveAtlasScan(List<Node> nodes)
    {
        long now = Environment.TickCount64;
        if (now < nextScanAt || scanTask is { IsCompleted: false }) return;
        nextScanAt = now + ScanEveryMs;
        scanTask = Task.Run(() => // off the drawing thread, so the Atlas doesn't stutter
        {
            try
            {
                var sb = new StringBuilder();
                var server = GameController.IngameState.ServerData;
                sb.AppendLine($"Atlas scan {DateTime.Now:yyyy-MM-dd HH:mm:ss}, {nodes.Count} maps");
                sb.AppendLine($"Atlas passives taken: {Try(() => server.AtlasPassiveSkillIds.Count)}");
                sb.AppendLine($"Atlas stats: {Try(() => Show(server.AtlasStats))}");
                foreach (var n in nodes.OrderBy(n => n.Coordinates.ToString())) sb.AppendLine(DescribeMap(n));

                string path = Path.Combine(ConfigDirectory, ScanFile);
                if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > SameVisit) File.Copy(path, Path.Combine(ConfigDirectory, PreviousScanFile), true);
                File.WriteAllText(path, sb.ToString());
                LogMessage($"ExileMaps: saved {ScanFile}, {nodes.Count} maps");
            }
            catch (Exception e) { LogError($"ExileMaps: Atlas scan failed: {e.Message}"); }
        });
    }

    private static string DescribeMap(Node n)
    {
        var el = n.MapNode?.Element;
        return $"{n.Name} [{n.Id}] {n.Coordinates} | visited={n.IsVisited} completed={n.IsCompleted} unlocked={n.IsUnlocked} visible={n.IsVisible} point={n.GivesAtlasPoint}"
            + $" | flags={Try(() => Show(el?.Flags))} | stats={Try(() => Show(el?.Stats))} | content={Try(() => Show(el?.Content))}"
            + $" | identity={Try(() => Show(el?.ContentIdentity))} | icons={Try(() => Show(Hidden(el, "AtlasChildren")))} | passive={Try(() => el?.AtlasEntry?.PassiveSkill?.Id)}";
    }

    // AtlasChildren (the icons with their names) isn't public in ExileCore2
    private static object Hidden(object from, string name) => from?.GetType()
        .GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(from);

    private static string Try(Func<object> read)
    {
        try { return read()?.ToString() ?? "-"; }
        catch (Exception e) { return $"({e.GetType().Name})"; }
    }

    /// <summary>Lists are written out. Objects without a useful ToString show their simple properties.</summary>
    private static string Show(object value)
    {
        if (value is null) return "-";
        if (value is string s) return s;
        if (value is IEnumerable list) return "[" + string.Join("; ", list.Cast<object>().Take(40).Select(Show)) + "]";
        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || type.IsValueType || value.ToString() != type.ToString()) return value.ToString();
        return "{" + string.Join(", ", type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(p => p.GetIndexParameters().Length == 0 && (p.PropertyType == typeof(string) || p.PropertyType.IsPrimitive || p.PropertyType.IsEnum))
            .Select(p => $"{p.Name}={Try(() => p.GetValue(value))}")) + "}";
    }
}
