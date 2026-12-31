namespace Dracocephalum.Nightingale.Server.Sealing;

/// <summary>
/// A secret could not be sealed or opened. It never carries the secret or a key, only which key
/// by its id, so it is safe to log and to show an operator.
/// </summary>
internal sealed class SealedSecretException : Exception
{
    private SealedSecretException(SealedSecretFailure failure, int? keyId, string message, Exception? innerException)
        : base(message, innerException)
    {
        Failure = failure;
        KeyId = keyId;
    }

    /// <summary>Gets why.</summary>
    public SealedSecretFailure Failure { get; }

    /// <summary>Gets the id of the key the secret names, where it got as far as naming one.</summary>
    public int? KeyId { get; }

    public static SealedSecretException NoKeyConfigured() =>
        new(SealedSecretFailure.NoKeyConfigured, null, $"No master key is configured. Set {NightingaleOptionsBase.SectionName}:{nameof(NightingaleOptionsBase.MasterKey)}:{nameof(NightingaleOptionsBase.MasterKeyOptions.Keys)} and {nameof(NightingaleOptionsBase.MasterKeyOptions.ActiveId)}.", null);

    public static SealedSecretException UnknownKey(int keyId) =>
        new(SealedSecretFailure.UnknownKey, keyId, $"The secret was sealed under master key {keyId}, which is not configured here. A key stays in {NightingaleOptionsBase.SectionName}:{nameof(NightingaleOptionsBase.MasterKey)}:{nameof(NightingaleOptionsBase.MasterKeyOptions.Keys)} for as long as anything sealed under it is kept.", null);

    public static SealedSecretException UnknownFormat(string what) =>
        new(SealedSecretFailure.UnknownFormat, null, $"The value is not a sealed secret this version reads: {what}.", null);

    public static SealedSecretException NotAuthentic(int keyId, Exception innerException) =>
        new(SealedSecretFailure.NotAuthentic, keyId, $"The secret did not open under master key {keyId}: it was changed, it was sealed for another purpose or row, or the key configured under that id is not the one it was sealed under.", innerException);
}
