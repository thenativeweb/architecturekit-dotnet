using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;

namespace ArchitectureKit.Testing;

/// <summary>
/// An EventSourcingDB in a container, for the tests that need a real database.
/// </summary>
/// <remarks>
/// <para>
/// A test gets either the database that all tests of the process share, from
/// <see cref="GetSharedAsync"/>, or one of its own, from <see cref="StartIsolatedAsync"/>. Most
/// tests do with the shared one, which starts once rather than for every test, as long as each
/// test writes to subjects of its own, for example with a random ID in them, and reads only from
/// those. A test that reads more than that, such as from the subject <c>/</c> with all subjects
/// below it, needs a database of its own.
/// </para>
/// <para>
/// The container runs the image <c>thenativeweb/eventsourcingdb</c> with the tag that the
/// environment variable <c>EVENTSOURCINGDB_IMAGE_TAG</c> names, such as <c>preview</c>, as for the
/// tests of the client of EventSourcingDB, or <c>latest</c> without it. Docker pulls the image only
/// if it is missing. The database runs without a signing key, so its events carry no signature.
/// </para>
/// <para>
/// Testcontainers removes every container once the process ends, however it ends, with its
/// reaper Ryuk, which runs in a container of its own. It is configured through the environment
/// variables of Testcontainers. With Ryuk turned off, as by <c>TESTCONTAINERS_RYUK_DISABLED</c>,
/// the shared container keeps running after the tests, until it is removed otherwise.
/// </para>
/// </remarks>
public sealed class TestDatabase : IAsyncDisposable
{
    private const string ImageTagVariable = "EVENTSOURCINGDB_IMAGE_TAG";

    private static readonly StartedOnce<TestDatabase> _shared = new(() => StartAsync(StartContainerAsync, isShared: true, CancellationToken.None));

    private readonly Container _container;

    private readonly bool _isShared;

    private readonly IClient _client;

    private TestDatabase(Container container, bool isShared)
    {
        _container = container;
        _isShared = isShared;
        _client = container.GetClient();
        BaseUrl = container.GetBaseUrl();
        ApiToken = container.GetApiToken();
    }

    /// <summary>
    /// Gets the address of the database, which a client needs together with the
    /// <see cref="ApiToken"/>, for a test that connects by itself, such as one that starts a whole
    /// application.
    /// </summary>
    public Uri BaseUrl { get; }

    /// <summary>
    /// Gets the API token of the database.
    /// </summary>
    public string ApiToken { get; }

    /// <summary>
    /// Returns the database that all tests of the process share. The first test that asks for it
    /// starts it, and the others wait for that. It starts once per process, even if the test that
    /// started it stops waiting, and keeps running until the process ends.
    /// </summary>
    /// <param name="cancellationToken">A token to stop waiting with, which does not stop the start.</param>
    /// <returns>The shared database.</returns>
    /// <exception cref="InvalidOperationException">The database could not be started, for example since Docker is not running. A failed start is not tried again, so every test that asks for the database later fails with the same exception.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled before the database had started.</exception>
    public static Task<TestDatabase> GetSharedAsync(CancellationToken cancellationToken = default) => _shared.GetAsync(cancellationToken);

    /// <summary>
    /// Starts a database for the test alone, in a container of its own, which stops once the
    /// database is disposed of, for example with <c>await using</c>. It takes a moment, so use it
    /// only where the shared one would not do.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel starting with.</param>
    /// <returns>The database of the test.</returns>
    /// <exception cref="InvalidOperationException">The database could not be started, for example since Docker is not running.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static Task<TestDatabase> StartIsolatedAsync(CancellationToken cancellationToken = default) => StartAsync(StartContainerAsync, isShared: false, cancellationToken);

