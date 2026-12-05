using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;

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

    private readonly IClient _client;

    private readonly bool _isHashVerificationEnabled;

    private readonly byte[]? _signatureVerificationKey;

    /// <summary>
    /// Creates a store that reads with the given client, and writes events with the given source.
    /// </summary>
    /// <param name="client">The client to read and write with.</param>
    /// <param name="source">The source of the events the store writes.</param>
    /// <param name="options">The options of the store, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> or <paramref name="source"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> contradict each other, or hold a key that is not an Ed25519 public key in the PKIX format.</exception>
    public Store(IClient client, string source, StoreOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(source);

        options ??= new StoreOptions();

        if (options.SignatureVerificationKey is { } key && !IsEd25519PublicKeyInPkixFormat(key))
        {
            throw new ArgumentException(
                $"The option {nameof(StoreOptions.SignatureVerificationKey)} needs an Ed25519 public key in the PKIX format.",
                nameof(options));
        }

        if (options.SignatureVerificationKey is not null && !options.IsHashVerificationEnabled)
        {
            throw new ArgumentException(
                $"The option {nameof(StoreOptions.IsHashVerificationEnabled)} cannot be turned off while the option {nameof(StoreOptions.SignatureVerificationKey)} is set, since checking a signature includes checking the hash.",
                nameof(options));
        }

        _client = client;
        _isHashVerificationEnabled = options.IsHashVerificationEnabled;

        // The store keeps a key of its own, so that changing the array it was given changes nothing
        // about a store in use, as for every other option.
        _signatureVerificationKey = options.SignatureVerificationKey?.Clone() as byte[];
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

    private static bool IsEd25519PublicKeyInPkixFormat(byte[] key) =>
        key.Length == Ed25519PkixPrefix.Length + Ed25519KeyLength && key.AsSpan().StartsWith(Ed25519PkixPrefix);

    // Moves to the next event of a read, and sorts a failure of the client into a category. Only
    // the client is guarded, so that a failure of a rule or an upcaster keeps what it is.
    private static async Task<bool> MoveNextAsync(IAsyncEnumerator<Event> events, string doing, CancellationToken cancellationToken)
    {
        try
        {
            return await events.MoveNextAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            throw DatabaseFailures.ClassifyRead(exception, doing, cancellationToken);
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

        var options = new ReadEventsOptions(
            Recursive: false,
            FromLatestEvent: state.FromLatestEventType is { } eventType
                ? new ReadFromLatestEvent(subject, eventType, ReadIfEventIsMissing.ReadEverything)
                : null);
        var doing = $"reading the subject {Quoted.Of(subject)}";

        var events = _client.ReadEventsAsync(subject, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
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
            throw new UnverifiedException($"The event {Quoted.Of(@event.Id)} on the subject {Quoted.Of(@event.Subject)} could not be verified.", exception);
        }
    }
}
