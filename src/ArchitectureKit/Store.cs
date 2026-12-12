using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DatabasePrecondition = EventSourcingDb.Types.Precondition;

namespace ArchitectureKit;

/// <summary>
/// Reads from and writes to EventSourcingDB.
/// </summary>
/// <remarks>
/// The store checks the hash of every event it reads, before any upcaster or rule sees it, and an
/// event whose hash does not match its content makes reading fail with an
/// <see cref="UnverifiedException"/>. To check signatures as well, or to turn this off, see
/// <see cref="StoreOptions"/>.
/// </remarks>
public sealed class Store
{
    // What every Ed25519 public key in the PKIX format starts with: the structure of the key and
    // the identifier of the algorithm, 1.3.101.112. DER encodes it in exactly one way, so a key
    // that starts with it and has the length of one is one.
    private static readonly byte[] Ed25519PkixPrefix = [0x30, 0x2a, 0x30, 0x05, 0x06, 0x03, 0x2b, 0x65, 0x70, 0x03, 0x21, 0x00];

    private const int Ed25519KeyLength = 32;

    // Read options are immutable, so a read without options can share one instance of the defaults.
    private static readonly ReadOptions DefaultReadOptions = new();

    // What a projection that is transactional as well is refused with, by the methods that catch
    // up with or start a projection of another kind (see Projection.RefuseTransactional).
    private const string CatchingUpLikeThis = "catching up with it like this";

    private const string InsteadCatchUpTransactionally = "use CatchUpTransactionalProjectionAsync instead";

    private const string StartingLikeThis = "starting it like this";

    private const string InsteadStartTransactionally = "use StartTransactionalProjection instead";

    // Returns the client for a request. A store that the container creates gets a client from the
    // container for every request, since the clients of AddEventSourcingDb are typed HttpClients,
    // which must not be held on to, so that the handlers below them can be renewed.
    private readonly Func<IClient> _getClient;

    private readonly string _source;

    private readonly int _conflictRetries;

    // The cache of states, which is null for a store without one.
    private readonly StateCache? _states;

    private readonly bool _isHashVerificationEnabled;

    private readonly byte[]? _signatureVerificationKey;

    private readonly TimeSpan _initialReconnectDelay;

    private readonly TimeSpan _maxReconnectDelay;

    private readonly Action<Reconnect>? _reconnectObserver;

    private readonly ILogger _logger;

    /// <summary>
    /// Creates a store that reads with the given client, and writes events with the given source.
    /// </summary>
    /// <param name="client">The client to read and write with.</param>
    /// <param name="source">The source of the events the store writes.</param>
    /// <param name="options">The options of the store, or <see langword="null"/> for the defaults.</param>
    /// <param name="logger">The logger the store logs with, such as when a projection reads again, or <see langword="null"/> to log nothing.</param>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> or <paramref name="source"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> contradict each other, or hold a key that is not an Ed25519 public key in the PKIX format.</exception>
    /// <exception cref="NotSupportedException">The application runs with Native AOT, or with reflection turned off for System.Text.Json, as a trimmed application does, which the kit does not support.</exception>
    public Store(IClient client, string source, StoreOptions? options = null, ILogger<Store>? logger = null)
        : this(GetClientOf(client), source, options, logger, RuntimeFeature.IsDynamicCodeSupported, JsonSerializer.IsReflectionEnabledByDefault)
    {
    }

    internal Store(Func<IClient> getClient, string source, StoreOptions? options, ILogger? logger, bool isDynamicCodeSupported, bool isReflectionEnabledByDefault)
    {
        UnsupportedRuntime.ThrowIfUnsupported(isDynamicCodeSupported, isReflectionEnabledByDefault);

        ArgumentNullException.ThrowIfNull(source);

        options ??= new StoreOptions();

        if (ProblemWith(options) is { } problem)
        {
            throw new ArgumentException(problem, nameof(options));
        }

        _getClient = getClient;
        _source = source;
        _conflictRetries = options.ConflictRetries;
        _states = options.MaxCachedSubjects > 0 ? new StateCache(options.MaxCachedSubjects) : null;
        _isHashVerificationEnabled = options.IsHashVerificationEnabled;

        // The store keeps a key of its own, so that changing the array it was given changes nothing
        // about a store in use, as for every other option.
        _signatureVerificationKey = options.SignatureVerificationKey?.Clone() as byte[];

        _initialReconnectDelay = options.InitialReconnectDelay;
        _maxReconnectDelay = options.MaxReconnectDelay;
        _reconnectObserver = options.ReconnectObserver;
        _logger = logger ?? NullLogger.Instance;
    }

    // The clock the runs of projections measure their time with and wait by, which a test replaces
    // to control the time.
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    // Tells what is wrong with the options, or null if nothing is. The constructor refuses such
    // options, and so does the validation of the options of AddArchitectureKit, with the same
    // message, so that a mistake reads the same, however the store is created.
    internal static string? ProblemWith(StoreOptions options)
    {
        if (options.MaxCachedSubjects < 0)
        {
            return $"The option {nameof(StoreOptions.MaxCachedSubjects)} needs a number of subjects that is not negative, not {options.MaxCachedSubjects}.";
        }

        if (options.ConflictRetries < 0)
        {
            return $"The option {nameof(StoreOptions.ConflictRetries)} needs a number of retries that is not negative, not {options.ConflictRetries}.";
        }

        if (options.SignatureVerificationKey is { } key && !IsEd25519PublicKeyInPkixFormat(key))
        {
            return $"The option {nameof(StoreOptions.SignatureVerificationKey)} needs an Ed25519 public key in the PKIX format.";
        }

        // The initial delay is checked first, since a maximum delay below one that is not positive
        // either may be right once the initial delay is fixed.
        if (options.InitialReconnectDelay <= TimeSpan.Zero)
        {
            return $"The option {nameof(StoreOptions.InitialReconnectDelay)} needs a delay that is positive, not {options.InitialReconnectDelay}.";
        }

        if (options.MaxReconnectDelay < options.InitialReconnectDelay)
        {
            return $"The option {nameof(StoreOptions.MaxReconnectDelay)} needs a delay that is not below the one of the option {nameof(StoreOptions.InitialReconnectDelay)}, {options.InitialReconnectDelay}, not {options.MaxReconnectDelay}.";
        }

        // The initial delay is not above the maximum delay by now, so it needs no check of its own.
        // A maximum delay longer than .NET waits for would end a run once its delay has grown to
        // it, so the store refuses it right away.
        if (options.MaxReconnectDelay > Waiting.Longest)
        {
            return $"The option {nameof(StoreOptions.MaxReconnectDelay)} needs a delay of at most {Waiting.Longest}, not {options.MaxReconnectDelay}.";
        }

        if (options.SignatureVerificationKey is not null && !options.IsHashVerificationEnabled)
        {
            return $"The option {nameof(StoreOptions.IsHashVerificationEnabled)} cannot be turned off while the option {nameof(StoreOptions.SignatureVerificationKey)} is set, since checking a signature includes checking the hash.";
        }

        return null;
    }

