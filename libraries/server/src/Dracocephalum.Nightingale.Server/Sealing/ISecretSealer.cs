namespace Dracocephalum.Nightingale.Server.Sealing;

/// <summary>
/// Seals a secret a table has to hold, and opens it again. A sealed secret says which master key
/// it was sealed under, opens only for the purpose and the row it was sealed for, and is refused
/// when a byte of it was changed.
/// </summary>
internal interface ISecretSealer
{
    /// <summary>Seals a secret under the active master key.</summary>
    /// <param name="purpose">What kind of secret it is; a secret opens under the purpose it was sealed for and no other.</param>
    /// <param name="binding">The row and column it is stored in.</param>
    /// <param name="secret">The secret.</param>
    /// <returns>The sealed secret, different each time for the same secret.</returns>
    /// <exception cref="SealedSecretException">No master key is configured.</exception>
    byte[] Seal(string purpose, SealBinding binding, ReadOnlySpan<byte> secret);

    /// <summary>Opens a sealed secret.</summary>
    /// <param name="purpose">The purpose it was sealed for.</param>
    /// <param name="binding">The row and column it was read from.</param>
    /// <param name="sealedSecret">What <see cref="Seal"/> returned.</param>
    /// <returns>The secret; the caller's to clear when done with it.</returns>
    /// <exception cref="SealedSecretException">Its key is not configured here, its format is not known, or it does not open: it was changed, or sealed for another purpose or row.</exception>
    byte[] Open(string purpose, SealBinding binding, ReadOnlySpan<byte> sealedSecret);

    /// <summary>Says whether a secret was sealed under the active key, so that a rotation finds the ones still to seal again.</summary>
    /// <exception cref="SealedSecretException">Its format is not known.</exception>
    bool IsSealedUnderActiveKey(ReadOnlySpan<byte> sealedSecret);
}
