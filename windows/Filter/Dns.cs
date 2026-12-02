using System.Buffers.Binary;
using System.Text;

namespace KeepTomorrow.Filter;

/// <summary>Just enough DNS to read a query's name, answer "no such domain" and shorten cache times. Same as Android.</summary>
public static class Dns
{
    private const int Opt = 41;

    public readonly record struct Question(string Name, int End);

    /// <summary>Reads the single question of a standard query. Null for anything else.</summary>
    public static Question? ParseQuestion(ReadOnlySpan<byte> msg)
    {
        if (msg.Length < 12) return null;
        var isResponse = (U16(msg, 2) & 0x8000) != 0;
        if (isResponse || U16(msg, 4) != 1) return null;
        var name = new StringBuilder();
        var i = 12;
        while (true)
        {
            if (i >= msg.Length) return null;
            int len = msg[i];
            if (len == 0) break;
            if (len > 63 || i + 1 + len > msg.Length) return null; // Also rejects compression pointers.
            if (name.Length > 0) name.Append('.');
            foreach (var b in msg.Slice(i + 1, len)) name.Append((char)b);
            i += 1 + len;
        }
        var end = i + 5; // Root label, type, class
        return end > msg.Length ? null : new Question(name.ToString().ToLowerInvariant(), end);
    }

    /// <summary>
    /// Lowers every TTL in an answer to at most <paramref name="max"/> seconds, so Windows doesn't keep
    /// using a cached answer long after the lists change. Unchanged if unreadable.
    /// </summary>
    public static byte[] CapTtls(byte[] answer, uint max)
    {
        if (answer.Length < 12) return answer;
        var capped = (byte[])answer.Clone();
        var i = 12;
        for (var n = U16(capped, 4); n > 0; n--)
        {
            i = SkipName(capped, i) + 4; // Type and class
            if (i < 4) return answer;
        }
        for (var n = U16(capped, 6) + U16(capped, 8) + U16(capped, 10); n > 0; n--)
        {
            i = SkipName(capped, i);
            if (i < 0 || i + 10 > capped.Length) return answer;
            if (U16(capped, i) != Opt && U32(capped, i + 4) > max) Put32(capped, i + 4, max); // OPT keeps flags in the TTL field.
            i += 10 + U16(capped, i + 8);
        }
        return i <= capped.Length ? capped : answer;
    }

    /// <summary>The position after the name at <paramref name="at"/>, or -1 if it's malformed. A pointer ends a name.</summary>
    private static int SkipName(ReadOnlySpan<byte> msg, int at)
    {
        var i = at;
        while (i < msg.Length)
        {
            int len = msg[i];
            if (len == 0) return i + 1;
            if ((len & 0xc0) == 0xc0) return i + 2 <= msg.Length ? i + 2 : -1;
            if ((len & 0xc0) != 0) return -1;
            i += 1 + len;
        }
        return -1;
    }

    /// <summary>An NXDOMAIN answer to the query, repeating its question.</summary>
    public static byte[] Nxdomain(ReadOnlySpan<byte> query, Question question)
    {
        var reply = query[..question.End].ToArray();
        var keep = U16(query, 2) & 0x7900; // Opcode and "recursion desired"
        Put16(reply, 2, 0x8000 | keep | 0x0080 | 3); // Response, recursion available, NXDOMAIN
        Put16(reply, 6, 0);
        Put16(reply, 8, 0);
        Put16(reply, 10, 0);
        return reply;
    }

    internal static int U16(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt16BigEndian(bytes[at..]);

    private static void Put16(Span<byte> bytes, int at, int value) =>
        BinaryPrimitives.WriteUInt16BigEndian(bytes[at..], (ushort)value);

    internal static uint U32(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt32BigEndian(bytes[at..]);

    private static void Put32(Span<byte> bytes, int at, uint value) => BinaryPrimitives.WriteUInt32BigEndian(bytes[at..], value);
}
