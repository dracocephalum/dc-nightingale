namespace Dracocephalum.Nightingale.Server;

/// <summary>
/// The settings every Nightingale server has, whichever store backs it, bound from the
/// <c>Nightingale</c> configuration section. A backend's options derive from this class and add
/// what is theirs, so a host binds one tree and the server reads the part it owns through the
/// base. The type is also the constraint a registration accepts: whatever options a backend binds,
/// they are a Nightingale options tree. A sub-section's type is nested under the property that
/// binds it.
/// </summary>
public abstract class NightingaleOptionsBase
{
    /// <summary>The configuration section the options are bound from.</summary>
    public const string SectionName = "Nightingale";

    /// <summary>
    /// Gets or sets the schema the gateway keeps its own tables in: the persistent subscriptions, their parked events
    /// and outbox, the leases and the settings the store was initialized with. They are created
    /// and changed by the gateway's own migrations, whose history is kept in the same schema. It
    /// may be the schema the event store uses; the names do not collide.
    /// </summary>
    public string Schema { get; set; } = Data.NightingaleSchema.Default;

    /// <summary>
    /// Gets or sets the most events one append may carry, or <see langword="null"/>, the default,
    /// for no limit on their number. Where it is set, an append with more is refused before
    /// anything is written, and its caller sends several. An append is received in full and
    /// written in one transaction, which holds back live delivery until it commits; a host that
    /// wants that bounded sets a limit. The backend sets no ceiling of its own.
    /// </summary>
    public int? MaxEventsPerAppend { get; set; }

    /// <summary>Gets or sets what the server allows to be deleted.</summary>
    public DeletionSettings Deletion { get; set; } = new();

    /// <summary>Gets or sets how this instance takes part in a cluster of instances over one store.</summary>
    public ClusterSettings Cluster { get; set; } = new();

    /// <summary>Gets or sets how callers are authenticated; the <c>Nightingale:Auth</c> section.</summary>
    public AuthSettings Auth { get; set; } = new();

    /// <summary>Gets or sets how tenants are kept; the <c>Nightingale:Tenants</c> section.</summary>
    public TenantSettings Tenants { get; set; } = new();

    /// <summary>Gets or sets the master keys the server seals secrets under; the <c>Nightingale:MasterKey</c> section.</summary>
    public MasterKeyOptions MasterKey { get; set; } = new();

    /// <summary>
    /// How far the server lets a stream be taken away. A reset is not among them: it writes one
    /// metadata event and hides, never removes, so it is always allowed. Archive and delete are
    /// off by default: a store that never deletes keeps every event a consumer may still need and
    /// makes retention a decision rather than a habit, and a caller cannot raise the level; only
    /// the operator can, here.
    /// </summary>
    public sealed class DeletionSettings
    {
        /// <summary>Gets or sets the deletion level: each allows what the levels below it allow.</summary>
        public DeletionLevel Allowed { get; set; } = DeletionLevel.None;

        /// <summary>
        /// Refuses a level that is not one of the named ones. Configuration binds a number to the
        /// enum unchecked, and since the levels are compared by order, a number above the highest
        /// would allow everything.
        /// </summary>
        /// <exception cref="InvalidOperationException">The level is not a named one.</exception>
        public void Validate()
        {
            if (!Enum.IsDefined(Allowed))
            {
                throw new InvalidOperationException($"{SectionName}:{nameof(Deletion)}:{nameof(Allowed)} {Allowed} is not one of {string.Join(", ", Enum.GetNames<DeletionLevel>())}.");
            }
        }
    }

