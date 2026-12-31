namespace Dracocephalum.Nightingale.Server.Sealing;

/// <summary>
/// Seals a secret a table has to hold, and opens it again. A sealed value says which master key
/// it was sealed under, opens only for the purpose and the row it was sealed for, and is refused
/// when a byte of it was changed.
/// </summary>
internal interface IValueSealer
{
    /// <summary>Seals a value under the active master key.</summary>
    /// <param name="purpose">What kind of value it is; a value opens under the purpose it was sealed for and no other.</param>
    /// <param name="binding">The row and column it is stored in.</param>
    /// <param name="value">The secret.</param>
    /// <returns>The sealed value, different each time for the same secret.</returns>
    /// <exception cref="SealedValueException">No master key is configured.</exception>
    byte[] Seal(string purpose, SealBinding binding, ReadOnlySpan<byte> value);

    /// <summary>Opens a sealed value.</summary>
    /// <param name="purpose">The purpose it was sealed for.</param>
    /// <param name="binding">The row and column it was read from.</param>
    /// <param name="sealedValue">What <see cref="Seal"/> returned.</param>
    /// <returns>The secret; the caller's to clear when done with it.</returns>
    /// <exception cref="SealedValueException">Its key is not configured here, its format is not known, or it does not open: it was changed, or sealed for another purpose or row.</exception>
    byte[] Open(string purpose, SealBinding binding, ReadOnlySpan<byte> sealedValue);

    /// <summary>Says whether a value was sealed under the active key, so that a rotation finds the ones still to seal again.</summary>
    /// <exception cref="SealedValueException">Its format is not known.</exception>
    bool IsSealedUnderActiveKey(ReadOnlySpan<byte> sealedValue);
}
