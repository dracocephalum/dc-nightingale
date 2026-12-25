namespace Dracocephalum.Nightingale.Server.Subscriptions;

/// <summary>
/// A subscription running in this instance, under its lease, for as long as it has consumers here: the
/// runtime that delivers, and the keeper that renews the lease, redelivers what timed out and
/// writes how the subscription stands. The keeper outlives any one consumer's call; when it fails, the
/// lease lost to another instance, every consumer's call ends with the cause.
/// </summary>
internal sealed class PersistentSubscriptionHost : IAsyncDisposable
{
    private readonly CancellationTokenSource _stopping = new();

    /// <summary>Initializes a new instance of the <see cref="PersistentSubscriptionHost"/> class and starts the keeper.</summary>
    /// <param name="definition">The subscription as read from the store.</param>
    /// <param name="runtime">The running subscription.</param>
    /// <param name="keeper">The keeper's loop, which runs until stopped and throws when the subscription can no longer be kept.</param>
    public PersistentSubscriptionHost(PersistentSubscriptionDefinition definition, PersistentSubscriptionRuntime runtime, Func<PersistentSubscriptionRuntime, CancellationToken, Task> keeper)
    {
        ArgumentNullException.ThrowIfNull(keeper);
        Definition = definition;
        Runtime = runtime;
        Keeping = Task.Run(() => KeepAsync(keeper));
    }

    /// <summary>Gets the subscription as read from the store when it was started.</summary>
    public PersistentSubscriptionDefinition Definition { get; }

    /// <summary>Gets the running subscription.</summary>
    public PersistentSubscriptionRuntime Runtime { get; }

    /// <summary>Gets the keeper: faulted, with the cause, when the subscription can no longer be kept here.</summary>
    public Task Keeping { get; }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        try
        {
            await Keeping.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Stopping is the point; a keeper's failure already ended every consumer's call.
        }

        await Runtime.DisposeAsync().ConfigureAwait(false);
        _stopping.Dispose();
    }

    private async Task KeepAsync(Func<PersistentSubscriptionRuntime, CancellationToken, Task> keeper)
    {
        try
        {
            await keeper(Runtime, _stopping.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // Stopped.
        }
        catch (Exception cause)
        {
            Runtime.Fail(cause);
            throw;
        }
    }
}