    /// <summary>
    /// How clients find the instance that runs a subscription. A persistent subscription runs in one
    /// instance at a time, the one holding its lease, and the lease carries that instance's
    /// address; an instance asked for a persistent subscription another runs refuses with that address, and the
    /// client goes there itself, the way the reference client follows a not-leader answer. The
    /// address is derived from what the server listens on unless one is configured here.
    /// </summary>
    public sealed class ClusterSettings
    {
        /// <summary>
        /// Gets or sets the address clients reach this instance at, an absolute http or https URI
        /// such as <c>http://node-1:5000</c>, or null to derive it: the address the server listens
        /// on, with a wildcard host replaced by this machine's name, which in a container or a pod
        /// is the routable one. Set it when that derivation is wrong for the network, such as
        /// behind address translation.
        /// </summary>
        public string? AdvertisedAddress { get; set; }

        /// <summary>Gets the advertised address as a URI, or null when there is none.</summary>
        public Uri? AdvertisedUri =>
            AdvertisedAddress is null ? null : new Uri(AdvertisedAddress, UriKind.Absolute);

        /// <summary>Checks the settings are usable.</summary>
        /// <exception cref="InvalidOperationException">The address is not an absolute http or https URI.</exception>
        public void Validate()
        {
            if (AdvertisedAddress is null)
            {
                return;
            }

            if (!Uri.TryCreate(AdvertisedAddress, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new InvalidOperationException(
                    $"Nightingale:Cluster:AdvertisedAddress '{AdvertisedAddress}' is not an absolute http or https URI.");
            }
        }
    }

    /// <summary>
    /// How callers are authenticated. On by default: every call but the features call carries a
    /// user name and password in the <c>authorization</c> header, verified against the built-in
    /// administrator, whose password is here so that nothing done through the API can lock
    /// everyone out, or against the credentials table. Off, every caller is the administrator.
    /// </summary>
    public sealed class AuthSettings
    {
        /// <summary>The default number of key-derivation iterations: OWASP's floor for PBKDF2-HMAC-SHA256.</summary>
        public const int DefaultIterations = 600_000;

        /// <summary>Gets or sets a value indicating whether calls are authenticated at all.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Gets or sets the built-in administrator's password; required while authentication is on and the administrator is not disabled.</summary>
        public string? AdminPassword { get; set; }

        /// <summary>Gets or sets a value indicating whether the built-in administrator is refused, once other administrators exist.</summary>
        public bool AdminDisabled { get; set; }

        /// <summary>Gets or sets the pepper: a secret mixed into every password before it is hashed, so a copy of the table alone verifies nothing. Empty for none.</summary>
        public string? Pepper { get; set; }

        /// <summary>Gets or sets the pepper's id, kept with each hash so the pepper can be rotated; the hash says which it was made under.</summary>
        public int PepperId { get; set; } = 1;

        /// <summary>Gets or sets how many key-derivation iterations a new hash uses; a hash made with fewer is remade on the next successful login.</summary>
        public int Iterations { get; set; } = DefaultIterations;

        /// <summary>Gets or sets a value indicating whether credentials are accepted over a connection that is not TLS; off, they are refused there, since Basic sends the password as it is.</summary>
        public bool AllowInsecureTransport { get; set; }

        /// <summary>Gets or sets for how long a verified name and password are remembered, so a slow hash is not recomputed on every call.</summary>
        public TimeSpan VerificationCacheDuration { get; set; } = TimeSpan.FromMinutes(5);

        /// <summary>Gets or sets how many wrong passwords in a row lock a credential out; 0 for never.</summary>
        public int LockoutThreshold { get; set; } = 5;

        /// <summary>Gets or sets for how long a locked-out credential is refused.</summary>
        public TimeSpan LockoutDuration { get; set; } = TimeSpan.FromMinutes(15);

        /// <summary>Gets or sets the shortest password accepted when one is set.</summary>
        public int MinimumPasswordLength { get; set; } = 12;

