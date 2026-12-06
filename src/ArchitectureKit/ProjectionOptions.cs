namespace ArchitectureKit;

/// <summary>
/// The options of a projection that the store runs (see <see cref="Store.StartProjection"/>).
/// </summary>
public sealed record ProjectionOptions
{
    /// <summary>
    /// Gets the name of the projection, by which the run (see <see cref="ProjectionRun.Name"/>), the
    /// observer of reconnects (see <see cref="StoreOptions.ReconnectObserver"/>), and the log tell
    /// it apart. Defaults to <see langword="null"/>, which tells it apart by the subject it reads.
    /// </summary>
    public string? Name { get; init; }
}
