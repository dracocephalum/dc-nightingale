namespace Dracocephalum.Nightingale.Server;

/// <summary>What a server says of itself to a caller that has not signed in.</summary>
/// <param name="Version">The server's version, with the commit it was built from.</param>
/// <param name="AuthenticationRequired">Whether calls are authenticated.</param>
/// <param name="SupportsAllTenants">Whether a read may span all tenants.</param>
/// <param name="OrdinalsEnabled">Whether the store was initialized with ordinals.</param>
/// <param name="NumberingStopped">Why the ordinal sequencer is not numbering, or <see langword="null"/> while it is, and where the store has no ordinals.</param>
internal sealed record ServerDescription(string Version, bool AuthenticationRequired, bool SupportsAllTenants, bool OrdinalsEnabled, OrdinalSequencerException? NumberingStopped);