        /// <summary>Checks the settings against each other.</summary>
        /// <exception cref="InvalidOperationException">A setting is out of range, or the administrator has no password while needed.</exception>
        public void Validate()
        {
            if (Enabled && !AdminDisabled && string.IsNullOrEmpty(AdminPassword))
            {
                throw new InvalidOperationException($"{SectionName}:Auth:{nameof(AdminPassword)} is required while authentication is on and the built-in administrator is not disabled; set it, set {nameof(AdminDisabled)} once other administrators exist, or set {nameof(Enabled)} to false.");
            }

            if (Iterations < 10_000)
            {
                throw new InvalidOperationException($"{SectionName}:Auth:{nameof(Iterations)} must be at least 10000. It was {Iterations}.");
            }

            if (MinimumPasswordLength < 1 || LockoutThreshold < 0 || LockoutDuration < TimeSpan.Zero || VerificationCacheDuration < TimeSpan.Zero)
            {
                throw new InvalidOperationException($"{SectionName}:Auth: {nameof(MinimumPasswordLength)} must be at least 1, and {nameof(LockoutThreshold)}, {nameof(LockoutDuration)} and {nameof(VerificationCacheDuration)} must not be negative.");
            }
        }
    }

    /// <summary>How tenants are kept in memory on each instance.</summary>
    public sealed class TenantSettings
    {
        /// <summary>Gets or sets how often an instance reads the tenants again, which is how a tenant disabled or enabled on another instance is noticed.</summary>
        public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>Checks the settings.</summary>
        /// <exception cref="InvalidOperationException">The interval is not positive.</exception>
        public void Validate()
        {
            if (RefreshInterval <= TimeSpan.Zero)
            {
                throw new InvalidOperationException($"{SectionName}:Tenants:{nameof(RefreshInterval)} must be positive. It was {RefreshInterval}.");
            }
        }
    }

    /// <summary>
    /// The master keys: what a secret kept in a table is sealed under, so a copy of the table
    /// alone gives up nothing. None is needed until something is sealed. A key is never removed
    /// while anything sealed under it is kept; a new one is added under a new id and made active,
    /// and what the old one sealed is sealed again before the old one goes.
    /// </summary>
    public sealed class MasterKeyOptions
    {
        /// <summary>The fewest bytes a key may be: the length of the keys derived from it.</summary>
        public const int MinimumKeyLength = 32;

        /// <summary>Gets or sets the id of the key new values are sealed under; one of <see cref="Keys"/>.</summary>
        public int ActiveId { get; set; }

        /// <summary>
        /// Gets or sets the keys by id: each a secret of at least <see cref="MinimumKeyLength"/>
        /// random bytes, in base64, which belongs in a key vault or the environment and not in a
        /// settings file. An id is positive and is never given to another key.
        /// </summary>
        public Dictionary<int, string> Keys { get; set; } = [];

        /// <summary>Checks the keys. A message names a key by its id and never shows one.</summary>
        /// <exception cref="InvalidOperationException">An id is not positive, a key is not base64 or is too short, or the active id is not among the keys.</exception>
        public void Validate()
        {
            foreach (var (id, key) in Keys)
            {
                if (id < 1)
                {
                    throw new InvalidOperationException($"{SectionName}:{nameof(MasterKey)}:{nameof(Keys)} has the id {id}; an id is 1 or more.");
                }

                var bytes = new byte[string.IsNullOrEmpty(key) ? 0 : key.Length];
                if (string.IsNullOrEmpty(key) || !Convert.TryFromBase64String(key, bytes, out var length))
                {
                    throw new InvalidOperationException($"{SectionName}:{nameof(MasterKey)}:{nameof(Keys)}:{id} is not base64.");
                }

                System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
                if (length < MinimumKeyLength)
                {
                    throw new InvalidOperationException($"{SectionName}:{nameof(MasterKey)}:{nameof(Keys)}:{id} is {length} bytes; a key is at least {MinimumKeyLength}.");
                }
            }

            if (Keys.Count > 0 && !Keys.ContainsKey(ActiveId))
            {
                throw new InvalidOperationException($"{SectionName}:{nameof(MasterKey)}:{nameof(ActiveId)} is {ActiveId}, which is not one of the keys in {nameof(Keys)}.");
            }
        }
    }
}
