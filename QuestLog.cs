using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExileCore2.PoEMemory;

namespace ExileMaps;

/// <summary>Works out which map the quest log is sending you to. No game access, so it can be tested on its own.</summary>
public static class QuestText
{
    // "Reach the Eastern Enigma Chamber". A map's own tooltip is only its name, so it can't be mistaken for a quest.
    private static readonly Regex Order = new(@"^(reach|travel|go|return|enter|find|defeat|kill|complete|clear|explore|conquer|investigate)\b", RegexOptions.IgnoreCase);

    public static HashSet<string> Targets(IEnumerable<string> texts, IReadOnlyCollection<string> stops)
    {
        var orders = texts.Where(t => Order.IsMatch(t)).ToList();
        return stops.Where(stop => orders.Any(o => o.Contains(Bare(stop), StringComparison.OrdinalIgnoreCase))).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string Bare(string name) => name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;
}

public partial class ExileMapsCore
{
    private const int QuestReadMs = 2000, QuestMaxDepth = 8, QuestMaxElements = 2500, CrowdedFrom = 150; // an element with this many children holds the maps
    private long questReadAt;
    private HashSet<string> questTargets = [];

    /// <summary>Quest stops named in the quest log on the Atlas screen. Keeps the last answer while the log is hidden.</summary>
    private HashSet<string> ReadQuestTargets(IReadOnlyCollection<string> stops)
    {
        long now = Environment.TickCount64;
        if (now - questReadAt < QuestReadMs) return questTargets;
        questReadAt = now;
        var texts = new List<string>();
        int visited = 0;
        void Walk(Element e, int depth)
        {
            if (e == null || depth > QuestMaxDepth || visited >= QuestMaxElements || !e.IsVisible) return;
            visited++;
            if (e.Text is { } text && !string.IsNullOrWhiteSpace(text)) texts.Add(text.Trim());
            if (e.ChildCount is 0 or > CrowdedFrom) return;
            foreach (var kid in e.Children) Walk(kid, depth + 1);
        }
        try { Walk(UI.WorldMap, 0); }
        catch (Exception e) { DebugSwallow("Quest log read", e); }
        var found = QuestText.Targets(texts, stops);
        if (found.Count > 0) questTargets = found;
        return questTargets;
    }
}
