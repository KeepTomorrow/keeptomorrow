using System.Buffers.Binary;

namespace KeepTomorrow.Filter;

/// <summary>
/// Blocked domains, stored as sorted 64-bit hashes to keep large lists small in memory.
/// A domain is blocked when it or any of its parent domains is on the list.
/// Same format and rules as the Android app.
/// </summary>
public sealed class Blocklist
{
    private static readonly HashSet<string> HostsAddresses = ["0.0.0.0", "127.0.0.1", "::", "::1"];

    private readonly ulong[] hashes;

    private Blocklist(ulong[] hashes) => this.hashes = hashes;

    public int Count => hashes.Length;

    public static Blocklist Parse(IEnumerable<string> lines) => new Builder().Add(lines).Build();

    /// <summary>Text lists, plus <c>.hashes</c> files for our own lists (unreadable in the app), plus optional custom domains.</summary>
    public static Blocklist FromFiles(IEnumerable<string> paths, IEnumerable<string>? extraDomains = null)
    {
        var builder = paths.Aggregate(new Builder(), (b, path) =>
            path.EndsWith(".hashes") ? b.AddHashes(File.ReadAllBytes(path)) : b.Add(File.ReadLines(path)));
        if (extraDomains is not null) builder.Add(extraDomains);
        return builder.Build();
    }

    public static IEnumerable<string> FilesIn(string folder) =>
        Directory.GetFiles(folder, "*.txt").Concat(Directory.GetFiles(folder, "*.hashes"));

    public bool IsBlocked(string domain)
    {
        if (Normalize(domain) is not { } name) return false;
        ReadOnlySpan<char> rest = name;
        while (true)
        {
            if (Array.BinarySearch(hashes, Hash(rest)) >= 0) return true;
            var dot = rest.IndexOf('.');
            if (dot < 0) return false;
            rest = rest[(dot + 1)..];
        }
    }

    /// <summary>Collects entries from any number of lists.</summary>
    public sealed class Builder
    {
        private readonly List<ulong> items = [];

        public Builder Add(IEnumerable<string> lines)
        {
            foreach (var line in lines)
            {
                if (ParseLine(line) is { } name) items.Add(Hash(name));
            }
            return this;
        }

        /// <summary>Already hashed entries: 8-byte big-endian numbers, as scripts/hash_lists.py writes them.</summary>
        public Builder AddHashes(ReadOnlySpan<byte> bytes)
        {
            for (var i = 0; i + 8 <= bytes.Length; i += 8) items.Add(BinaryPrimitives.ReadUInt64BigEndian(bytes[i..]));
            return this;
        }

        public Blocklist Build()
        {
            var sorted = items.ToArray();
            Array.Sort(sorted);
            var unique = 0;
            foreach (var h in sorted)
            {
                if (unique == 0 || sorted[unique - 1] != h) sorted[unique++] = h;
            }
            return new Blocklist(sorted[..unique]);
        }
    }

    /// <summary>One entry: a plain domain, a hosts-file line or a <c>||domain^</c> rule.</summary>
    private static string? ParseLine(string line)
    {
        var comment = line.IndexOf('#');
        var text = (comment >= 0 ? line[..comment] : line).Trim();
        if (text.Length == 0 || text[0] == '!') return null;
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var entry = parts.Length > 1 && HostsAddresses.Contains(parts[0]) ? parts[1] : parts[0];
        if (entry.StartsWith("||")) entry = entry[2..];
        if (entry.EndsWith('^')) entry = entry[..^1];
        if (entry.StartsWith("*.")) entry = entry[2..];
        return Normalize(entry);
    }

    /// <summary>Lowercase, no trailing dot, at least two labels. Null for anything else.</summary>
    internal static string? Normalize(string domain)
    {
        var name = domain.Trim().TrimEnd('.').ToLowerInvariant();
        if (name.Length is < 3 or > 253 || !name.Contains('.') || name[0] == '.' || name.Contains("..")) return null;
        foreach (var c in name)
        {
            if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_' or '.')) return null;
        }
        return name;
    }

    /// <summary>FNV-1a. Collisions are negligible at list sizes in the millions.</summary>
    internal static ulong Hash(ReadOnlySpan<char> name)
    {
        var h = 0xcbf29ce484222325UL;
        foreach (var c in name)
        {
            h ^= c;
            h *= 0x100000001b3UL;
        }
        return h;
    }
}
