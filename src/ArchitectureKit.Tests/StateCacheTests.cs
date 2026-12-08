using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class StateCacheTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    [Fact]
    public async Task AllowsTwoDifferentStatesOfTheSameTypeOnTheSameSubjectWithoutACache()
    {
        var store = new Store(database.Client, Source);
        var subject = UniqueNames.Subject("state-cache");
        await WriteAsync(subject, new Incremented(3), new Incremented(4));

        Assert.Equal(2, await store.LoadAsync(CountState(), subject, TestContext.Current.CancellationToken));
        Assert.Equal(7, await store.LoadAsync(SumState(), subject, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadsAllEventsEveryTimeWithoutACache()
    {
        var store = new Store(database.Client, Source);
        var subject = UniqueNames.Subject("state-cache");
        var evolved = new Counter();
        var state = CountingState(evolved);
        await WriteAsync(subject, new Incremented(3), new Incremented(4));

        await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);
        await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Equal(4, evolved.Count);
    }

    [Fact]
    public async Task ReadsOnlyTheEventsWrittenSince()
    {
        var store = CachedStore(10);
        var subject = UniqueNames.Subject("state-cache");
        var evolved = new Counter();
        var state = CountingState(evolved);
        await WriteAsync(subject, new Incremented(3), new Incremented(4));
        await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);

        // This event is written past the store, as another process would.
        await WriteAsync(subject, new Incremented(5));
        var current = await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Equal(12, current.Total);
        Assert.Equal(3, evolved.Count);
    }

    // A state built anew for every command, as a method that returns it does, is the same state as
    // far as the cache is concerned.
    [Fact]
    public async Task SharesTheCachedStateBetweenStatesBuiltAlike()
    {
        var evolved = new Counter();

        var current = await LoadCachedTwiceAsync(CountingState(evolved), CountingState(evolved));

        Assert.Equal(12, current.Total);
        Assert.Equal(3, evolved.Count);
    }

    [Fact]
    public async Task ReportsTwoDifferentStatesOfTheSameTypeOnTheSameSubject()
    {
        var store = CachedStore(10);
        var subject = UniqueNames.Subject("state-cache");
        await WriteAsync(subject, new Incremented(3), new Incremented(4));
        Assert.Equal(2, await store.LoadAsync(CountState(), subject, TestContext.Current.CancellationToken));

        var exception = await Assert.ThrowsAsync<PermanentException>(() => store.LoadAsync(SumState(), subject, TestContext.Current.CancellationToken));

        Assert.Equal($"Two different states of the type 'System.Int32' read the subject '{subject}'; give them different types to cache them.", exception.Message);
    }

    [Fact]
    public async Task CachesAStateWhoseInitialValueHoldsADelegate()
    {
        var evolved = new Counter();
        var state = FormattedState(evolved, Format);

        Assert.Equal(12, (await LoadCachedTwiceAsync(state, state)).Total);
        Assert.Equal(3, evolved.Count);
    }

    // Two lambdas are two different delegates, which .NET does not take for equal, but the cache
    // takes any two delegates for the same, as it cannot compare what they do.
    [Fact]
    public async Task CachesStatesBuiltAlikeWhoseInitialValuesHoldADelegate()
    {
        var evolved = new Counter();

        var current = await LoadCachedTwiceAsync(
            FormattedState(evolved, total => total.ToString(CultureInfo.InvariantCulture)),
            FormattedState(evolved, total => total.ToString(CultureInfo.InvariantCulture)));

        Assert.Equal(12, current.Total);
        Assert.Equal(3, evolved.Count);
    }

    [Fact]
    public async Task CachesAStateWhoseInitialValueHoldsANaN()
    {
        var evolved = new Counter();
        var state = AveragedState(evolved, double.NaN);

        Assert.Equal(new Averaged(12, 3, 4), await LoadCachedTwiceAsync(state, state));
        Assert.Equal(3, evolved.Count);
    }

    [Fact]
    public async Task CachesStatesBuiltAlikeWhoseInitialValuesHoldANaN()
    {
        var evolved = new Counter();

        var current = await LoadCachedTwiceAsync(AveragedState(evolved, double.NaN), AveragedState(evolved, double.NaN));

        Assert.Equal(new Averaged(12, 3, 4), current);
        Assert.Equal(3, evolved.Count);
    }

    [Fact]
    public async Task ReportsTwoStatesOfTheSameTypeWhoseInitialValuesDifferByADelegateOrANaN()
    {
        var store = CachedStore(10);
        var subject = UniqueNames.Subject("state-cache");
        var evolved = new Counter();
        await WriteAsync(subject, new Incremented(3));

        await store.LoadAsync(FormattedState(evolved, Format), subject, TestContext.Current.CancellationToken);
        var formatted = await Assert.ThrowsAsync<PermanentException>(() => store.LoadAsync(FormattedState(evolved, null), subject, TestContext.Current.CancellationToken));

        await store.LoadAsync(AveragedState(evolved, double.NaN), subject, TestContext.Current.CancellationToken);
        var averaged = await Assert.ThrowsAsync<PermanentException>(() => store.LoadAsync(AveragedState(evolved, 0), subject, TestContext.Current.CancellationToken));

        Assert.StartsWith("Two different states of the type 'ArchitectureKit.Tests.StateCacheTests.Formatted'", formatted.Message, StringComparison.Ordinal);
        Assert.StartsWith("Two different states of the type 'ArchitectureKit.Tests.StateCacheTests.Averaged'", averaged.Message, StringComparison.Ordinal);
    }

    // The cache cannot compare the Evolve rules, so it does not tell these two apart, although one
    // counts and the other one sums up. That is why two different states need two different types.
    [Fact]
    public async Task HandsAStateTheCachedStateOfAnotherOneOfTheSameTypeThatIsBuiltAlike()
    {
        var counting = new State<int>(0).Evolve<Incremented>((count, _) => count + 1);
        var summing = new State<int>(0).Evolve<Incremented>((sum, incremented) => sum + incremented.By);
        var store = CachedStore(10);
        var subject = UniqueNames.Subject("state-cache");
        await WriteAsync(subject, new Incremented(3), new Incremented(4));

        Assert.Equal(2, await store.LoadAsync(counting, subject, TestContext.Current.CancellationToken));
        Assert.Equal(2, await store.LoadAsync(summing, subject, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task KeepsTwoDifferentStatesOfTheSameTypeOnDifferentSubjectsApart()
    {
        var store = CachedStore(10);
        var counted = UniqueNames.Subject("state-cache");
        var summed = UniqueNames.Subject("state-cache");
        await WriteAsync(counted, new Incremented(3), new Incremented(4));
        await WriteAsync(summed, new Incremented(3), new Incremented(4));

        Assert.Equal(2, await store.LoadAsync(CountState(), counted, TestContext.Current.CancellationToken));
        Assert.Equal(7, await store.LoadAsync(SumState(), summed, TestContext.Current.CancellationToken));
    }

    // The cache tells states apart by their closed type, so these are two different types.
    [Fact]
    public async Task KeepsStatesOfDifferentTypesOnTheSameSubjectApart()
    {
        var store = CachedStore(10);
        var subject = UniqueNames.Subject("state-cache");
        await WriteAsync(subject, new Incremented(3), new Incremented(4));

        Assert.Equal(2, await store.LoadAsync(CountState(), subject, TestContext.Current.CancellationToken));
        Assert.Equal(7L, await store.LoadAsync(new State<long>(0).Evolve<Incremented>((sum, incremented) => sum + incremented.By), subject, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SkipsAStateThatCanHoldDataThatCanBeChangedWithoutACloneFunction()
    {
        var store = CachedStore(10);
        var subject = UniqueNames.Subject("state-cache");
        var evolved = new Counter();
        var state = HistoryState(evolved);
        await WriteAsync(subject, new Incremented(3), new Incremented(4));

        await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);
        await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Equal(4, evolved.Count);
    }

    [Fact]
    public async Task CachesAStateWithACloneFunction()
    {
        var store = CachedStore(10);
        var subject = UniqueNames.Subject("state-cache");
        var evolved = new Counter();
        var state = HistoryState(evolved).Clone(CloneHistory);
        await WriteAsync(subject, new Incremented(3), new Incremented(4));
        await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);

        await WriteAsync(subject, new Incremented(5));
        var current = await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Equal([3, 4, 5], current.Values);
        Assert.Equal(3, evolved.Count);
    }

    [Fact]
    public async Task ReturnsACopyOfTheCachedState()
    {
        var store = CachedStore(10);
        var subject = UniqueNames.Subject("state-cache");
        var state = HistoryState(new Counter()).Clone(CloneHistory);
        await WriteAsync(subject, new Incremented(3));

        var first = await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);
        var values = first.Values;
        Assert.NotNull(values);
        values[0] = 999;

        var second = await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);
        Assert.Equal([3], second.Values);
    }

    [Fact]
    public async Task ReadsAnEvictedSubjectAgain()
    {
        var store = CachedStore(1);
        var first = UniqueNames.Subject("state-cache");
        var second = UniqueNames.Subject("state-cache");
        var evolved = new Counter();
        var state = CountingState(evolved);
        await WriteAsync(first, new Incremented(1), new Incremented(2));
        await WriteAsync(second, new Incremented(3));

        await store.LoadAsync(state, first, TestContext.Current.CancellationToken);
        await store.LoadAsync(state, second, TestContext.Current.CancellationToken);
        var current = await store.LoadAsync(state, first, TestContext.Current.CancellationToken);

        Assert.Equal(3, current.Total);
        Assert.Equal(5, evolved.Count);
    }

    // The reset and one increment first, then one more.
    [Fact]
    public async Task WorksWithFromLatest()
    {
        var store = CachedStore(10);
        var subject = UniqueNames.Subject("state-cache");
        var evolved = new Counter();
        var state = CountingState(evolved).FromLatest<Reset>();
        await WriteAsync(subject, new Incremented(10), new Reset(), new Incremented(2));
        await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);

        await WriteAsync(subject, new Incremented(1));
        var current = await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Equal(3, current.Total);
        Assert.Equal(3, evolved.Count);
    }

    [Fact]
    public async Task HandsOutTheSameStateToLoadsAtTheSameTime()
    {
        var store = CachedStore(10);
        var subject = UniqueNames.Subject("state-cache");
        await WriteAsync(subject, new Incremented(3), new Incremented(4));

        var loaded = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => store.LoadAsync(CountingState(new Counter()), subject, TestContext.Current.CancellationToken)));

        Assert.All(loaded, current => Assert.Equal(7, current.Total));
    }

    [Fact]
    public async Task TurnsTheCacheOffWith0Subjects()
    {
        var store = CachedStore(0);
        var subject = UniqueNames.Subject("state-cache");
        var evolved = new Counter();
        var state = CountingState(evolved);
        await WriteAsync(subject, new Incremented(3), new Incremented(4));

        await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);
        await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Equal(4, evolved.Count);

        // Nor does the rule apply that a cache brings, that two different states of the same type
        // on the same subject fail.
        Assert.Equal(2, await store.LoadAsync(CountState(), subject, TestContext.Current.CancellationToken));
        Assert.Equal(7, await store.LoadAsync(SumState(), subject, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void RefusesANegativeNumberOfSubjects()
    {
        var exception = Assert.Throws<ArgumentException>(() => new Store(database.Client, Source, new StoreOptions { MaxCachedSubjects = -1 }));

        Assert.Equal("options", exception.ParamName);
        Assert.StartsWith("The option MaxCachedSubjects needs a number of subjects that is not negative, not -1.", exception.Message);
    }

    [Fact]
    public async Task TakesTheNumberOfSubjectsAsItIsWhenTheStoreIsCreated()
    {
        var options = new StoreOptions();
        var store = new Store(database.Client, Source, options);
        var subject = UniqueNames.Subject("state-cache");
        var evolved = new Counter();
        var state = CountingState(evolved);
        await WriteAsync(subject, new Incremented(3), new Incremented(4));

        options.MaxCachedSubjects = 10;
        await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);
        await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Equal(4, evolved.Count);
    }

    // A cache belongs to the store, so a store does not start from what another store has read.
    [Fact]
    public async Task GivesEveryStoreACacheOfItsOwnAlthoughTheyShareTheirOptions()
    {
        var options = new StoreOptions { MaxCachedSubjects = 10 };
        var first = new Store(database.Client, Source, options);
        var second = new Store(database.Client, Source, options);
        var subject = UniqueNames.Subject("state-cache");
        var evolved = new Counter();
        var state = CountingState(evolved);
        await WriteAsync(subject, new Incremented(3), new Incremented(4));

        await first.LoadAsync(state, subject, TestContext.Current.CancellationToken);
        await second.LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Equal(4, evolved.Count);
    }

    // The total is 4 after two commands, so another 2 exceed the limit. A cache that missed the
    // events it did not read itself would still see 0 or 2.
    [Fact]
    public async Task SeesItsOwnWritesWhenExecuting()
    {
        var store = CachedStore(10);
        var subject = UniqueNames.Subject("state-cache");
        var decider = Decider.For(CountingState(new Counter()), (Increment command, Tally tally) =>
            tally.Total + command.By > command.Limit
                ? throw new DomainException("The limit is exceeded.")
                : (IReadOnlyList<IEvent>)[new Incremented(command.By)]);

        for (var round = 0; round < 2; round++)
        {
            await store.ExecuteAsync(decider, new Increment(subject, 2, 5), TestContext.Current.CancellationToken);
        }

        await Assert.ThrowsAsync<DomainException>(() => store.ExecuteAsync(decider, new Increment(subject, 2, 5), TestContext.Current.CancellationToken));
    }

    // Another process writes past the cache. A cached store that missed it would decide on the
    // state before, and its write would conflict, since the state it read is no longer current.
    [Fact]
    public async Task SeesWhatOtherStoresWroteWhenExecuting()
    {
        var cached = CachedStore(10);
        var other = new Store(database.Client, Source);
        var subject = UniqueNames.Subject("state-cache");
        var decider = Decider.For(CountingState(new Counter()), (Increment command, Tally _) => [new Incremented(command.By)]);

        await cached.ExecuteAsync(decider, new Increment(subject, 1, 0), TestContext.Current.CancellationToken);
        await other.ExecuteAsync(decider, new Increment(subject, 1, 0), TestContext.Current.CancellationToken);
        await cached.ExecuteAsync(decider, new Increment(subject, 1, 0), TestContext.Current.CancellationToken);

        Assert.Equal(new Tally(3), await new Store(database.Client, Source).LoadAsync(CountingState(new Counter()), subject, TestContext.Current.CancellationToken));
    }

    private static string Format(int total) => total.ToString(CultureInfo.InvariantCulture);

    private Store CachedStore(int maxSubjects) => new(database.Client, Source, new StoreOptions { MaxCachedSubjects = maxSubjects });

    // Loads a subject with the first state, writes another event past the store, as another
    // process would, and loads the subject with the second state, all on a store with a cache.
    private async Task<TState> LoadCachedTwiceAsync<TState>(State<TState> first, State<TState> second)
    {
        var store = CachedStore(10);
        var subject = UniqueNames.Subject("state-cache");
        await WriteAsync(subject, new Incremented(3), new Incremented(4));
        await store.LoadAsync(first, subject, TestContext.Current.CancellationToken);

        await WriteAsync(subject, new Incremented(5));

        return await store.LoadAsync(second, subject, TestContext.Current.CancellationToken);
    }

    // The state of a counter, which counts how many events it evolves by, which shows how many
    // events were read.
    private static State<Tally> CountingState(Counter evolved) =>
        new State<Tally>(new Tally(0))
            .Evolve<Incremented>((current, incremented) =>
            {
                evolved.Increment();
                return current with { Total = current.Total + incremented.By };
            })
            .Evolve<Reset>((current, _) =>
            {
                evolved.Increment();
                return current with { Total = 0 };
            });

    // Two different states of the same type, int: one counts the increments, the other one adds
    // them up.
    private static State<int> CountState() => new State<int>(0).Evolve<Incremented>((count, _) => count + 1);

    private static State<int> SumState() =>
        new State<int>(0)
            .Evolve<Incremented>((sum, incremented) => sum + incremented.By)
            .Evolve<Reset>((_, _) => 0);

    // A delegate may hold any data, so a state that holds one needs a Clone function to be cached.
    private static State<Formatted> FormattedState(Counter evolved, Func<int, string>? format) =>
        new State<Formatted>(new Formatted(0, format))
            .Evolve<Incremented>((current, incremented) =>
            {
                evolved.Increment();
                return current with { Total = current.Total + incremented.By };
            })
            .Clone(current => current);

    private static State<Averaged> AveragedState(Counter evolved, double mean) =>
        new State<Averaged>(new Averaged(0, 0, mean))
            .Evolve<Incremented>((current, incremented) =>
            {
                evolved.Increment();
                var total = current.Total + incremented.By;
                var count = current.Count + 1;
                return new Averaged(total, count, (double)total / count);
            });

    // A history holds a list, so it may only be cached with a Clone function.
    private static State<History> HistoryState(Counter evolved) =>
        new State<History>(new History(null))
            .Evolve<Incremented>((current, incremented) =>
            {
                evolved.Increment();
                return new History([.. current.Values ?? [], incremented.By]);
            });

    private static History CloneHistory(History history) => new(history.Values?.ToList());

    private async Task WriteAsync(string subject, params IEvent[] events)
    {
        await database.Client.WriteEventsAsync(
            events.Select(@event => new EventCandidate(Source, subject, EventTypes.Of(@event), JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonFormat.Options))),
            token: CancellationToken.None);
    }

    // Counts across the loads of a test, which may run on several threads.
    public sealed class Counter
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Increment() => Interlocked.Increment(ref _count);
    }

    public sealed record Tally(int Total);

    public sealed record Formatted(int Total, Func<int, string>? Format);

    public sealed record Averaged(int Total, int Count, double Mean);

    public sealed record History(List<int>? Values);

    public sealed record Increment(string Subject, int By, int Limit) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions => [Precondition.OnStateRead()];
    }

    public sealed record Incremented(int By) : IEvent<Incremented>
    {
        public static string EventType => "io.architecturekit.test.state-cache.incremented";
    }

    public sealed record Reset : IEvent<Reset>
    {
        public static string EventType => "io.architecturekit.test.state-cache.reset";
    }
}
