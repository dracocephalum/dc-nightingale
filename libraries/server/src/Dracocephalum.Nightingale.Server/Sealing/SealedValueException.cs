namespace Dracocephalum.Nightingale.Server.Sealing;

/// <summary>
/// A value could not be sealed or opened. It never carries the value or a key, only which key
/// by its id, so it is safe to log and to show an operator.
/// </summary>
internal sealed class SealedValueException : Exception
{
    private SealedValueException(SealedValueFailure failure, int? keyId, string message, Exception? innerException)
        : base(message, innerException)
    {
        Failure = failure;
        KeyId = keyId;
    }

    /// <summary>Gets why.</summary>
    public SealedValueFailure Failure { get; }

    /// <summary>Gets the id of the key the value names, where it got as far as naming one.</summary>
    public int? KeyId { get; }

    public static SealedValueException NoKeyConfigured() =>
        new(SealedValueFailure.NoKeyConfigured, null, $"No master key is configured. Set {NightingaleOptionsBase.SectionName}:{nameof(NightingaleOptionsBase.MasterKey)}:{nameof(NightingaleOptionsBase.MasterKeyOptions.Keys)} and {nameof(NightingaleOptionsBase.MasterKeyOptions.ActiveId)}.", null);

    public static SealedValueException UnknownKey(int keyId) =>
        new(SealedValueFailure.UnknownKey, keyId, $"The value was sealed under master key {keyId}, which is not configured here. A key stays in {NightingaleOptionsBase.SectionName}:{nameof(NightingaleOptionsBase.MasterKey)}:{nameof(NightingaleOptionsBase.MasterKeyOptions.Keys)} for as long as anything sealed under it is kept.", null);

    public static SealedValueException UnknownFormat(string what) =>
        new(SealedValueFailure.UnknownFormat, null, $"The value is not a sealed value this version reads: {what}.", null);

    public static SealedValueException NotAuthentic(int keyId, Exception innerException) =>
        new(SealedValueFailure.NotAuthentic, keyId, $"The value did not open under master key {keyId}: it was changed, it was sealed for another purpose or row, or the key configured under that id is not the one it was sealed under.", innerException);
}
