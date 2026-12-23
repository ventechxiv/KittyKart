using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace KittyKart.Core;

/// <summary>One "## X.Y.Z.W — date" section of CHANGELOG.md.</summary>
public sealed record ReleaseNotesEntry(Version Version, string? Date, IReadOnlyList<string> Lines);

/// <summary>Reads the changelog that ships inside the plugin. Sections marked "Unreleased" are never shown.</summary>
public static partial class ReleaseNotes
{
    [GeneratedRegex(@"^##\s+v?(\d+(?:\.\d+){1,3})\s*(?:[—–-]\s*(.+?))?\s*$")]
    private static partial Regex Heading();

    public static List<ReleaseNotesEntry> LoadEmbedded()
    {
        using var stream = typeof(ReleaseNotes).Assembly.GetManifestResourceStream("KittyKart.CHANGELOG.md");
        if (stream == null) return [];
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Released versions in the order they're written, newest first.</summary>
    public static List<ReleaseNotesEntry> Parse(string markdown)
    {
        var entries = new List<ReleaseNotesEntry>();
        List<string>? lines = null;
        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.StartsWith('#'))
            {
                lines = null;
                var m = Heading().Match(raw);
                var date = m.Groups[2].Success ? m.Groups[2].Value : null;
                if (!m.Success || date?.Contains("unreleased", StringComparison.OrdinalIgnoreCase) == true) continue;
                lines = [];
                entries.Add(new ReleaseNotesEntry(Normalize(Version.Parse(m.Groups[1].Value)), date, lines));
                continue;
            }

            var text = raw.Trim().Replace("**", "").Replace("`", "");
            if (lines == null || text.Length == 0) continue;

            // An indented line carries on from the one above it.
            if (raw[0] == ' ' && !text.StartsWith("- ") && lines.Count > 0) lines[^1] += " " + text;
            else lines.Add(text);
        }

        return entries;
    }

    /// <summary>What to show after an update. On the very first run that's just the current version.</summary>
    public static List<ReleaseNotesEntry> NewSince(IEnumerable<ReleaseNotesEntry> all, Version? lastSeen, Version current)
    {
        current = Normalize(current);
        return all.Where(e => e.Version <= current && (lastSeen == null ? e.Version == current : e.Version > Normalize(lastSeen))).ToList();
    }

    /// <summary>Treats 1.0 and 1.0.0.0 as the same version.</summary>
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
}
