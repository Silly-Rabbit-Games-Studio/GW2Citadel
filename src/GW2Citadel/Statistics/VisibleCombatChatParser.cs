using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace GW2Citadel.Statistics;

public sealed record VisibleCombatEntry(string Skill, string Target, long Amount)
{
    // Target is the attacker on a received hit, and "yourself" on a self-heal.
    public bool IsIncoming { get; init; }
    public bool IsCritical { get; init; }
    public bool IsSelfHeal { get; init; }
}

public sealed class VisibleCombatChatParser
{
    private const int HistoryLimit = 256;
    private const string Amount = @"(?<amount>[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)";
    private const string Actor = @"(?<actor>[\p{L}\p{N}][\p{L}\p{M}\p{N} '\-.,()\[\]]{0,95}?)";
    private const string Skill = @"(?:\[(?<skill>[^\[\]]{1,96})\]|(?<skill>[\p{L}\p{N}][\p{L}\p{M}\p{N} '\-!(),:]{0,95}?))";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Timestamp = new(@"^\[(?<time>\d{1,2}:\d{2}(?::\d{2})?(?: ?[AP]M)?)\]\s*", Options);
    private static readonly Regex Spaces = new(@"\s+");
    private static readonly Regex Outgoing = new(@"^You (?<crit>critically )?hit " + Actor + " for " + Amount + " using " + Skill + @"\s*\.?$", Options);
    private static readonly Regex SkillFirst = new(@"^Your " + Skill + " (?<crit>critically )?hits " + Actor + " for " + Amount + @"\s*\.?$", Options);
    private static readonly Regex Incoming = new("^" + Actor + " (?<crit>critically )?(?<incoming>hits you) for " + Amount + " using " + Skill + @"\s*\.?$", Options);
    private static readonly Regex SelfHeal = new("^You (?<heal>heal) (?<actor>yourself) for " + Amount + " using " + Skill + @"\s*\.?$", Options);
    private static readonly Regex EntryStart = new(@"^(?:You (?:(?:critically )?hit|heal yourself)\b|Your\b)|\b(?:critically )?hits you\b", Options);

    private readonly List<ChatRow> history = new();
    private bool hasBaseline;

    public void Reset()
    {
        history.Clear();
        hasBaseline = false;
    }

    public IReadOnlyList<VisibleCombatEntry> Observe(IEnumerable<string> visibleLines)
    {
        var rows = ReadRows(visibleLines, out bool sawText);
        if (rows.Count == 0)
        {
            // A faded or temporarily obscured chat box must not replay events when it reappears.
            hasBaseline |= sawText;
            return Array.Empty<VisibleCombatEntry>();
        }

        if (!hasBaseline || history.Count == 0)
        {
            bool wasEmpty = hasBaseline;
            Remember(rows);
            hasBaseline = true;
            return wasEmpty ? rows.Select(row => row.Entry).ToArray() : Array.Empty<VisibleCombatEntry>();
        }

        // A cropped or scrolled-back view can be wholly contained in recent history.
        for (int start = history.Count - rows.Count; start >= 0; start--)
        {
            if (Matches(start, rows, rows.Count))
                return Array.Empty<VisibleCombatEntry>();
        }

        for (int length = Math.Min(history.Count, rows.Count); length > 0; length--)
        {
            if (!Matches(history.Count - length, rows, length))
                continue;
            var appended = rows.GetRange(length, rows.Count - length);
            Remember(appended);
            return appended.Select(row => row.Entry).ToArray();
        }

        // With no common line, a tab change and a screenful of new events are indistinguishable.
        history.Clear();
        Remember(rows);
        return Array.Empty<VisibleCombatEntry>();
    }

    private bool Matches(int start, List<ChatRow> rows, int count)
    {
        for (int index = 0; index < count; index++)
        {
            if (!history[start + index].Equals(rows[index]))
                return false;
        }
        return true;
    }

    private void Remember(List<ChatRow> rows)
    {
        history.AddRange(rows);
        if (history.Count > HistoryLimit)
            history.RemoveRange(0, history.Count - HistoryLimit);
    }

    private static List<ChatRow> ReadRows(IEnumerable<string> visibleLines, out bool sawText)
    {
        sawText = false;
        var rows = new List<ChatRow>();
        string pending = "";
        string time = "";
        int lineCount = 0;
        foreach (string raw in visibleLines)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > 400)
            {
                pending = "";
                continue;
            }
            string line = Spaces.Replace(raw.Trim().Replace('’', '\''), " ");
            sawText = true;
            var stamp = Timestamp.Match(line);
            if (stamp.Success)
                line = line.Substring(stamp.Length);
            if (EntryStart.IsMatch(line))
            {
                pending = line;
                time = stamp.Groups["time"].Value;
                lineCount = 1;
            }
            else if (pending.Length > 0 && !stamp.Success && lineCount < 3)
            {
                pending += " " + line;
                lineCount++;
            }
            else
            {
                pending = "";
                continue;
            }

            var match = Outgoing.Match(pending);
            if (!match.Success)
                match = SkillFirst.Match(pending);
            if (!match.Success)
                match = Incoming.Match(pending);
            if (!match.Success)
                match = SelfHeal.Match(pending);
            if (!match.Success)
                continue;
            if (long.TryParse(match.Groups["amount"].Value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out long amount) && amount > 0)
            {
                var entry = new VisibleCombatEntry(match.Groups["skill"].Value.Trim(), match.Groups["actor"].Value, amount)
                {
                    IsIncoming = match.Groups["incoming"].Success,
                    IsCritical = match.Groups["crit"].Success,
                    IsSelfHeal = match.Groups["heal"].Success
                };
                rows.Add(new ChatRow(time, entry));
            }
            pending = "";
        }
        return rows;
    }

    private sealed record ChatRow(string Timestamp, VisibleCombatEntry Entry);
}