    /// <summary>
    /// Returns a store on the shared database, which is <see cref="GetSharedAsync"/> followed by
    /// <see cref="GetStoreAsync"/>.
    /// </summary>
    /// <param name="source">The source of the events the store writes.</param>
    /// <param name="schemas">The schemas to register before the store is handed out.</param>
    /// <param name="options">The options of the store, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">A token to cancel with.</param>
    /// <returns>The store.</returns>
    /// <inheritdoc cref="GetStoreAsync" path="/exception"/>
    /// <exception cref="InvalidOperationException">The shared database could not be started.</exception>
    public static async Task<Store> GetSharedStoreAsync(
        string source,
        IEnumerable<EventSchema> schemas,
        StoreOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        // The arguments are checked before the database is asked for, so that a mistake in a test
        // shows without starting a database.
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(schemas);

        var database = await GetSharedAsync(cancellationToken).ConfigureAwait(false);

        return await database.GetStoreAsync(source, schemas, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns a client of the database, for a test that reads or writes events past the store,
    /// such as one that writes an event no command would.
    /// </summary>
    /// <returns>The client.</returns>
    public IClient GetClient() => _client;

    /// <summary>
    /// Returns a store on the database that writes events with the given source and has the given
    /// options, and registers the given schemas first (see <see cref="Store.RegisterSchemasAsync"/>).
    /// </summary>
    /// <param name="source">The source of the events the store writes.</param>
    /// <param name="schemas">The schemas to register before the store is handed out.</param>
    /// <param name="options">The options of the store, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">A token to cancel registering with.</param>
    /// <returns>The store.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="schemas"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> contradict each other, or hold a key that is not an Ed25519 public key in the PKIX format.</exception>
    /// <exception cref="PermanentException">A schema cannot be registered, for example since the database refuses it.</exception>
    /// <exception cref="TransientException">Registering a schema failed for now, and may succeed later.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<Store> GetStoreAsync(
        string source,
        IEnumerable<EventSchema> schemas,
        StoreOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(schemas);

        var store = new Store(_client, source, options);
        await store.RegisterSchemasAsync(schemas, cancellationToken).ConfigureAwait(false);

        return store;
    }

    /// <summary>
    /// Stops a database that <see cref="StartIsolatedAsync"/> started. It does nothing for the shared
    /// database, which the other tests still use, and which stops once the process ends.
    /// </summary>
    /// <returns>A task that completes once the database has stopped.</returns>
    /// <exception cref="InvalidOperationException">The database could not be stopped.</exception>
    public async ValueTask DisposeAsync()
    {
        if (_isShared)
        {
            return;
        }

        await StopAsync(_container.StopAsync).ConfigureAwait(false);
    }

    // Starts a database with the given function, which the tests replace to make starting fail
    // without Docker. A canceled token ends starting as it is, every other failure says which
    // database could not be started.
    internal static async Task<TestDatabase> StartAsync(Func<CancellationToken, Task<Container>> startContainer, bool isShared, CancellationToken cancellationToken)
    {
        Container container;
        try
        {
            container = await startContainer(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var database = isShared ? "the shared database" : "a database";

            throw new InvalidOperationException($"Starting {database} failed: {exception.Message}", exception);
        }

        return new TestDatabase(container, isShared);
    }

    // Stops a database with the given function, which the tests replace to make stopping fail
    // without Docker, as for StartAsync. Every failure says that the database could not be stopped.
    internal static async Task StopAsync(Func<CancellationToken, Task> stopContainer)
    {
        try
        {
            await stopContainer(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException($"Stopping the database failed: {exception.Message}", exception);
        }
    }

    // Returns the tag of the image the container runs, as the environment names it, or null, which
    // leaves the tag that the client of EventSourcingDB starts, latest.
    internal static string? ImageTagOf(string? variable) => string.IsNullOrWhiteSpace(variable) ? null : variable;

    private static async Task<Container> StartContainerAsync(CancellationToken cancellationToken)
    {
        var container = new Container();
        if (ImageTagOf(Environment.GetEnvironmentVariable(ImageTagVariable)) is { } imageTag)
        {
            container = container.WithImageTag(imageTag);
        }

        await container.StartAsync(cancellationToken).ConfigureAwait(false);

        return container;
    }
}
