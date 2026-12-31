using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Dracocephalum.Nightingale.Server.Sealing;

/// <summary>
/// The sealer over the master keys the host configured. A sealed secret is one format byte, the
/// key's id, a nonce, the tag and the ciphertext; the format byte, the id and the binding are
/// authenticated with it. One instance serves every caller and may be called concurrently. The
/// plan it follows is <c>PLANNED.md</c>, <em>The control plane, and what configuration
/// holds</em>.
/// </summary>
/// <param name="options">The master keys and which is active.</param>
internal sealed class SecretSealer(NightingaleOptionsBase.MasterKeyOptions options) : ISecretSealer
{
    private const byte Format = 1;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int KeyLength = 32;
    private const int HeaderLength = 1 + sizeof(int);
    private const int Overhead = HeaderLength + NonceLength + TagLength;

    // A purpose's key is derived once: the derivation is the same every time, and a key is a
    // few bytes held for as long as the master key it came from is.
    private readonly ConcurrentDictionary<(int KeyId, string Purpose), byte[]> _derived = new();

    /// <inheritdoc/>
    public byte[] Seal(string purpose, SealBinding binding, ReadOnlySpan<byte> secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(purpose);
        if (options.Keys.Count == 0)
        {
            throw SealedSecretException.NoKeyConfigured();
        }

        var keyId = options.ActiveId;
        var sealedSecret = new byte[Overhead + secret.Length];
        var header = sealedSecret.AsSpan(0, HeaderLength);
        header[0] = Format;
        BinaryPrimitives.WriteInt32BigEndian(header[1..], keyId);
        var nonce = sealedSecret.AsSpan(HeaderLength, NonceLength);

        // A random nonce is safe for as many secrets as a key will ever seal here, some thousands
        // of rows: the bound for one key is far past that, about four thousand million.
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(GetKey(keyId, purpose), TagLength);
        aes.Encrypt(
            nonce,
            secret,
            sealedSecret.AsSpan(Overhead),
            sealedSecret.AsSpan(HeaderLength + NonceLength, TagLength),
            ToAssociatedData(header, binding));
        return sealedSecret;
    }

    /// <inheritdoc/>
    public byte[] Open(string purpose, SealBinding binding, ReadOnlySpan<byte> sealedSecret)
    {
        ArgumentException.ThrowIfNullOrEmpty(purpose);
        var keyId = ReadKeyId(sealedSecret);
        if (!options.Keys.ContainsKey(keyId))
        {
            throw SealedSecretException.UnknownKey(keyId);
        }

        var secret = new byte[sealedSecret.Length - Overhead];
        using var aes = new AesGcm(GetKey(keyId, purpose), TagLength);
        try
        {
            aes.Decrypt(
                sealedSecret.Slice(HeaderLength, NonceLength),
                sealedSecret[Overhead..],
                sealedSecret.Slice(HeaderLength + NonceLength, TagLength),
                secret,
                ToAssociatedData(sealedSecret[..HeaderLength], binding));
        }
        catch (AuthenticationTagMismatchException exception)
        {
            throw SealedSecretException.NotAuthentic(keyId, exception);
        }

        return secret;
    }

    /// <inheritdoc/>
    public bool IsSealedUnderActiveKey(ReadOnlySpan<byte> sealedSecret) =>
        ReadKeyId(sealedSecret) == options.ActiveId;

    private static int ReadKeyId(ReadOnlySpan<byte> sealedSecret)
    {
        if (sealedSecret.Length < Overhead)
        {
            throw SealedSecretException.UnknownFormat($"it is {sealedSecret.Length} bytes, shorter than a sealed secret of nothing");
        }

        if (sealedSecret[0] != Format)
        {
            throw SealedSecretException.UnknownFormat($"it says format {sealedSecret[0]}");
        }

        return BinaryPrimitives.ReadInt32BigEndian(sealedSecret[1..]);
    }

    private static byte[] ToAssociatedData(ReadOnlySpan<byte> header, SealBinding binding)
    {
        var bound = binding.ToBytes();
        var data = new byte[header.Length + bound.Length];
        header.CopyTo(data);
        bound.CopyTo(data.AsSpan(header.Length));
        return data;
    }

    private byte[] GetKey(int keyId, string purpose) =>
        _derived.GetOrAdd((keyId, purpose), static (key, keys) => HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            Convert.FromBase64String(keys[key.KeyId]),
            KeyLength,
            salt: null,
            info: Encoding.UTF8.GetBytes(key.Purpose)), options.Keys);
}
