using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace DCSNavLink.Core.Protocol;

/// <summary>
/// Password-authenticated, encrypted framing used between the PC app and the tablet (see docs/PROTOCOL.md).
///
///  frame          = uint32 big-endian length + payload (max 4 MiB)
///  1. server -> client  : "NL1" | salt[16] | serverNonce[16]
///  2. client -> server  : clientNonce[16] | HMAC(K, "C" | sn | cn)
///  3. server -> client  : HMAC(K, "S" | sn | cn)             (mutual proof; client aborts on mismatch)
///  K   = PBKDF2-HMAC-SHA256(password, salt, 120000, 32)
///  kc2s = HMAC(K, "c2s" | sn | cn), ks2c = HMAC(K, "s2c" | sn | cn)
///  then every frame = AES-256-GCM(key_dir, nonce = 0000 | uint64 counter, plaintext UTF-8 JSON) as ciphertext|tag[16]
///  Counters start at 0 per direction; a replayed/reordered/forged frame fails the tag check and the connection is dropped.
/// </summary>
public static class SecureChannel
{
    public const int Iterations = 120_000;
    public const int MaxFrame = 4 * 1024 * 1024;
    public static readonly byte[] Magic = "NL1"u8.ToArray();

    public static byte[] DeriveKey(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, 32);

    public static byte[] Mac(byte[] key, string label, byte[] sn, byte[] cn)
    {
        var data = new byte[label.Length + sn.Length + cn.Length];
        Encoding.ASCII.GetBytes(label, 0, label.Length, data, 0);
        sn.CopyTo(data, label.Length);
        cn.CopyTo(data, label.Length + sn.Length);
        return HMACSHA256.HashData(key, data);
    }

    public static async Task WriteFrameAsync(Stream s, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var len = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)payload.Length);
        await s.WriteAsync(len, ct).ConfigureAwait(false);
        await s.WriteAsync(payload, ct).ConfigureAwait(false);
        await s.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<byte[]> ReadFrameAsync(Stream s, CancellationToken ct)
    {
        var len = new byte[4];
        await s.ReadExactlyAsync(len, ct).ConfigureAwait(false);
        uint n = BinaryPrimitives.ReadUInt32BigEndian(len);
        if (n > MaxFrame) throw new InvalidDataException("frame too large");
        var buf = new byte[n];
        await s.ReadExactlyAsync(buf, ct).ConfigureAwait(false);
        return buf;
    }

    /// <summary>Server side of the handshake. Returns an open session or throws on a wrong password.</summary>
    public static async Task<Session> ServerHandshakeAsync(Stream s, byte[] key, byte[] salt, CancellationToken ct)
    {
        var sn = RandomNumberGenerator.GetBytes(16);
        await WriteFrameAsync(s, Concat(Magic, salt, sn), ct).ConfigureAwait(false);
        var reply = await ReadFrameAsync(s, ct).ConfigureAwait(false);
        if (reply.Length != 48) throw new AuthenticationFailedException("bad handshake");
        var cn = reply[..16];
        if (!CryptographicOperations.FixedTimeEquals(reply.AsSpan(16), Mac(key, "C", sn, cn)))
            throw new AuthenticationFailedException("wrong password");
        await WriteFrameAsync(s, Mac(key, "S", sn, cn), ct).ConfigureAwait(false);
        return new Session(s, Mac(key, "s2c", sn, cn), Mac(key, "c2s", sn, cn));
    }

    /// <summary>Client side of the handshake (used by tests; the Android app implements the same steps in Kotlin).</summary>
    public static async Task<Session> ClientHandshakeAsync(Stream s, string password, CancellationToken ct)
    {
        var hello = await ReadFrameAsync(s, ct).ConfigureAwait(false);
        if (hello.Length != 35 || !hello.AsSpan(0, 3).SequenceEqual(Magic)) throw new InvalidDataException("not a DCSNavLink server");
        var salt = hello[3..19];
        var sn = hello[19..35];
        var key = DeriveKey(password, salt);
        var cn = RandomNumberGenerator.GetBytes(16);
        await WriteFrameAsync(s, Concat(cn, Mac(key, "C", sn, cn)), ct).ConfigureAwait(false);
        var proof = await ReadFrameAsync(s, ct).ConfigureAwait(false);
        if (!CryptographicOperations.FixedTimeEquals(proof, Mac(key, "S", sn, cn)))
            throw new AuthenticationFailedException("server failed to prove the password");
        return new Session(s, Mac(key, "c2s", sn, cn), Mac(key, "s2c", sn, cn));
    }

    static byte[] Concat(params byte[][] parts)
    {
        var r = new byte[parts.Sum(p => p.Length)];
        int o = 0;
        foreach (var p in parts) { p.CopyTo(r, o); o += p.Length; }
        return r;
    }

    /// <summary>An authenticated, encrypted duplex message stream. Send is thread-safe.</summary>
    public sealed class Session : IDisposable
    {
        readonly Stream _s;
        readonly AesGcm _tx, _rx;
        ulong _txCtr, _rxCtr;
        readonly SemaphoreSlim _sendLock = new(1, 1);

        internal Session(Stream s, byte[] txKey, byte[] rxKey)
        {
            _s = s;
            _tx = new AesGcm(txKey, 16);
            _rx = new AesGcm(rxKey, 16);
        }

        static byte[] Nonce(ulong ctr)
        {
            var n = new byte[12];
            BinaryPrimitives.WriteUInt64BigEndian(n.AsSpan(4), ctr);
            return n;
        }

        public async Task SendAsync(string json, CancellationToken ct)
        {
            var plain = Encoding.UTF8.GetBytes(json);
            await _sendLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var frame = new byte[plain.Length + 16];
                _tx.Encrypt(Nonce(_txCtr++), plain, frame.AsSpan(0, plain.Length), frame.AsSpan(plain.Length));
                await WriteFrameAsync(_s, frame, ct).ConfigureAwait(false);
            }
            finally { _sendLock.Release(); }
        }

        public async Task<string> ReceiveAsync(CancellationToken ct)
        {
            var frame = await ReadFrameAsync(_s, ct).ConfigureAwait(false);
            if (frame.Length < 16) throw new InvalidDataException("short frame");
            var plain = new byte[frame.Length - 16];
            _rx.Decrypt(Nonce(_rxCtr++), frame.AsSpan(0, plain.Length), frame.AsSpan(plain.Length), plain); // throws on tamper/replay
            return Encoding.UTF8.GetString(plain);
        }

        public void Dispose()
        {
            _tx.Dispose();
            _rx.Dispose();
            _sendLock.Dispose();
        }
    }
}

public sealed class AuthenticationFailedException(string message) : Exception(message);
