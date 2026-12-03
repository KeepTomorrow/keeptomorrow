using System.Text;
using Org.BouncyCastle.Math.EC.Rfc8032;

namespace KeepTomorrow.Tests;

internal static class TestData
{
    /// <summary>Signs <paramref name="message"/> with an Ed25519 test key, as our publish scripts do with ours.</summary>
    public static byte[] Sign(byte[] key, byte[] message)
    {
        var signature = new byte[Ed25519.SignatureSize];
        Ed25519.Sign(key, 0, message, 0, message.Length, signature, 0);
        return signature;
    }

    public static byte[] PublicKey(byte[] key)
    {
        var publicKey = new byte[Ed25519.PublicKeySize];
        Ed25519.GeneratePublicKey(key, 0, publicKey, 0);
        return publicKey;
    }

    /// <summary>A standard DNS query for one name, with "recursion desired".</summary>
    public static byte[] Query(string name, int type = 1, int id = 0x1234)
    {
        var msg = new List<byte> { (byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in name.Split('.'))
        {
            msg.Add((byte)label.Length);
            msg.AddRange(Encoding.ASCII.GetBytes(label));
        }
        msg.AddRange([0, (byte)(type >> 8), (byte)type, 0, 1]);
        return [.. msg];
    }

    /// <summary>An answer to <see cref="Query"/> with one A record. <see cref="Ttl"/> reads its TTL.</summary>
    public static byte[] Answer(string name, uint ttl)
    {
        var answer = Query(name);
        answer[2] = 0x81; // Response, recursion desired
        answer[3] = 0x80; // Recursion available
        answer[7] = 1; // One answer
        byte[] record = [0xc0, 12, 0, 1, 0, 1, (byte)(ttl >> 24), (byte)(ttl >> 16), (byte)(ttl >> 8), (byte)ttl, 0, 4, 192, 0, 2, 1];
        return [.. answer, .. record]; // The record's name points back to the question's.
    }

    /// <summary>The TTL of the last record, before its data length and 4-byte address.</summary>
    public static uint Ttl(byte[] answer) => Dns.U32(answer, answer.Length - 10);

    public static int Rcode(byte[] reply) => reply[3] & 0x0f;
}