    // Checks the client before the constructor chain goes on, so that a missing client is reported
    // as the argument it is, rather than on the first request.
    private static Func<IClient> GetClientOf(IClient client)
    {
        ArgumentNullException.ThrowIfNull(client);

        return () => client;
    }

    /// <summary>
    /// Reads the state of a subject exactly the way a command reads it before it is decided on. Use
    /// it for a query that needs the state of a single subject, rather than a view across many.
    /// </summary>
    /// <remarks>
    /// Only the events of the subject itself are read, not those of the subjects below it. If the
    /// read is canceled before the state is read completely, it fails with an
    /// <see cref="OperationCanceledException"/> rather than handing out part of the state.
    /// </remarks>
    /// <typeparam name="TState">The type of the state.</typeparam>
    /// <param name="state">The state to read.</param>
    /// <param name="subject">The subject to read the state of.</param>
    /// <param name="cancellationToken">The token to cancel the read with.</param>
    /// <returns>The state of the subject.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> or <paramref name="subject"/> is null.</exception>
    /// <exception cref="TransientException">Reading failed for now, and may succeed later.</exception>
    /// <exception cref="PermanentException">Reading failed, and will fail again, for example because an event has no rule.</exception>
    /// <exception cref="UnverifiedException">An event failed its verification.</exception>
    /// <exception cref="OperationCanceledException">The read was canceled.</exception>
    public Task<TState> LoadAsync<TState>(State<TState> state, string subject, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(subject);

        return LoadCoreAsync(state, subject, cancellationToken);
    }

    /// <summary>
    /// Reads events as they are stored, for a read that neither a state nor a projection fits,
    /// such as one page of a long stream, the events up to a certain one, or a single event.
    /// Without options, it reads every event of the subjects, oldest first.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every event is verified before it is handed out, as for <see cref="LoadAsync"/>. No
    /// upcaster or rule runs, so the events come as they are stored.
    /// </para>
    /// <para>
    /// Whatever can be told without the database is checked when the method is called, as
    /// <see cref="ReadOptions.Check"/> does, so that a read that would be refused throws at once.
    /// The database is asked only once the events are enumerated, and every enumeration reads
    /// anew. Stopping the enumeration stops reading. A read that is canceled before it has handed
    /// out every event fails with an <see cref="OperationCanceledException"/>, rather than ending as
    /// if it were complete.
    /// </para>
    /// </remarks>
    /// <param name="subjects">The subjects to read.</param>
    /// <param name="options">The options of the read, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">The token to cancel the read with.</param>
    /// <returns>The events.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subjects"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> contradict each other.</exception>
    /// <exception cref="NotARevisionException">The ID of a bound is not a revision.</exception>
    /// <exception cref="EmptyRangeException">The bounds leave no room for an event.</exception>
    /// <exception cref="TransientException">Reading failed for now, and may succeed later. Thrown while enumerating.</exception>
    /// <exception cref="PermanentException">Reading failed, and will fail again, for example because the database refuses the read. Thrown while enumerating.</exception>
    /// <exception cref="UnverifiedException">An event failed its verification. Thrown while enumerating.</exception>
    /// <exception cref="OperationCanceledException">The read was canceled. Thrown while enumerating.</exception>
    public IAsyncEnumerable<Event> ReadAsync(Subjects subjects, ReadOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);

        options ??= DefaultReadOptions;
        options.Check();

