namespace Dracocephalum.Nightingale.Server.Sealing;

/// <summary>Why a value could not be sealed or opened.</summary>
internal enum SealedValueFailure
{
    /// <summary>No master key is configured, so nothing can be sealed.</summary>
    NoKeyConfigured = 1,

    /// <summary>The value was sealed under a key this process is not configured with.</summary>
    UnknownKey = 2,

    /// <summary>The value is not in a format this version reads: it is too short, or says a version that is not known.</summary>
    UnknownFormat = 3,

    /// <summary>The value did not open: it was changed, or was sealed for another purpose, row or column, or the key of its id here is not the key it was sealed under.</summary>
    NotAuthentic = 4,
}
