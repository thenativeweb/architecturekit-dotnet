using System;

namespace ArchitectureKit;

/// <summary>
/// The options of a <see cref="Store"/>. The store takes them as they are when it is created, so
/// changing them afterwards changes nothing about a store in use.
/// </summary>
public class StoreOptions
{
    /// <summary>
    /// Gets or sets how many subjects the store keeps the states of in memory, the most recently
    /// used ones, so that the next command on one of them reads only the events written since.
    /// Defaults to 0, which keeps none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only states whose copies share nothing that could be changed are cached: those of an
    /// immutable type, and those with a Clone function (see <see cref="State{TState}.Clone"/>). The
    /// cache is correct with several processes writing to the same subjects, because every command
    /// still reads all events after the ones it has cached.
    /// </para>
    /// <para>
    /// The cache tells states apart by their type, so a state that is built anew for every command
    /// is cached as well. Two different states that read the same subject need two different types.
    /// Of two states of the same type, the cache compares what it can see of how they are built:
    /// their initial values, the event types they have rules for, ignore, or have upcasters for, and
    /// the event type they start from. If any of these differ on the same subject, reading fails with
    /// a <see cref="PermanentException"/>. The cache cannot compare the rules themselves, though, so
    /// two states of the same type that are built alike, but compute something else, are not told
    /// apart: one of them gets the cached state of the other, without an error.
    /// </para>
    /// <para>
    /// The very same state is not compared at all. The initial values of two different ones are
    /// compared deeply, and every value is the same as itself: two delegates are the same, two NaNs
    /// are the same, collections are compared by their content, the other types of .NET itself as
    /// their Equals compares them, and every other type field by field.
    /// </para>
    /// </remarks>
    public int MaxCachedSubjects { get; set; }

    /// <summary>
    /// Gets or sets how often <see cref="Store.ExecuteAsync"/> decides again if a command could not
    /// be written because something else was written to its subject after the state was read.
    /// The store then reads the state anew and decides on it, as if the command had arrived a
    /// moment later. Defaults to 0, which reports the conflict right away.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This applies only to commands whose preconditions include <see cref="Precondition.OnStateRead"/>,
    /// since only then can the conflict come from the state that was read. A command that checks
    /// only a revision the caller hands over is never decided again: the caller has to learn about
    /// the conflict, and deciding again would fail the same way. A command that checks
    /// <see cref="Precondition.OnStateRead"/> together with other preconditions is decided again
    /// only if <see cref="Precondition.OnStateRead"/> did not hold. A database that offers the v2
    /// API names the precondition that did not hold, so if it is another one, the conflict is
    /// reported at once. A database that offers just the v1 API names none, so then the command is
    /// decided again whenever <see cref="Precondition.OnStateRead"/> is among its preconditions.
    /// </para>
    /// <para>
    /// Once the retries are used up, or once the database names another precondition, the store
    /// reports the conflict as a <see cref="ConflictException"/>. A write whose outcome is unknown is
    /// never tried again, since its events may have been stored (see <see cref="OutcomeUnknownException"/>).
    /// </para>
    /// </remarks>
    public int ConflictRetries { get; set; }

    /// <summary>
    /// Gets or sets whether the store checks the hash of every event it reads, before any
    /// upcaster or rule sees it. An event whose hash does not match its content makes reading
    /// fail with an <see cref="UnverifiedException"/>. Defaults to <see langword="true"/>.
    /// </summary>
    /// <remarks>
    /// Checking a hash takes about a microsecond per event, so there is rarely a reason to turn it
    /// off, and an event that was changed after it had been written goes unnoticed then. Turning
    /// it off contradicts <see cref="SignatureVerificationKey"/>, since checking a signature
    /// includes checking the hash.
    /// </remarks>
    public bool IsHashVerificationEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the key to check the signature of every event the store reads with, besides
    /// its hash, as an Ed25519 public key in the PKIX format, which takes 44 bytes. An event
    /// without a signature, or with one that does not match the key, makes reading fail with an
    /// <see cref="UnverifiedException"/>. Defaults to <see langword="null"/>, which checks no
    /// signatures.
    /// </summary>
    /// <remarks>
    /// The database signs events only if it runs with a signing key, and it signs them when it
    /// hands them out, with the key it has at that moment. After the key is rotated, hand over the
    /// new verification key. In Base64, a key in the PKIX format is what a PEM file of the public
    /// key holds between its first and its last line.
    /// </remarks>
    public byte[]? SignatureVerificationKey { get; set; }

    /// <summary>
    /// Gets or sets how long a projection that the store runs waits before it reads again, after
    /// reading failed, which includes a stream that broke off. The delay doubles with every attempt
    /// in a row, up to <see cref="MaxReconnectDelay"/>. Defaults to one second.
    /// </summary>
    /// <remarks>
    /// The delay starts over once the projection has applied an event, or has followed the stream
    /// for longer than this delay, even if no event arrived, as when a load balancer ends
    /// long-lived connections regularly. The delay has to be positive.
    /// </remarks>
    public TimeSpan InitialReconnectDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets or sets how long a projection that the store runs waits at most before it reads again
    /// (see <see cref="InitialReconnectDelay"/>). Defaults to one minute.
    /// </summary>
    /// <remarks>
    /// The delay must not be below <see cref="InitialReconnectDelay"/>, nor above 49.17:02:47.294,
    /// the longest that .NET waits for. If both delays are equal, a projection waits as long on
    /// every attempt.
    /// </remarks>
    public TimeSpan MaxReconnectDelay { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets or sets the function that a projection that the store runs calls every time before it
    /// reads again, with which projection it is, why it reads again, how long it waits, and the
    /// how-manyth attempt in a row this is. Defaults to <see langword="null"/>, which calls none.
    /// </summary>
    /// <remarks>
    /// The function is called on the task of the projection, which waits for it, so it should
    /// return quickly. An exception it throws ends the run of the projection. An async lambda
    /// compiles, but becomes async void, which the projection does not wait for, and whose
    /// exception ends the process.
    /// </remarks>
    public Action<Reconnect>? ReconnectObserver { get; set; }
}
