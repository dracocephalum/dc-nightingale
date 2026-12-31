using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Dracocephalum.Nightingale.Server.Sealing;

/// <summary>
/// The sealer over the master keys the host configured. A sealed value is one format byte, the
/// key's id, a nonce, the tag and the ciphertext; the format byte, the id and the binding are
/// authenticated with it. One instance serves every caller and may be called concurrently. The
/// plan it follows is <c>PLANNED.md</c>, <em>The control plane, and what configuration
/// holds</em>.
/// </summary>
/// <param name="options">The master keys and which is active.</param>
internal sealed class ValueSealer(NightingaleOptionsBase.MasterKeyOptions options) : IValueSealer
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
    public byte[] Seal(string purpose, SealBinding binding, ReadOnlySpan<byte> value)
    {
        ArgumentException.ThrowIfNullOrEmpty(purpose);
        if (options.Keys.Count == 0)
        {
            throw SealedValueException.NoKeyConfigured();
        }

        var keyId = options.ActiveId;
        var sealedValue = new byte[Overhead + value.Length];
        var header = sealedValue.AsSpan(0, HeaderLength);
        header[0] = Format;
        BinaryPrimitives.WriteInt32BigEndian(header[1..], keyId);
        var nonce = sealedValue.AsSpan(HeaderLength, NonceLength);

        // A random nonce is safe for as many values as a key will ever seal here, some thousands
        // of rows: the bound for one key is far past that, about four thousand million.
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(GetKey(keyId, purpose), TagLength);
        aes.Encrypt(
            nonce,
            value,
            sealedValue.AsSpan(Overhead),
            sealedValue.AsSpan(HeaderLength + NonceLength, TagLength),
            ToAssociatedData(header, binding));
        return sealedValue;
    }

    /// <inheritdoc/>
    public byte[] Open(string purpose, SealBinding binding, ReadOnlySpan<byte> sealedValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(purpose);
        var keyId = ReadKeyId(sealedValue);
        if (!options.Keys.ContainsKey(keyId))
        {
            throw SealedValueException.UnknownKey(keyId);
        }

        var value = new byte[sealedValue.Length - Overhead];
        using var aes = new AesGcm(GetKey(keyId, purpose), TagLength);
        try
        {
            aes.Decrypt(
                sealedValue.Slice(HeaderLength, NonceLength),
                sealedValue[Overhead..],
                sealedValue.Slice(HeaderLength + NonceLength, TagLength),
                value,
                ToAssociatedData(sealedValue[..HeaderLength], binding));
        }
        catch (AuthenticationTagMismatchException exception)
        {
            throw SealedValueException.NotAuthentic(keyId, exception);
        }

        return value;
    }

    /// <inheritdoc/>
    public bool IsSealedUnderActiveKey(ReadOnlySpan<byte> sealedValue) =>
        ReadKeyId(sealedValue) == options.ActiveId;

    private static int ReadKeyId(ReadOnlySpan<byte> sealedValue)
    {
        if (sealedValue.Length < Overhead)
        {
            throw SealedValueException.UnknownFormat($"it is {sealedValue.Length} bytes, shorter than a sealed value of nothing");
        }

        if (sealedValue[0] != Format)
        {
            throw SealedValueException.UnknownFormat($"it says format {sealedValue[0]}");
        }

        return BinaryPrimitives.ReadInt32BigEndian(sealedValue[1..]);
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