        return ReadCoreAsync(subjects, options, cancellationToken);
    }

    /// <summary>
    /// Applies every event of the subjects that is stored, and returns, rather than following the
    /// events that are written afterwards, such as to build a read model once for a batch job or a
    /// test. The projection keeps no checkpoint, so it applies every event from the first one on.
    /// </summary>
    /// <remarks>
    /// Every event is verified before it is applied. A failure of applying an event comes as a
    /// <see cref="ProjectionFailedException"/> that names the event, with the failure as its inner
    /// exception, which keeps its category. Once catching up is canceled, it comes as an
    /// <see cref="OperationCanceledException"/> instead, with the
    /// <see cref="ProjectionFailedException"/> as its inner exception, whatever the projection made
    /// of the cancellation.
    /// </remarks>
    /// <param name="subjects">The subjects whose events to apply.</param>
    /// <param name="projection">The projection.</param>
    /// <param name="cancellationToken">The token to cancel catching up with, which the projection is handed as well.</param>
    /// <returns>A task that completes once every event is applied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subjects"/> or <paramref name="projection"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="projection"/> is transactional as well, so catch up with it with <see cref="CatchUpTransactionalProjectionAsync"/>.</exception>
    /// <exception cref="ProjectionFailedException">The projection failed to apply an event.</exception>
    /// <exception cref="TransientException">Reading failed for now, and may succeed later.</exception>
    /// <exception cref="PermanentException">Reading failed, and will fail again.</exception>
    /// <exception cref="UnverifiedException">An event failed its verification.</exception>
    /// <exception cref="OperationCanceledException">Catching up was canceled, so that the read model is only partly built.</exception>
    public Task CatchUpProjectionAsync(Subjects subjects, IProjection projection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(projection);
        Projection.RefuseTransactional(projection, CatchingUpLikeThis, InsteadCatchUpTransactionally);

        // A projection that is rebuilt commits nothing, so the size of its batches makes no
        // difference.
        return CatchUpOnceAsync(subjects, new RebuildWriter(projection), () => 1, cancellationToken);
    }

    /// <summary>
    /// Applies every event of the subjects that is stored after the checkpoint of the projection,
    /// and saves the checkpoint once per batch (see <see cref="IResumableProjection.CatchUpBatchSize"/>),
    /// and returns, rather than following the events that are written afterwards.
    /// </summary>
    /// <remarks>
    /// Every event is verified before it is applied. A failure of applying an event comes as a
    /// <see cref="ProjectionFailedException"/> that names the event, with the failure as its inner
    /// exception, which keeps its category. A failure of reading or saving the checkpoint comes
    /// unchanged. Once catching up is canceled, either comes as an
    /// <see cref="OperationCanceledException"/> instead, with the
    /// <see cref="ProjectionFailedException"/> or the failure of the checkpoint as its inner
    /// exception, whatever the projection made of the cancellation.
    /// </remarks>
    /// <param name="subjects">The subjects whose events to apply.</param>
    /// <param name="projection">The projection.</param>
    /// <param name="cancellationToken">The token to cancel catching up with, which the projection is handed as well.</param>
    /// <returns>A task that completes once every event is applied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subjects"/> or <paramref name="projection"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="projection"/> is transactional as well, so catch up with it with <see cref="CatchUpTransactionalProjectionAsync"/>.</exception>
    /// <exception cref="ProjectionFailedException">The projection failed to apply an event.</exception>
    /// <exception cref="TransientException">Reading failed for now, and may succeed later.</exception>
    /// <exception cref="PermanentException">Reading failed, and will fail again, or the checkpoint is not a revision.</exception>
    /// <exception cref="UnverifiedException">An event failed its verification.</exception>
    /// <exception cref="OperationCanceledException">Catching up was canceled, so that the read model is only partly built.</exception>
    public Task CatchUpResumableProjectionAsync(Subjects subjects, IResumableProjection projection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(projection);
        Projection.RefuseTransactional(projection, CatchingUpLikeThis, InsteadCatchUpTransactionally);

        return CatchUpOnceAsync(subjects, new ResumableWriter(projection), () => projection.CatchUpBatchSize, cancellationToken);
    }

    /// <summary>
    /// Applies every event of the subjects that is stored after the checkpoint of the projection,
    /// in one transaction per batch (see <see cref="ITransactionalProjection.CatchUpBatchSize"/>),
    /// and returns, rather than following the events that are written afterwards.
    /// </summary>
    /// <remarks>
    /// Every event is verified before it is applied. A batch is rolled back if reading breaks
    /// off, an event fails its verification, the projection fails to apply an event, or catching
    /// up is canceled. A failure of applying an event, or of rolling back, comes as a
    /// <see cref="ProjectionFailedException"/>, with the failure as its inner exception, which
    /// keeps its category. A failure of reading the checkpoint, of beginning a transaction, or of
    /// committing one comes unchanged. Once catching up is canceled, any of them comes as an
    /// <see cref="OperationCanceledException"/> instead, with the
    /// <see cref="ProjectionFailedException"/> or the failure itself as its inner exception,
    /// whatever the projection made of the cancellation, unless rolling back failed as well.
    /// </remarks>
    /// <param name="subjects">The subjects whose events to apply.</param>
    /// <param name="projection">The projection.</param>
    /// <param name="cancellationToken">The token to cancel catching up with, which the projection is handed as well.</param>
    /// <returns>A task that completes once every event is applied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subjects"/> or <paramref name="projection"/> is null.</exception>
    /// <exception cref="ProjectionFailedException">The projection failed to apply an event, or to roll back.</exception>
    /// <exception cref="TransientException">Reading failed for now, and may succeed later.</exception>
    /// <exception cref="PermanentException">Reading failed, and will fail again, or the checkpoint is not a revision.</exception>
    /// <exception cref="UnverifiedException">An event failed its verification.</exception>
    /// <exception cref="OperationCanceledException">Catching up was canceled, so that the read model is only partly built.</exception>
    public Task CatchUpTransactionalProjectionAsync(Subjects subjects, ITransactionalProjection projection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(projection);

        return CatchUpOnceAsync(subjects, new TransactionalWriter(projection), () => projection.CatchUpBatchSize, cancellationToken);
    }

    /// <summary>
    /// Runs the projection in the background: it applies every event of the subjects that is
    /// stored, and then follows the events that are written afterwards, until the token is
    /// canceled or it fails in a way that trying again will not fix. The projection keeps no
    /// checkpoint, so it applies every event from the first one on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every event is verified before it is applied. A failure of applying an event is a
    /// <see cref="ProjectionFailedException"/> that names the event, with the failure as its inner
    /// exception, which keeps its category.
    /// </para>
    /// <para>
    /// The run tells when the projection has caught up, when it has ended, and where it stands
    /// (see <see cref="ProjectionRun"/>). Without a token, it runs until the process ends.
    /// </para>
    /// </remarks>
    /// <param name="subjects">The subjects whose events to apply.</param>
    /// <param name="projection">The projection.</param>
    /// <param name="options">The options of the projection, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">The token to stop the projection with, which the projection is handed as well.</param>
    /// <returns>The run of the projection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subjects"/> or <paramref name="projection"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="projection"/> is transactional as well, so start it with <see cref="StartTransactionalProjection"/>, or <paramref name="options"/> hold a name that is empty.</exception>
    public ProjectionRun StartProjection(Subjects subjects, IProjection projection, ProjectionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(projection);
        Projection.RefuseTransactional(projection, StartingLikeThis, InsteadStartTransactionally);

        return Start(subjects, new RebuildWriter(projection), () => 1, options, cancellationToken);
    }

    /// <summary>
    /// Runs the projection in the background, as <see cref="StartProjection"/> does, but from its
    /// checkpoint on: while it catches up, it saves the checkpoint once per batch (see
    /// <see cref="IResumableProjection.CatchUpBatchSize"/>), and once it follows the events that
    /// are written, it saves the checkpoint for every event, since a batch would only be saved once
    /// the next events arrive, which may take long.
    /// </summary>
    /// <remarks>
    /// Every event is verified before it is applied. A failure of applying an event is a
    /// <see cref="ProjectionFailedException"/> that names the event, with the failure as its inner
    /// exception, which keeps its category. A failure of reading or saving the checkpoint comes
    /// unchanged.
    /// </remarks>
    /// <param name="subjects">The subjects whose events to apply.</param>
    /// <param name="projection">The projection.</param>
    /// <param name="options">The options of the projection, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">The token to stop the projection with, which the projection is handed as well.</param>
    /// <returns>The run of the projection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subjects"/> or <paramref name="projection"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="projection"/> is transactional as well, so start it with <see cref="StartTransactionalProjection"/>, or <paramref name="options"/> hold a name that is empty.</exception>
    public ProjectionRun StartResumableProjection(Subjects subjects, IResumableProjection projection, ProjectionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(projection);
        Projection.RefuseTransactional(projection, StartingLikeThis, InsteadStartTransactionally);

        return Start(subjects, new ResumableWriter(projection), () => projection.CatchUpBatchSize, options, cancellationToken);
    }

    /// <summary>
    /// Runs the projection in the background, as <see cref="StartProjection"/> does, but from its
    /// checkpoint on: while it catches up, it applies the events in one transaction per batch (see
    /// <see cref="ITransactionalProjection.CatchUpBatchSize"/>), and once it follows the events
    /// that are written, in one transaction per event, since a batch would only be committed once
    /// the next events arrive, which may take long.
    /// </summary>
    /// <remarks>
    /// Every event is verified before it is applied. A batch is rolled back if reading breaks
    /// off, an event fails its verification, the projection fails to apply an event, or the
    /// projection is stopped. A failure of applying an event, or of rolling back, is a
    /// <see cref="ProjectionFailedException"/>, with the failure as its inner exception, which
    /// keeps its category. A failure of reading the checkpoint, of beginning a transaction, or of
    /// committing one comes unchanged.
    /// </remarks>
    /// <param name="subjects">The subjects whose events to apply.</param>
    /// <param name="projection">The projection.</param>
    /// <param name="options">The options of the projection, or <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">The token to stop the projection with, which the projection is handed as well.</param>
    /// <returns>The run of the projection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subjects"/> or <paramref name="projection"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> hold a name that is empty.</exception>
    public ProjectionRun StartTransactionalProjection(Subjects subjects, ITransactionalProjection projection, ProjectionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(projection);

        return Start(subjects, new TransactionalWriter(projection), () => projection.CatchUpBatchSize, options, cancellationToken);
    }

    /// <summary>
    /// Reads the state of the subject of a command, lets the decider decide on it, and writes the
    /// events it decides on, under the preconditions of the command.
    /// </summary>
    /// <remarks>
    /// <para>
    /// All preconditions come from the command, which declares at least one, or
    /// <see cref="Precondition.Unconditionally"/> to write without any. <see cref="Precondition.OnStateRead"/>
    /// is filled in with the last event that was read, so that the events are only written if the
    /// state they were decided on still holds. A precondition that does not hold is reported as a
    /// <see cref="ConflictException"/>, and the caller decides what to do about it.
    /// </para>
    /// <para>
    /// An exception of the decider, such as a <see cref="DomainException"/>, passes unchanged, and
    /// nothing is written. Nor is anything written if the decider returns an event that is null, an
    /// event that the state of the decider has no rule for, since the state could not read the
    /// subject any more, or an event whose data cannot be written as JSON. The store checks all
    /// events in this order, and fails with a <see cref="PermanentException"/>.
    /// </para>
    /// <para>
    /// If the token is canceled before the write begins, nothing is written, also if it is canceled
    /// while the decider decides. Once the write has begun, the token no longer stops it: the write is
    /// finished, and its result counts, since its events may be stored whatever the caller does.
    /// </para>
    /// </remarks>
    /// <typeparam name="TCommand">The type of the command.</typeparam>
    /// <typeparam name="TState">The type of the state the command is decided on.</typeparam>
    /// <param name="decider">The decider that decides on the command.</param>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">The token to cancel with, until the write begins.</param>
    /// <returns>The events as the database stored them, or none if the decider decided on none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="decider"/> or <paramref name="command"/> is null.</exception>
    /// <exception cref="ConflictException">A precondition did not hold.</exception>
    /// <exception cref="TransientException">Reading or writing failed for now, and may succeed later.</exception>
    /// <exception cref="PermanentException">Reading or writing failed, and will fail again.</exception>
    /// <exception cref="OutcomeUnknownException">The write failed in a way that leaves open whether its events were stored.</exception>
    /// <exception cref="NotARevisionException">An ID of <see cref="Precondition.OnEventId"/> is not a revision.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled before the write began.</exception>
    public Task<IReadOnlyList<Event>> ExecuteAsync<TCommand, TState>(Decider<TCommand, TState> decider, TCommand command, CancellationToken cancellationToken = default)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(decider);
        ArgumentNullException.ThrowIfNull(command);

        return ExecuteCoreAsync(decider, command, cancellationToken);
    }

    /// <summary>
    /// Writes events to one or several subjects at once, so that either all of them are written or
    /// none, under the given preconditions. Use it for what is not a decision on the state of a
    /// single subject, such as a result derived from many of them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The events are written with the source of the store, and a failure is reported as with
    /// <see cref="ExecuteAsync"/>. A write is never tried again on a conflict, since there is nothing
    /// to decide.
    /// </para>
    /// <para>
    /// Like a command, a write declares at least one precondition, or
    /// <see cref="Precondition.Unconditionally"/> to write without any. <see cref="Precondition.OnStateRead"/>
    /// has nothing to guard, since a write reads no state. That, an event without a subject or one
    /// that is null, an event whose data cannot be written as JSON, and the other mistakes that
    /// <see cref="Precondition.Check"/> refuses make the write fail with a
    /// <see cref="PermanentException"/>, without writing anything. Writing no events writes nothing,
    /// but the preconditions are checked first.
    /// </para>
    /// <para>
    /// A write knows no state, so unlike <see cref="ExecuteAsync"/>, it does not refuse an event that
    /// a state reading its subject has no rule for. Every state that reads one of the subjects needs a
    /// rule for each event type written to it.
    /// </para>
    /// </remarks>
    /// <param name="events">The events, each with the subject it is written to.</param>
    /// <param name="preconditions">The preconditions of the write.</param>
    /// <param name="cancellationToken">The token to cancel with, until the write begins.</param>
    /// <returns>The events as the database stored them.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="events"/> or <paramref name="preconditions"/> is null.</exception>
    /// <exception cref="ConflictException">A precondition did not hold.</exception>
    /// <exception cref="TransientException">Writing failed for now, and may succeed later.</exception>
    /// <exception cref="PermanentException">The write cannot be honored, or writing failed, and will fail again.</exception>
    /// <exception cref="OutcomeUnknownException">The write failed in a way that leaves open whether its events were stored.</exception>
    /// <exception cref="NotARevisionException">An ID of <see cref="Precondition.OnEventId"/> is not a revision.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled before the write began.</exception>
    public Task<IReadOnlyList<Event>> WriteAsync(IEnumerable<EventOn> events, IEnumerable<Precondition> preconditions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(preconditions);

        return WriteEventsAsync(events, preconditions, cancellationToken);
    }

    /// <summary>
    /// Registers the schemas of events with the database. It is meant to be called on every start:
    /// for an event type the database knows already, it checks that the registered schema is the
    /// given one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A registered schema cannot change. If it differs from the given one, or if the database
    /// refuses the given one, for example because stored events of the type do not match it, the
    /// registration fails with a <see cref="PermanentException"/>. To change the shape of an event,
    /// introduce a new event type and an upcaster instead. Schemas are compared as JSON, in which the
    /// order of the properties of an object does not matter, so an event type that is given more
    /// than once with the same schema is registered once.
    /// </para>
    /// <para>
    /// If the token is canceled, the registration fails with an <see cref="OperationCanceledException"/>.
    /// A schema whose registration has begun is registered nonetheless, since the token no longer
    /// stops it, but none begins once the token is canceled.
    /// </para>
    /// </remarks>
    /// <param name="schemas">The schemas to register, such as the ones of a state (see <see cref="State{TState}.Schemas"/>).</param>
    /// <param name="cancellationToken">The token to cancel with.</param>
    /// <returns>A task that completes once every schema is registered.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="schemas"/> is null.</exception>
    /// <exception cref="TransientException">Reading or registering failed for now, and may succeed later.</exception>
    /// <exception cref="PermanentException">A schema cannot be registered, or differs from the registered one.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled.</exception>
    public Task RegisterSchemasAsync(IEnumerable<EventSchema> schemas, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schemas);

        return RegisterSchemasCoreAsync(schemas, cancellationToken);
    }

    private static bool IsEd25519PublicKeyInPkixFormat(byte[] key) =>
        key.Length == Ed25519PkixPrefix.Length + Ed25519KeyLength && key.AsSpan().StartsWith(Ed25519PkixPrefix);

    // Moves to the next item of a read, and sorts a failure of the client into a category. Only
    // the client is guarded, so that a failure of a rule or an upcaster keeps what it is. Driving a
    // projection reads alike (see Projecting).
    internal static async Task<bool> MoveNextAsync<TItem>(IAsyncEnumerator<TItem> items, string doing, CancellationToken cancellationToken)
    {
        try
        {
            return await items.MoveNextAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            throw DatabaseFailures.ClassifyRead(exception, doing, cancellationToken);
        }
    }

    private async Task RegisterSchemasCoreAsync(IEnumerable<EventSchema> schemas, CancellationToken cancellationToken)
    {
        var given = CollectSchemas(schemas);
        var registered = await ReadRegisteredSchemasAsync(cancellationToken).ConfigureAwait(false);

        foreach (var (eventType, schema) in given)
        {
            if (!registered.TryGetValue(eventType, out var current))
            {
                var refusal = await RegisterSchemaAsync(eventType, schema, cancellationToken).ConfigureAwait(false);
                if (refusal is null)
                {
                    continue;
                }

                // Either another instance has registered the schema in the meantime, or the
                // database refused it, for example because stored events of the type do not match
                // it. Only the registered schemas tell the two apart.
                registered = await ReadRegisteredSchemasAsync(cancellationToken).ConfigureAwait(false);
                if (!registered.TryGetValue(eventType, out current))
                {
                    throw DatabaseFailures.SchemaRefused(eventType, refusal);
                }
            }

            if (!JsonElement.DeepEquals(schema, current))
            {
                throw new PermanentException(
                    $"The schema of the event type {Quoted.Of(eventType)} differs from the registered one, which cannot change; introduce a new event type and an upcaster instead.");
            }
        }
    }

    // Checks the given schemas, and leaves out event types that appear more than once with the same
    // schema. Each schema is turned into a JsonElement right away, which compares as JSON, and which
    // nothing changes afterwards, unlike the JsonObject of the caller.
    private static List<(string EventType, JsonElement Schema)> CollectSchemas(IEnumerable<EventSchema> schemas)
    {
        var collected = new List<(string EventType, JsonElement Schema)>();
        var seen = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        var index = 0;
        foreach (var schema in schemas)
        {
            if (schema is null)
            {
                throw new PermanentException($"The schema at index {index} is null.");
            }

            if (schema.EventType is null)
            {
                throw new PermanentException($"The schema at index {index} has no event type.");
            }

            if (schema.Schema is null)
            {
                throw new PermanentException($"The event type {Quoted.Of(schema.EventType)} has no schema.");
            }

            var element = JsonSerializer.SerializeToElement(schema.Schema);
            if (seen.TryGetValue(schema.EventType, out var earlier))
            {
                if (!JsonElement.DeepEquals(earlier, element))
                {
                    throw new PermanentException($"The event type {Quoted.Of(schema.EventType)} has two different schemas.");
                }
            }
            else
            {
                seen.Add(schema.EventType, element);
                collected.Add((schema.EventType, element));
            }

            index++;
        }

        return collected;
    }

    // Reads the schemas the database holds, by event type. It reads all event types to the end, and
    // deliberately does not ask for a single one: after reading a single event type that further
    // event types follow, EventSourcingDB 1.2.0 stops answering writes.
    private async Task<Dictionary<string, JsonElement>> ReadRegisteredSchemasAsync(CancellationToken cancellationToken)
    {
        const string doing = "reading the registered schemas";
        var registered = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        var eventTypes = _getClient().ReadEventTypesAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        await using (eventTypes.ConfigureAwait(false))
        {
            while (await MoveNextAsync(eventTypes, doing, cancellationToken).ConfigureAwait(false))
            {
                if (eventTypes.Current.Schema is { } schema)
                {
                    registered[eventTypes.Current.Type] = schema;
                }
            }
        }

        return registered;
    }

    // Registers the schema of an event type, and returns null once it is registered, or the refusal
    // of the database if it refused the schema in a way that only the registered schemas explain
    // (see DatabaseFailures.IsSchemaConflict). Any other failure is sorted into a category. The
    // client gets no token, so that a registration that has begun is finished: whether it
    // succeeded, only the answer tells. A failure that leaves its outcome open is sorted like any
    // other, since registering again checks what is registered.
    private async Task<Exception?> RegisterSchemaAsync(string eventType, JsonElement schema, CancellationToken cancellationToken)
    {
        var doing = $"registering the schema of the event type {Quoted.Of(eventType)}";

        if (cancellationToken.IsCancellationRequested)
        {
            throw DatabaseFailures.Canceled(doing, cancellationToken);
        }

        try
        {
            await _getClient().RegisterEventSchemaAsync(eventType, schema, CancellationToken.None).ConfigureAwait(false);

            return null;
        }
        catch (Exception exception) when (DatabaseFailures.IsSchemaConflict(exception))
        {
            return exception;
        }
        catch (Exception exception)
        {
            throw DatabaseFailures.Classify(exception, doing);
        }
    }

    private async Task<IReadOnlyList<Event>> ExecuteCoreAsync<TCommand, TState>(Decider<TCommand, TState> decider, TCommand command, CancellationToken cancellationToken)
        where TCommand : ICommand
    {
        var declared = Precondition.CheckedOf(command);
        var subject = CommandSubjects.Of(command);

        // Only a conflict on the state that was read can be resolved by reading it anew, so a
        // command that does not check it is never decided again (see StoreOptions.ConflictRetries).
        var retries = declared.Any(precondition => precondition.IsOnStateRead) ? _conflictRetries : 0;

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await ExecuteOnceAsync(decider, command, subject, declared, cancellationToken).ConfigureAwait(false);
            }
            catch (ConflictException conflict) when (attempt < retries && !cancellationToken.IsCancellationRequested && !IsOnAnotherPrecondition(conflict, declared))
            {
                // The state has moved on, so the command is decided again on the new state.
            }
        }
    }

    // Tells whether the database names a precondition other than OnStateRead as the one that did
    // not hold, which deciding again cannot change.
    private static bool IsOnAnotherPrecondition(ConflictException conflict, IReadOnlyList<Precondition> declared) =>
        Precondition.Violated(conflict, declared) is { IsOnStateRead: false };

    private async Task<IReadOnlyList<Event>> ExecuteOnceAsync<TCommand, TState>(
        Decider<TCommand, TState> decider,
        TCommand command,
        string subject,
        IReadOnlyList<Precondition> declared,
        CancellationToken cancellationToken)
        where TCommand : ICommand
    {
        var (state, lastEventId) = await FoldAsync(decider.State, subject, cancellationToken).ConfigureAwait(false);
        var events = await decider.DecideAsync(command, state, cancellationToken).ConfigureAwait(false);

        // A decide function of a caller without nullable reference types may return null, which
        // decides on no events, as an empty list does.
        if (events is null || events.Count == 0)
        {
            return [];
        }

        var candidates = CandidatesFor(subject, events, decider.State);
        var doing = $"writing to the subject {Quoted.Of(subject)}";

        // The token no longer stops a write that has begun (see WriteCoreAsync), so a token that was
        // canceled by now, for example while deciding, must not lead to a write.
        if (cancellationToken.IsCancellationRequested)
        {
            throw DatabaseFailures.Canceled(doing, cancellationToken);
        }

        return await WriteCoreAsync(candidates, Precondition.Resolve(subject, declared, lastEventId), doing).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<Event>> WriteEventsAsync(IEnumerable<EventOn> events, IEnumerable<Precondition> preconditions, CancellationToken cancellationToken)
    {
        var resolved = Precondition.ResolveForWrite(preconditions);

        var eventsOn = events.ToArray();
        if (eventsOn.Length == 0)
        {
            return [];
        }

        var candidates = new List<EventCandidate>(eventsOn.Length);
        for (var index = 0; index < eventsOn.Length; index++)
        {
            if (eventsOn[index] is not { Subject: { Length: > 0 } subject, Event: { } @event })
            {
                throw new PermanentException($"The event at index {index} of a write needs a subject and an event.");
            }

            var eventType = EventTypes.Of(@event);
            candidates.Add(new EventCandidate(_source, subject, eventType, DecidedEvents.Encode(subject, eventType, @event)));
        }

        // A single event is named like the write of a command, several by the first of them. The
        // phrase ends with a comma then, since every message continues it with a verb.
        var doing = eventsOn.Length == 1
            ? $"writing to the subject {Quoted.Of(eventsOn[0].Subject)}"
            : $"writing {eventsOn.Length} events, the first one to the subject {Quoted.Of(eventsOn[0].Subject)},";

        // The token no longer stops a write that has begun (see WriteCoreAsync), so a token that was
        // canceled by now must not lead to a write.
        if (cancellationToken.IsCancellationRequested)
        {
            throw DatabaseFailures.Canceled(doing, cancellationToken);
        }

        return await WriteCoreAsync(candidates, resolved, doing).ConfigureAwait(false);
    }

    // Turns the events a decider returned into what the client writes, with the source of the store,
    // once they are checked and their data is written as JSON (see DecidedEvents).
    private List<EventCandidate> CandidatesFor<TState>(string subject, IReadOnlyList<IEvent> events, State<TState> state)
    {
        var encoded = DecidedEvents.Encode(subject, events, state);

        var candidates = new List<EventCandidate>(encoded.Count);
        foreach (var @event in encoded)
        {
            candidates.Add(new EventCandidate(_source, subject, @event.Type, @event.Data));
        }

        return candidates;
    }

    // Writes the candidates under the given preconditions, and returns them as the database stored
    // them. The client gets no token, so that a write that has begun is finished, whatever happens
    // to the token of the caller: the events may be stored anyway, and only the answer tells. What
    // bounds the wait for the answer is the stall timeout of the client, which ends the request once
    // the database stops answering. The client is fetched before the write, since a container
    // without one is a mistake of the application rather than a failure of the database, which
    // fails as it does for a read, instead of being sorted into a category.
    private async Task<IReadOnlyList<Event>> WriteCoreAsync(IReadOnlyList<EventCandidate> candidates, IReadOnlyList<DatabasePrecondition> preconditions, string doing)
    {
        var client = _getClient();

        try
        {
            return await client.WriteEventsAsync(candidates, preconditions, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            throw DatabaseFailures.ClassifyWrite(exception, doing);
        }
    }

    // Names a read of the subjects, for the messages of its failures.
    private static string Reading(Subjects subjects) =>
        subjects.IsTree
            ? $"reading the subject {Quoted.Of(subjects.Subject)} and the subjects below it"
            : $"reading the subject {Quoted.Of(subjects.Subject)}";

    // Catches up once. The batch size is asked for only now, so that whatever the projection throws
    // for it comes back from catching up, as whatever else it throws does.
    private async Task CatchUpOnceAsync(Subjects subjects, IProjectionWriter writer, Func<int> getBatchSize, CancellationToken cancellationToken)
    {
        await CatchUpCoreAsync(subjects, writer, Projecting.BatchSizeOf(getBatchSize()), run: null, cancellationToken).ConfigureAwait(false);
    }

    // Applies what is stored after the checkpoint of the projection, and returns the ID of the
    // last event it has applied, which is the checkpoint if there was nothing to apply, so that
    // following the events goes on from there.
    private async Task<string?> CatchUpCoreAsync(Subjects subjects, IProjectionWriter writer, int batchSize, ProjectionRun? run, CancellationToken cancellationToken)
    {
        string? checkpoint = null;
        await Projecting.StepAsync(
            async () => checkpoint = await writer.GetCheckpointAsync(cancellationToken).ConfigureAwait(false),
            Reading(subjects),
            cancellationToken).ConfigureAwait(false);
        if (checkpoint is not null)
        {
            // The checkpoint comes from the storage of the projection rather than from a caller, so
            // one that is not a revision is a permanent failure, as a broken ID that a view or an
            // envelope holds is, which is answered with 500 rather than as a mistake of the caller,
            // while the NotARevisionException within it tells what is wrong with the checkpoint.
            try
            {
                _ = Revision.Parse(checkpoint);
            }
            catch (NotARevisionException exception)
            {
                throw new PermanentException($"The checkpoint {Quoted.Of(checkpoint)} that the projection returned is not a revision.", exception);
            }
        }

        var events = _getClient().ReadEventsAsync(
            subjects.Subject,
            new ReadEventsOptions(Recursive: subjects.IsTree, LowerBound: Projecting.BoundAfter(checkpoint)),
            cancellationToken);

        var lastEventId = await Projecting.DriveAsync(writer, events, Verify, batchSize, Reading(subjects), run, cancellationToken).ConfigureAwait(false);

        return lastEventId ?? checkpoint;
    }

    // Starts the run on a task of its own, so that not even the part of the projection that runs
    // before it first waits for something holds up the caller.
    private ProjectionRun Start(Subjects subjects, IProjectionWriter writer, Func<int> getBatchSize, ProjectionOptions? options, CancellationToken cancellationToken)
    {
        ProjectionOptions.ThrowIfInvalid(options);

        var run = new ProjectionRun(options?.Name, subjects.Subject, Time);

        _ = Task.Run(() => RunAsync(subjects, writer, getBatchSize, run, cancellationToken), CancellationToken.None);

        return run;
    }

    // Runs the projection until it ends, and records how it ended on the run, which is the only
    // place to learn about it, so nothing escapes from here. The batch size is asked for once, as
    // the run starts.
    private async Task RunAsync(Subjects subjects, IProjectionWriter writer, Func<int> getBatchSize, ProjectionRun run, CancellationToken cancellationToken)
    {
        Exception? failure;
        try
        {
            failure = await FollowUntilEndAsync(subjects, writer, Projecting.BatchSizeOf(getBatchSize()), run, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        run.Stop(failure, cancellationToken);
    }

    // Catches up and then follows the events, until the token is canceled, which ends the run
    // without a failure, or until a failure that trying again will not fix, which it returns. A
    // failure that may pass is tried again, from the checkpoint on, after a delay that grows with
    // every attempt in a row.
    private async Task<Exception?> FollowUntilEndAsync(Subjects subjects, IProjectionWriter writer, int catchUpBatchSize, ProjectionRun run, CancellationToken cancellationToken)
    {
        var delay = _initialReconnectDelay;
        var attempt = 0;

        while (true)
        {
            var checkpointBefore = await TryGetCheckpointAsync(writer, cancellationToken).ConfigureAwait(false);
            var (liveFor, failure) = await FollowAsync(subjects, writer, catchUpBatchSize, run, cancellationToken).ConfigureAwait(false);

            // A failure on the way out, such as one of a projection that throws because it is
            // stopped, is no failure of the run, which was stopped.
            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            if (Categories.Find<TransientException>(failure) is null)
            {
                return failure;
            }

            run.Disrupted(failure);

            // An attempt that got somewhere was healthy until it ended, and so was one that followed
            // the events for longer than the initial delay, even if no event arrived, as when a load
            // balancer ends long-lived connections regularly. The next failure is then tried again
            // quickly again. Comparing with the delay the run has grown to instead would, once it has
            // reached the maximum, keep a quiet projection waiting that long after every cut that
            // comes sooner. So a database that ends every stream a few seconds after the projection
            // has caught up is tried again after the initial delay each time, which is acceptable,
            // since catching up, the expensive part, succeeded each time. A database that fails
            // before the projection has caught up, or within the initial delay after, is still given
            // ever more time.
            var checkpointAfter = await TryGetCheckpointAsync(writer, cancellationToken).ConfigureAwait(false);
            if (checkpointAfter != checkpointBefore || liveFor > _initialReconnectDelay)
            {
                delay = _initialReconnectDelay;
                attempt = 0;
            }

            attempt++;

            LogReconnect(run, failure, delay, attempt);
            _reconnectObserver?.Invoke(new Reconnect(run.Name, subjects.Subject, failure, delay, attempt));

            try
            {
                await Task.Delay(delay, Time, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            // Doubling a delay above half of the largest one there is would overflow, and the
            // maximum is not below the delay anyway.
            delay = delay > _maxReconnectDelay / 2 ? _maxReconnectDelay : delay * 2;
        }
    }

    // Reads the checkpoint only to tell whether an attempt got somewhere, so a failure counts as no
    // checkpoint, rather than ending the run: catching up reads the checkpoint again, and fails
    // with that failure, if it is not one that passes.
    private static async Task<string?> TryGetCheckpointAsync(IProjectionWriter writer, CancellationToken cancellationToken)
    {
        try
        {
            return await writer.GetCheckpointAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void LogReconnect(ProjectionRun run, Exception failure, TimeSpan delay, int attempt)
    {
        if (run.Name is null)
        {
            StoreLog.UnnamedProjectionReadsAgain(_logger, failure, run.Subject, delay, attempt);

            return;
        }

        StoreLog.ProjectionReadsAgain(_logger, failure, run.Name, run.Subject, delay, attempt);
    }

    // Catches up from the checkpoint and then follows the events live, until reading fails, and
    // returns the failure rather than throwing it, so that the run decides what to do about it,
    // together with how long it followed the events live, which is zero if it did not catch up.
    //
    // Live, every event is committed on its own, since a batch would only be committed once the
    // next events arrive, which may take long.
    private async Task<(TimeSpan LiveFor, Exception Failure)> FollowAsync(Subjects subjects, IProjectionWriter writer, int catchUpBatchSize, ProjectionRun run, CancellationToken cancellationToken)
    {
        string? lastEventId;
        try
        {
            lastEventId = await CatchUpCoreAsync(subjects, writer, catchUpBatchSize, run, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            return (TimeSpan.Zero, failure);
        }

        var caughtUpAt = Time.GetTimestamp();
        run.CaughtUpNow();

        try
        {
            var events = _getClient().ObserveEventsAsync(
                subjects.Subject,
                new ObserveEventsOptions(Recursive: subjects.IsTree, LowerBound: Projecting.BoundAfter(lastEventId)),
                cancellationToken);

            await Projecting.DriveAsync(writer, events, Verify, batchSize: 1, Reading(subjects), run, cancellationToken).ConfigureAwait(false);

            // The database never ends an observation on its own, so one that ends has broken
            // off, although the client did not tell, as when a proxy ends it as if it were done.
            return (Time.GetElapsedTime(caughtUpAt), DatabaseFailures.StreamEnded(Reading(subjects)));
        }
        catch (Exception failure)
        {
            return (Time.GetElapsedTime(caughtUpAt), failure);
        }
    }

    // Reads the events, which happens only once they are enumerated, and anew for every
    // enumeration. The token of the call and the token of the enumeration both cancel the read.
    private async IAsyncEnumerable<Event> ReadCoreAsync(Subjects subjects, ReadOptions options, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var doing = Reading(subjects);

        var events = _getClient().ReadEventsAsync(subjects.Subject, options.ToDatabaseOptions(subjects), cancellationToken).GetAsyncEnumerator(cancellationToken);
        await using (events.ConfigureAwait(false))
        {
            while (true)
            {
                // A canceled read fails before it asks for the next event, so that a read canceled
                // after its last event does not end as if it were complete.
                if (cancellationToken.IsCancellationRequested)
                {
                    throw DatabaseFailures.Canceled(doing, cancellationToken);
                }

                if (!await MoveNextAsync(events, doing, cancellationToken).ConfigureAwait(false))
                {
                    yield break;
                }

                Verify(events.Current);
                yield return events.Current;
            }
        }
    }

    private async Task<TState> LoadCoreAsync<TState>(State<TState> state, string subject, CancellationToken cancellationToken)
    {
        var (current, _) = await FoldAsync(state, subject, cancellationToken).ConfigureAwait(false);

        return current;
    }

    // Reads the events of the subject and folds them into the state as it goes, starting from a
    // copy of the initial value. Events are not collected, so even long streams need constant
    // memory only. It also returns the ID of the last event the state was built from, which is
    // null for a subject without events.
    private async Task<(TState State, string? LastEventId)> FoldAsync<TState>(State<TState> state, string subject, CancellationToken cancellationToken)
    {
        // The copy is taken before reading, so that a state whose initial value would be changed by
        // its rules fails before anything is read.
        var current = state.CopyOfInitial();
        string? lastEventId = null;

        (StateCache Cache, StateShape Shape)? caching = state.IsCopyable && _states is { } states ? (states, state.Shape()) : null;
        Bound? lowerBound = null;

        // With a cached state, the read continues from it, and reads only the events after the one
        // it was built from.
        if (caching is var (cache, shape) && cache.TryGet<TState>(subject, out var cached))
        {
            if (!cached.Shape.IsAlike(shape))
            {
                throw new PermanentException(
                    $"Two different states of the type '{TypeNames.Of(typeof(TState))}' read the subject {Quoted.Of(subject)}; give them different types to cache them.");
            }

            current = state.CopyOf(cached.State);
            lastEventId = cached.LastEventId;
            lowerBound = new Bound(cached.LastEventId, BoundType.Exclusive);
        }

        var options = new ReadEventsOptions(
            Recursive: false,
            LowerBound: lowerBound,
            FromLatestEvent: lowerBound is null && state.FromLatestEventType is { } eventType
                ? new ReadFromLatestEvent(subject, eventType, ReadIfEventIsMissing.ReadEverything)
                : null);
        var doing = $"reading the subject {Quoted.Of(subject)}";

        var events = _getClient().ReadEventsAsync(subject, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
        await using (events.ConfigureAwait(false))
        {
            while (await MoveNextAsync(events, doing, cancellationToken).ConfigureAwait(false))
            {
                var @event = events.Current;

                Verify(@event);
                current = state.ApplyStored(current, @event, subject);
                lastEventId = @event.Id;
            }
        }

        // The cache gets a copy, so that the caller cannot change what the cache holds.
        if (caching is var (cacheToPut, shapeToPut) && lastEventId is not null)
        {
            cacheToPut.Put(subject, shapeToPut, state.CopyOf(current), lastEventId);
        }

        return (current, lastEventId);
    }

    // Checks an event the store has read: its signature, which includes its hash, if the store has
    // a key, and otherwise its hash, unless that is turned off. It has to run on the event as it
    // is stored, before any upcaster changes it.
    private void Verify(Event @event)
    {
        try
        {
            if (_signatureVerificationKey is not null)
            {
                @event.VerifySignature(_signatureVerificationKey);
            }
            else if (_isHashVerificationEnabled)
            {
                @event.VerifyHash();
            }
        }
        catch (Exception exception)
        {
            throw new UnverifiedException($"The event {Quoted.Of(@event.Id)} on the subject {Quoted.Of(@event.Subject)} could not be verified.", exception) { HasForeignCause = true };
        }
    }
}
