using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.Testing;
using EventSourcingDb.Types;
using Xunit;
using static ArchitectureKit.Testing.Fixture;
using DatabasePrecondition = EventSourcingDb.Types.Precondition;

namespace ArchitectureKit.Tests;

public class FixtureTests
{
    private const string AsynchronousStateCheckText = "ThenState does not wait for an asynchronous check; keep the state in a variable, and check it once ThenState returns.";

    private const string ReturnedValueText = "ThenState does not check what the function returns; inspect the state with the assertions of a test framework instead.";

    private static readonly Func<IEvent, bool> _always = _ => true;

    private static readonly Func<IEvent, bool> _never = _ => false;

    private static readonly Func<IEvent, bool> _isOpened = @event => @event is Opened;

    private static readonly Func<IEvent, bool> _isClosed = @event => @event is Closed;

    // The assertions that expect events or nothing, which every refusal of the kit has to fail.
    public static TheoryData<string> AssertionsOnEvents => ["ThenEvents", "ThenNothing", "ThenSomeEvent", "ThenEveryEvent", "ThenNoEvent"];

    // The assertions that take a function, which they refuse to be null, whatever the decision is.
    public static TheoryData<string, string> MatchersAndDecisions => new()
    {
        { "ThenSomeEvent", "golo" },
        { "ThenSomeEvent", "nobody" },
        { "ThenSomeEvent", "" },
        { "ThenEveryEvent", "golo" },
        { "ThenEveryEvent", "nobody" },
        { "ThenEveryEvent", "" },
        { "ThenNoEvent", "golo" },
        { "ThenNoEvent", "nobody" },
        { "ThenNoEvent", "" },
    };

    [Fact]
    public async Task DecidesOnTheStateGiven()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        decision.ThenEvents(new Opened("golo"));
    }

    [Fact]
    public async Task FoldsTheHistoryInOrder()
    {
        var decision = await Given(Account.Decider, new Opened("golo"), new Closed()).WhenAsync(new Open("jane"), TestContext.Current.CancellationToken);

        decision.ThenEvents(new Opened("jane"));
    }

    [Fact]
    public void FailsOnAHistoryWithAnEventWithoutARule()
    {
        var exception = Assert.Throws<ExpectationFailedException>(() => Given(Account.Decider, new UnheardOf()));

        Assert.Equal("Given cannot build the state from the history: The state 'ArchitectureKit.Tests.FixtureTests.Account' has no rule for the event type 'test.account.unheardOf'.", exception.Message);
        Assert.IsType<PermanentException>(exception.InnerException);
    }

    // Building the state writes every event of the history as JSON, as the store would have
    // written it, so an event that cannot be written fails the test even if the state ignores it.
    [Fact]
    public void FailsOnAHistoryWithAnEventThatCannotBeWrittenAsJson()
    {
        var exception = Assert.Throws<ExpectationFailedException>(() => Given(Emit.MeasuringDecider, new Measured(double.NaN)));

        Assert.Equal("Given cannot build the state from the history: The data of an event of the type 'test.account.measured' cannot be written as JSON.", exception.Message);
        var refusal = Assert.IsType<PermanentException>(exception.InnerException);
        Assert.NotNull(refusal.InnerException);
    }

    // A rule that throws is a mistake in the code of the state, which the test sees as it is.
    [Fact]
    public void PassesOnAnExceptionThatARuleThrows()
    {
        var state = new State<Account>(Account.Initial).Evolve<Opened>((_, _) => throw new InvalidOperationException("The rule failed."));
        var decider = Decider.For(state, (Open _, Account _) => (IReadOnlyList<IEvent>)[]);

        var exception = Assert.Throws<InvalidOperationException>(() => Given(decider, new Opened("golo")));

        Assert.Equal("The rule failed.", exception.Message);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => Given((Decider<Open, Account>)null!));
        Assert.Throws<ArgumentNullException>(() => Given(Account.Decider, (IEnumerable<IEvent>)null!));
        Assert.Throws<ArgumentNullException>(() => GivenStored((Decider<Open, Account>)null!));
        Assert.Throws<ArgumentNullException>(() => GivenStored(Account.Decider, (IEnumerable<Event>)null!));
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesAHistoryWithAnEventThatIsNull()
    {
        var exception = Assert.Throws<ArgumentException>(() => Given(Account.Decider, new Opened("golo"), null!));

        Assert.Equal("history", exception.ParamName);
    }

    [Fact]
    public async Task RefusesACommandThatIsNull()
    {
        // The null-forgiving operator passes what a caller without nullable reference types can pass.
        await Assert.ThrowsAsync<ArgumentNullException>(() => Given(Account.Decider).WhenAsync(null!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PassesThenNothingWhenThereIsNothingToDo()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("nobody"), TestContext.Current.CancellationToken);

        decision.ThenNothing();
    }

    [Fact]
    public async Task FailsThenNothingWhenSomethingHappened()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenNothing());

        Assert.Equal("Expected nothing to happen, got 1 event of the type 'test.account.opened'.", exception.Message);
    }

    [Fact]
    public async Task FailsThenNothingWhenTheCommandFailed()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open(""), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenNothing());

        Assert.Equal("Expected nothing to happen, but the command failed with 'ArchitectureKit.PermanentException': No owner was given.", exception.Message);
        Assert.Same(decision.Exception, exception.InnerException);
    }

    [Fact]
    public async Task MatchesTheCategoryOfTheException()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open(""), TestContext.Current.CancellationToken);

        decision.ThenFailed<PermanentException>();
    }

    [Fact]
    public async Task MatchesTheExceptionOfTheDeciderAndItsCategory()
    {
        var decision = await Given(Account.Decider, new Opened("golo")).WhenAsync(new Open("jane"), TestContext.Current.CancellationToken);

        decision
            .ThenFailed<AccountAlreadyOpenException>()
            .ThenFailed<DomainException>()
            .ThenFailed<AccountAlreadyOpenException>(match: exception => exception.Owner == "golo");
    }

    [Fact]
    public async Task TellsTheExceptionsOfADeciderApart()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("mallory"), TestContext.Current.CancellationToken);

        decision.ThenFailed<OwnerBannedException>();
        Assert.Throws<ExpectationFailedException>(() => decision.ThenFailed<AccountAlreadyOpenException>());
    }

    [Fact]
    public async Task FailsThenFailedOnAnotherException()
    {
        var decision = await Given(Account.Decider, new Opened("golo")).WhenAsync(new Open("jane"), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenFailed<OwnerBannedException>());

        Assert.Equal(
            "Expected the command to fail with 'ArchitectureKit.Tests.FixtureTests.OwnerBannedException', but it failed with 'ArchitectureKit.Tests.FixtureTests.AccountAlreadyOpenException': The account is already open, owned by golo.",
            exception.Message);
        Assert.Same(decision.Exception, exception.InnerException);
    }

    [Fact]
    public async Task FailsThenFailedWhenNothingFailed()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenFailed<DomainException>());

        Assert.Equal("Expected the command to fail with 'ArchitectureKit.DomainException', got 1 event of the type 'test.account.opened'.", exception.Message);
        Assert.Null(exception.InnerException);
    }

    [Fact]
    public async Task FailsThenFailedOnTheWrongCategory()
    {
        var decision = await Given(Account.Decider, new Opened("golo")).WhenAsync(new Open("jane"), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenFailed<TransientException>());

        Assert.StartsWith("Expected the command to fail with 'ArchitectureKit.TransientException', but it failed with", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailsThenFailedOnAnExceptionThatDoesNotMatch()
    {
        var decision = await Given(Account.Decider, new Opened("golo")).WhenAsync(new Open("jane"), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenFailed<AccountAlreadyOpenException>(failure => failure.Owner == "jane"));

        Assert.Equal(
            "Expected the command to fail with a matching 'ArchitectureKit.Tests.FixtureTests.AccountAlreadyOpenException', but it failed with 'ArchitectureKit.Tests.FixtureTests.AccountAlreadyOpenException': The account is already open, owned by golo.",
            exception.Message);
        Assert.Same(decision.Exception, exception.InnerException);
    }

    [Fact]
    public async Task ChecksTheStateTheCommandWasDecidedOn()
    {
        var decision = await Given(Account.Decider, new Opened("golo")).WhenAsync(new Open("jane"), TestContext.Current.CancellationToken);
        var isChecked = false;

        decision.ThenState(state =>
        {
            isChecked = true;
            Assert.Equal(new Account(true, "golo"), state);
        });

        Assert.True(isChecked, "ThenState did not run its check.");
    }

    [Fact]
    public async Task RefusesAStateCheckThatIsNull()
    {
        var decision = await Given(Account.Decider, new Opened("golo")).WhenAsync(new Open("jane"), TestContext.Current.CancellationToken);

        // The null-forgiving operator passes what a caller without nullable reference types can pass,
        // and null is typed as an action, since it would bind to the overload that refuses an
        // asynchronous check while compiling otherwise.
        var exception = Assert.Throws<ArgumentNullException>(() => decision.ThenState((Action<Account>)null!));

        Assert.Equal("inspect", exception.ParamName);
    }

    // An asynchronous lambda that is typed as an action, like an async void method, is a check that
    // ThenState does not wait for, so that a test would pass without checking anything, or crash
    // the test host later, without naming the test.
    [Fact]
    public async Task RefusesAnAsynchronousStateCheck()
    {
        var decision = await Given(Account.Decider, new Opened("golo")).WhenAsync(new Open("jane"), TestContext.Current.CancellationToken);
        Action<Account> inspect = async _ => await Task.Yield();

        var exception = Assert.Throws<ArgumentException>(() => decision.ThenState(inspect));

        Assert.Equal("inspect", exception.ParamName);
        Assert.Equal($"{AsynchronousStateCheckText} (Parameter 'inspect')", exception.Message);
    }

    // A lambda that returns a task, whether it is asynchronous or only returns the task of a check,
    // binds to an overload that is obsolete as an error, so that it fails while compiling, rather
    // than pass without checking anything. That overload cannot be called from code, so it is
    // checked by reflection, which shows that it refuses the check all the same.
    [Fact]
    public async Task RefusesAStateCheckThatReturnsATaskWhileCompiling()
    {
        var decision = await Given(Account.Decider, new Opened("golo")).WhenAsync(new Open("jane"), TestContext.Current.CancellationToken);
        var overload = typeof(Decision<Open, Account>).GetMethod("ThenState", [typeof(Func<Account, Task>)]);

        Assert.NotNull(overload);

        var obsolete = overload.GetCustomAttribute<ObsoleteAttribute>();
        Assert.NotNull(obsolete);
        Assert.True(obsolete.IsError);
        Assert.Equal(AsynchronousStateCheckText, obsolete.Message);
        Assert.Equal(EditorBrowsableState.Never, overload.GetCustomAttribute<EditorBrowsableAttribute>()?.State);

        Func<Account, Task> inspect = _ => Task.CompletedTask;
        var exception = Assert.Throws<ArgumentException>(() => overload.Invoke(decision, BindingFlags.DoNotWrapExceptions, binder: null, [inspect], culture: null));

        Assert.Equal("inspect", exception.ParamName);
        Assert.Equal($"{AsynchronousStateCheckText} (Parameter 'inspect')", exception.Message);
    }

    // A lambda that returns a bool, such as one that compares the state, or one that calls a
    // method of it that returns a bool, would bind to the action and drop what it returns, so that
    // the test would pass whatever the state is. It binds to an overload that is obsolete as an
    // error instead, so that it fails while compiling. That overload cannot be called from code, so
    // it is checked by reflection, which shows that it refuses the check all the same.
    [Fact]
    public async Task RefusesAStateCheckThatReturnsABoolWhileCompiling()
    {
        var decision = await Given(Account.Decider, new Opened("golo")).WhenAsync(new Open("jane"), TestContext.Current.CancellationToken);
        var overload = typeof(Decision<Open, Account>).GetMethod("ThenState", [typeof(Func<Account, bool>)]);

        Assert.NotNull(overload);

        var obsolete = overload.GetCustomAttribute<ObsoleteAttribute>();
        Assert.NotNull(obsolete);
        Assert.True(obsolete.IsError);
        Assert.Equal(ReturnedValueText, obsolete.Message);
        Assert.Equal(EditorBrowsableState.Never, overload.GetCustomAttribute<EditorBrowsableAttribute>()?.State);

        Func<Account, bool> inspect = state => state.IsOpen;
        var exception = Assert.Throws<ArgumentException>(() => overload.Invoke(decision, BindingFlags.DoNotWrapExceptions, binder: null, [inspect], culture: null));

        Assert.Equal("inspect", exception.ParamName);
        Assert.Equal($"{ReturnedValueText} (Parameter 'inspect')", exception.Message);
    }

    [Fact]
    public async Task RunsTheUpcastersOfAStoredHistory()
    {
        // The older type has no class any more, so only its stored shape can carry it, which typed
        // events cannot.
        var old = Stored.Event("/account/1", "0", "test.account.opened.v1", JsonNode.Parse("""{"whatever":true}""")!);

        var decision = await GivenStored(Account.Decider, old).WhenAsync(new Open("jane"), TestContext.Current.CancellationToken);

        decision
            .ThenState(state => Assert.Equal("from the old shape", state.Owner))
            .ThenFailed<AccountAlreadyOpenException>();
    }

    [Fact]
    public void FailsOnAStoredHistoryWithAnEventWithoutARule()
    {
        var exception = Assert.Throws<ExpectationFailedException>(() => GivenStored(Account.Decider, Stored.Event("/account/1", "0", new UnheardOf())));

        Assert.StartsWith("GivenStored cannot build the state from the history: ", exception.Message, StringComparison.Ordinal);
        Assert.IsType<PermanentException>(exception.InnerException);
    }

    // The first version kept the owner in the subject alone, so only an upcaster that sees the
    // subject of the event can tell who it is.
    [Fact]
    public async Task HandsTheSubjectOfAStoredEventToTheUpcasters()
    {
        var old = Stored.Event("/account/jane", "0", "test.account.opened.v0", new JsonObject());

        var decision = await GivenStored(Account.Decider, old).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        decision
            .ThenState(state => Assert.Equal("jane", state.Owner))
            .ThenFailed<AccountAlreadyOpenException>(exception => exception.Owner == "jane");
    }

    [Fact]
    public async Task PassesTheMatchersWhenTheEventsMatch()
    {
        var decision = await Given(Emit.Decider).WhenAsync(new Emit([new Opened("golo"), new Opened("jane")]), TestContext.Current.CancellationToken);

        decision
            .ThenSomeEvent(_isOpened)
            .ThenEveryEvent(_isOpened)
            .ThenNoEvent(_isClosed);
    }

    [Fact]
    public async Task SupportsPatternMatchingInTheMatchers()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        decision.ThenSomeEvent(@event => @event is Opened { Owner: "golo" });
    }

    [Fact]
    public async Task FailsTheMatchersWhenNothingMatches()
    {
        var some = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);
        var every = await Given(Emit.Decider).WhenAsync(new Emit([new Opened("golo"), new Closed()]), TestContext.Current.CancellationToken);
        var none = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);
        var empty = await Given(Account.Decider).WhenAsync(new Open("nobody"), TestContext.Current.CancellationToken);

        Assert.Equal(
            "No event matched, got 1 event of the type 'test.account.opened'.",
            Assert.Throws<ExpectationFailedException>(() => some.ThenSomeEvent(_isClosed)).Message);
        Assert.Equal(
            "The event at index 1 did not match; got 2 events of the types 'test.account.opened', 'test.account.closed'.",
            Assert.Throws<ExpectationFailedException>(() => every.ThenEveryEvent(_isOpened)).Message);
        Assert.Equal(
            "The event at index 0 matched, although no event should have; got 1 event of the type 'test.account.opened'.",
            Assert.Throws<ExpectationFailedException>(() => none.ThenNoEvent(_isOpened)).Message);
        Assert.Equal(
            "Expected events, got no events.",
            Assert.Throws<ExpectationFailedException>(() => empty.ThenEveryEvent(_isOpened)).Message);
    }

    [Theory]
    [InlineData("ThenSomeEvent")]
    [InlineData("ThenEveryEvent")]
    [InlineData("ThenNoEvent")]
    public async Task FailsTheMatchersWhenTheCommandFailed(string assertion)
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open(""), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => Check(decision, assertion, _always));

        Assert.Equal("Expected events, but the command failed with 'ArchitectureKit.PermanentException': No owner was given.", exception.Message);
    }

    // Without events, ThenNoEvent would otherwise pass, asserting nothing.
    [Theory]
    [MemberData(nameof(MatchersAndDecisions))]
    public async Task RefusesAMatcherThatIsNullWhateverTheDecisionIs(string assertion, string owner)
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open(owner), TestContext.Current.CancellationToken);

        // The null-forgiving operator passes what a caller without nullable reference types can pass.
        var exception = Assert.Throws<ArgumentNullException>(() => Check(decision, assertion, null!));

        Assert.Equal("match", exception.ParamName);
    }

    [Fact]
    public async Task FailsThenEventsWhenTheCommandFailed()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open(""), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenEvents(new Opened("golo")));

        Assert.Equal("Expected events, but the command failed with 'ArchitectureKit.PermanentException': No owner was given.", exception.Message);
    }

    [Fact]
    public async Task FailsThenEventsOnTheWrongCount()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenEvents(new Opened("golo"), new Closed()));

        Assert.Equal("Expected 2 events, got 1 event of the type 'test.account.opened'.", exception.Message);
    }

    [Fact]
    public async Task FailsThenEventsOnTheWrongType()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenEvents(new Closed()));

        Assert.Equal("The event at index 0 has the type 'test.account.opened', but the type 'test.account.closed' was expected.", exception.Message);
    }

    [Fact]
    public async Task FailsThenEventsOnTheWrongData()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenEvents(new Opened("someone-else")));

        Assert.Equal("""The event at index 0 has the data {"owner":"golo"}, but {"owner":"someone-else"} was expected.""", exception.Message);
    }

    // The data is shown in a message, rather than embedded in HTML, so neither letters nor the
    // characters of HTML are escaped, as in the JSON of a precondition, to keep a name like this one
    // readable.
    [Fact]
    public async Task ShowsTheDataOfThenEventsAsReadableJson()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("M\u00fcller's <Books> & More"), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenEvents(new Opened("M\u00fcller's <Books> \u2013 More")));

        Assert.Equal("The event at index 0 has the data {\"owner\":\"M\u00fcller's <Books> & More\"}, but {\"owner\":\"M\u00fcller's <Books> \u2013 More\"} was expected.", exception.Message);
    }

    // A converter may write raw JSON with an escape that cannot be written again, such as one of a
    // lone surrogate, so such data is shown as the store wrote it, rather than failing the message.
    [Fact]
    public async Task ShowsTheDataOfThenEventsAsWrittenWhenItCannotBeWrittenAgain()
    {
        var decision = await Given(Emit.Decider).WhenAsync(new Emit([new OpenedRaw(new RawJson("\"\\uD800x\""))]), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenEvents(new Opened("y")));

        Assert.Equal("The event at index 0 has the data {\"owner\":\"\\uD800x\"}, but {\"owner\":\"y\"} was expected.", exception.Message);
    }

    // Like the store, ThenEvents compares the type of an event and its data as the store writes it,
    // not the class of the event, so another class that is written the same way is the same event.
    [Fact]
    public async Task ComparesTheTypeAndTheDataAsTheStoreWritesThem()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        decision.ThenEvents(new OpenedInAnotherShape("golo"));
    }

    [Fact]
    public async Task FailsThenEventsWhenTheEventOfTheDeciderCannotBeWrittenAsJson()
    {
        var decision = await Given(Emit.Decider).WhenAsync(new Emit([new Unwritable(() => { })]), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenEvents(new Opened("golo")));

        Assert.Equal(
            "Expected events, but the command failed with 'ArchitectureKit.PermanentException': Refusing to write an event of the type 'test.account.opened' to the subject '/account/1', since its data cannot be written as JSON.",
            exception.Message);
    }

    [Fact]
    public async Task FailsThenEventsWhenTheExpectedEventCannotBeWrittenAsJson()
    {
        var decision = await Given(Emit.Decider).WhenAsync(new Emit([new Opened("golo")]), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenEvents(new Unwritable(() => { })));

        Assert.StartsWith("The expected event at index 0 cannot be written as JSON: ", exception.Message, StringComparison.Ordinal);
        Assert.IsType<NotSupportedException>(exception.InnerException);
    }

    [Fact]
    public async Task SaysSoWhenNothingHappenedAtAll()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("nobody"), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenEvents(new Opened("golo")));

        Assert.Equal("Expected 1 event, got no events.", exception.Message);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesExpectedEventsThatAreNull()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        Assert.Throws<ArgumentNullException>(() => decision.ThenEvents((IEnumerable<IEvent>)null!));
        var exception = Assert.Throws<ArgumentException>(() => decision.ThenEvents(new Opened("golo"), null!));

        Assert.Equal("expected", exception.ParamName);
        Assert.StartsWith("The expected events hold an event that is null.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailsThenEventsOnAnEventWithoutARuleNamingItsType()
    {
        var decision = await Given(Emit.Decider).WhenAsync(new Emit([new UnheardOf()]), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenEvents(new UnheardOf()));

        Assert.Equal(
            "Expected events, but the command failed with 'ArchitectureKit.PermanentException': Refusing to write an event of the type 'test.account.unheardOf' to the subject '/account/1', since the state of the decider has no rule for it and could not read the subject any more.",
            exception.Message);
    }

    [Theory]
    [MemberData(nameof(AssertionsOnEvents))]
    public async Task FailsEveryAssertionOnEventsForAnEventWithoutARule(string assertion)
    {
        var decision = await Given(Emit.Decider).WhenAsync(new Emit([new UnheardOf()]), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => Check(decision, assertion, _never, new UnheardOf()));

        Assert.Contains("'test.account.unheardOf'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefusesAnEventWithoutARuleAsAPermanentFailureAlsoAsTheSecondEvent()
    {
        var decision = await Given(Emit.Decider).WhenAsync(new Emit([new Opened("golo"), new UnheardOf()]), TestContext.Current.CancellationToken);

        decision.ThenFailed<PermanentException>();
        Assert.Empty(decision.Events);
    }

    [Fact]
    public async Task LetsAnEventThroughThatTheStateIgnores()
    {
        var decider = Decider.For<Emit, Account>(Account.State().Ignore<UnheardOf>(), Emit.Decide);

        var decision = await Given(decider).WhenAsync(new Emit([new UnheardOf()]), TestContext.Current.CancellationToken);

        decision.ThenEvents(new UnheardOf());
    }

    [Fact]
    public async Task RefusesAnEventThatCannotBeWrittenAsJsonNamingItsTypeAndTheSubject()
    {
        var decision = await Given(Emit.MeasuringDecider).WhenAsync(new Emit([new Measured(double.NaN)], "/account/2"), TestContext.Current.CancellationToken);

        decision.ThenFailed<PermanentException>(exception =>
            exception.Message == "Refusing to write an event of the type 'test.account.measured' to the subject '/account/2', since its data cannot be written as JSON.");
        Assert.NotNull(decision.Exception?.InnerException);
    }

    [Theory]
    [MemberData(nameof(AssertionsOnEvents))]
    public async Task FailsEveryAssertionOnEventsForAnEventThatCannotBeWrittenAsJson(string assertion)
    {
        var decision = await Given(Emit.MeasuringDecider).WhenAsync(new Emit([new Measured(double.NaN)]), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => Check(decision, assertion, _never, new Measured(double.NaN)));

        Assert.Contains(
            "Refusing to write an event of the type 'test.account.measured' to the subject '/account/1', since its data cannot be written as JSON.",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamesTheFirstEventThatCannotBeWrittenAsJson()
    {
        var measuredFirst = await Given(Emit.MeasuringDecider).WhenAsync(new Emit([new Opened("golo"), new Measured(double.NaN), new Unwritable(() => { })]), TestContext.Current.CancellationToken);
        var unwritableFirst = await Given(Emit.MeasuringDecider).WhenAsync(new Emit([new Opened("golo"), new Unwritable(() => { }), new Measured(double.NaN)]), TestContext.Current.CancellationToken);

        Assert.Equal(
            "Refusing to write an event of the type 'test.account.measured' to the subject '/account/1', since its data cannot be written as JSON.",
            measuredFirst.Exception?.Message);
        Assert.Equal(
            "Refusing to write an event of the type 'test.account.opened' to the subject '/account/1', since its data cannot be written as JSON.",
            unwritableFirst.Exception?.Message);
    }

    // The event without a rule comes second, so it is reported only because the rules of all events
    // are checked before any of them is written as JSON, as the store does.
    [Fact]
    public async Task ChecksTheRulesBeforeWritingAnyEventAsJson()
    {
        var decision = await Given(Emit.MeasuringDecider).WhenAsync(new Emit([new Measured(double.NaN), new UnheardOf()]), TestContext.Current.CancellationToken);

        Assert.Equal(
            "Refusing to write an event of the type 'test.account.unheardOf' to the subject '/account/1', since the state of the decider has no rule for it and could not read the subject any more.",
            decision.Exception?.Message);
    }

    [Fact]
    public async Task LetsEventsThroughWhoseDataCanBeWrittenAsJson()
    {
        IEvent[] events = [new Opened("golo"), new Measured(1.5), new Opened("jane")];

        var decision = await Given(Emit.MeasuringDecider).WhenAsync(new Emit(events), TestContext.Current.CancellationToken);

        decision.ThenEvents(events);
    }

    // The null-forgiving operator passes what a decider of a caller without nullable reference types
    // can return.
    [Fact]
    public async Task RefusesAnEventThatIsNullAsAPermanentFailureNamingTheSubjectAndTheIndex()
    {
        var decision = await Given(Emit.Decider).WhenAsync(new Emit([null!], "/account/2"), TestContext.Current.CancellationToken);

        decision.ThenFailed<PermanentException>(exception =>
            exception.Message == "Refusing to write to the subject '/account/2', since the event at index 0 that the decider returned is null.");
    }

    // The null-forgiving operator passes what a decider of a caller without nullable reference types
    // can return.
    [Theory]
    [MemberData(nameof(AssertionsOnEvents))]
    public async Task FailsEveryAssertionOnEventsForAnEventThatIsNull(string assertion)
    {
        var decision = await Given(Emit.Decider).WhenAsync(new Emit([new Opened("golo"), null!]), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => Check(decision, assertion, _never, new Opened("golo")));

        Assert.Contains("Refusing to write to the subject '/account/1', since the event at index 1 that the decider returned is null.", exception.Message, StringComparison.Ordinal);
    }

    // The null-forgiving operator passes what a decider of a caller without nullable reference types
    // can return.
    [Fact]
    public async Task NamesTheFirstEventThatIsNull()
    {
        var decision = await Given(Emit.Decider).WhenAsync(new Emit([new Opened("golo"), null!, new Opened("jane"), null!]), TestContext.Current.CancellationToken);

        Assert.Equal("Refusing to write to the subject '/account/1', since the event at index 1 that the decider returned is null.", decision.Exception?.Message);
    }

    // The event that is null comes last, so it is reported only because all events are checked for
    // null first, as the store does. The null-forgiving operator passes what a decider of a caller
    // without nullable reference types can return.
    [Fact]
    public async Task ChecksForNullBeforeTheRulesAndWritingAsJson()
    {
        var decision = await Given(Emit.MeasuringDecider).WhenAsync(new Emit([new Measured(double.NaN), new UnheardOf(), null!]), TestContext.Current.CancellationToken);

        Assert.Equal("Refusing to write to the subject '/account/1', since the event at index 2 that the decider returned is null.", decision.Exception?.Message);
    }

    // A decider of a caller without nullable reference types may return null, which decides on no
    // events, as with the store.
    [Fact]
    public async Task TakesNullFromTheDeciderAsNoEvents()
    {
        var decider = Decider.For(Account.State(), (Open _, Account _) => (IReadOnlyList<IEvent>)null!);

        var decision = await Given(decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        decision.ThenNothing();
    }

    // The null-forgiving operator passes what a command of a caller without nullable reference types
    // can declare.
    public static TheoryData<string, Precondition[]> InvalidPreconditions => new()
    {
        { "none", [] },
        { "Unconditionally combined with another one", [Precondition.Unconditionally(), Precondition.OnStateRead()] },
        { "null", [null!] },
    };

    [Theory]
    [MemberData(nameof(InvalidPreconditions))]
    public async Task RefusesPreconditionsThatCannotBeHonoredWithTheExceptionOfTheStore(string name, Precondition[] preconditions)
    {
        _ = name;
        var command = new Open("golo", preconditions);

        var decision = await Given(Account.Decider).WhenAsync(command, TestContext.Current.CancellationToken);

        var refusal = Assert.Throws<PermanentException>(() => Precondition.Check(command));
        decision.ThenFailed<PermanentException>(exception => exception.Message == refusal.Message);
        Assert.Contains(refusal.Message, Assert.Throws<ExpectationFailedException>(() => decision.ThenEvents(new Opened("golo"))).Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AssertionsOnEvents))]
    public async Task FailsEveryAssertionOnEventsForPreconditionsThatCannotBeHonored(string assertion)
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo", [Precondition.Unconditionally(), Precondition.OnStateRead()]), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => Check(decision, assertion, _always, new Opened("golo")));

        Assert.Contains("combines Precondition.Unconditionally() with other preconditions", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DoesNotLetTheDeciderDecideOnACommandItRefuses()
    {
        var isDecided = false;
        var decider = Decider.For(Account.State(), (Open command, Account account) =>
        {
            isDecided = true;
            return Account.Decide(command, account);
        });

        var decision = await Given(decider).WhenAsync(new Open("golo", []), TestContext.Current.CancellationToken);

        decision.ThenFailed<PermanentException>();
        Assert.False(isDecided, "The decider decided on a command that the store refuses before reading.");
    }

    [Fact]
    public async Task RefusesAnIdOfOnEventIdThatIsNotARevisionWithTheExceptionOfTheStore()
    {
        var isDecided = false;
        var decider = Decider.For(Account.State(), (Open command, Account account) =>
        {
            isDecided = true;
            return Account.Decide(command, account);
        });
        var command = new Open("golo", [Precondition.OnEventId("/account/1", "abc")]);

        var decision = await Given(decider).WhenAsync(command, TestContext.Current.CancellationToken);

        var refusal = Assert.Throws<NotARevisionException>(() => Precondition.Check(command));
        decision.ThenFailed<NotARevisionException>(exception => exception.Message == refusal.Message);
        Assert.Throws<ExpectationFailedException>(() => decision.ThenFailed<PermanentException>());
        Assert.False(isDecided, "The decider decided on a command that the store refuses before reading.");
    }

    [Fact]
    public async Task RefusesACommandWithoutASubjectWithTheExceptionOfTheStore()
    {
        // The null-forgiving operator passes what a caller without nullable reference types can pass.
        var command = new Emit([new Opened("golo")], null!);

        var decision = await Given(Emit.Decider).WhenAsync(command, TestContext.Current.CancellationToken);

        decision.ThenFailed<PermanentException>(exception => exception.Message == "The command 'ArchitectureKit.Tests.FixtureTests.Emit' has a subject that is null.");
    }

    public static TheoryData<string, Precondition[]> ValidPreconditions => new()
    {
        { "OnStateRead", [Precondition.OnStateRead()] },
        { "Unconditionally", [Precondition.Unconditionally()] },
        { "OnEventId", [Precondition.OnEventId("/account/1", "0")] },
        { "Require", [Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/account/1"))] },
        { "Require recursively", [Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/account/1", new PreconditionOptions(Recursive: true)))] },
        { "Require and OnStateRead", [Precondition.Require(DatabasePrecondition.IsSubjectPopulatedPrecondition("/account/1")), Precondition.OnStateRead()] },
    };

    [Theory]
    [MemberData(nameof(ValidPreconditions))]
    public async Task LetsTheDeciderDecideOnEveryValidDeclaration(string name, Precondition[] preconditions)
    {
        _ = name;

        var decision = await Given(Account.Decider).WhenAsync(new Open("golo", preconditions), TestContext.Current.CancellationToken);

        decision.ThenEvents(new Opened("golo"));
    }

    [Fact]
    public async Task HandsTheTokenToTheDecider()
    {
        CancellationToken handedOver = default;
        var decider = Decider.For(Account.State(), (Open command, Account account, CancellationToken cancellationToken) =>
        {
            handedOver = cancellationToken;
            return Task.FromResult(Account.Decide(command, account));
        });
        using var source = new CancellationTokenSource();

        var decision = await Given(decider).WhenAsync(new Open("golo"), source.Token);

        decision.ThenEvents(new Opened("golo"));
        Assert.Equal(source.Token, handedOver);
    }

    // A test that is canceled ends, rather than asserting on a decision that was never made.
    [Fact]
    public async Task EndsWhenTheTokenIsCanceledWhileDeciding()
    {
        var decider = Decider.For(Account.State(), async (Open command, Account account, CancellationToken cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Account.Decide(command, account);
        });
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Given(decider).WhenAsync(new Open("golo"), source.Token));
    }

    // A decider that is canceled by something else than the token of the test failed, which the
    // decision holds as it holds any other exception.
    [Fact]
    public async Task HoldsACancellationThatDoesNotComeFromTheToken()
    {
        var decider = Decider.For<Open, Account>(Account.State(), (_, _) => throw new OperationCanceledException("The decider gave up."));

        var decision = await Given(decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        decision.ThenFailed<OperationCanceledException>();
    }

    [Fact]
    public async Task HandsOutTheEventsAndTheExceptionOfTheDecision()
    {
        var decided = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);
        var refused = await Given(Account.Decider).WhenAsync(new Open(""), TestContext.Current.CancellationToken);

        Assert.Equal([new Opened("golo")], decided.Events);
        Assert.Null(decided.Exception);
        Assert.Empty(refused.Events);
        Assert.IsType<PermanentException>(refused.Exception);
    }

    [Fact]
    public async Task ComparesTheDeclaredPreconditions()
    {
        var command = new Open("golo",
        [
            Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/account/1")),
            Precondition.Require(DatabasePrecondition.IsSubjectPopulatedPrecondition("/account/2")),
            Precondition.Require(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/account/3", "9")),
            Precondition.Require(DatabasePrecondition.IsEventQlQueryTruePrecondition("FROM e IN events PROJECT INTO true")),
            Precondition.OnPristineSubject("/account/4"),
            Precondition.OnPopulatedSubject("/account/5"),
            Precondition.OnEventId("/account/6", "9"),
            Precondition.OnStateRead(),
        ]);

        var decision = await Given(Account.Decider).WhenAsync(command, TestContext.Current.CancellationToken);

        decision.ThenPreconditions(
            Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/account/1")),
            Precondition.Require(DatabasePrecondition.IsSubjectPopulatedPrecondition("/account/2")),
            Precondition.Require(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/account/3", "9")),
            Precondition.Require(DatabasePrecondition.IsEventQlQueryTruePrecondition("FROM e IN events PROJECT INTO true")),
            Precondition.OnPristineSubject("/account/4"),
            Precondition.OnPopulatedSubject("/account/5"),
            Precondition.OnEventId("/account/6", "9"),
            Precondition.OnStateRead());
    }

    [Fact]
    public async Task ComparesAnUnconditionalCommand()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo", [Precondition.Unconditionally()]), TestContext.Current.CancellationToken);

        decision.ThenPreconditions(Precondition.Unconditionally());
    }

    // The database checks nothing else for options that leave the check to the subject alone, so
    // they are the same as none.
    [Fact]
    public async Task TakesOptionsThatLeaveACheckToTheSubjectAloneAsNone()
    {
        var alone = new PreconditionOptions(Recursive: false);
        var command = new Open("golo",
        [
            Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/account/1", alone)),
            Precondition.Require(DatabasePrecondition.IsSubjectPopulatedPrecondition("/account/2", alone)),
            Precondition.Require(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/account/3", "9", alone)),
        ]);

        var decision = await Given(Account.Decider).WhenAsync(command, TestContext.Current.CancellationToken);

        decision.ThenPreconditions(
            Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/account/1")),
            Precondition.Require(DatabasePrecondition.IsSubjectPopulatedPrecondition("/account/2")),
            Precondition.Require(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/account/3", "9")));
    }

    // A command that the store refuses still declares what it declares, which a test may check.
    [Fact]
    public async Task ReportsWhatACommandDeclaresEvenIfItIsRefused()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo", []), TestContext.Current.CancellationToken);

        decision.ThenPreconditions();
    }

    [Fact]
    public async Task FailsThenPreconditionsOnTheWrongCount()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo", []), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenPreconditions(Precondition.OnPristineSubject("/account/1")));

        Assert.Equal("Expected 1 precondition, got none.", exception.Message);
    }

    [Fact]
    public async Task ShowsThePreconditionsWhenTheCountIsWrong()
    {
        var command = new Open("golo", [Precondition.Require(DatabasePrecondition.IsSubjectPopulatedPrecondition("/account/1")), Precondition.OnStateRead()]);

        var decision = await Given(Account.Decider).WhenAsync(command, TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenPreconditions(Precondition.OnPristineSubject("/account/1")));
        Assert.Equal(
            """Expected 1 precondition, got 2: Precondition.Require({"type":"isSubjectPopulated","payload":{"subject":"/account/1"}}), Precondition.OnStateRead().""",
            exception.Message);
    }

    [Fact]
    public async Task FailsThenPreconditionsOnTheWrongContent()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo", [Precondition.OnPristineSubject("/account/1")]), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenPreconditions(Precondition.OnPristineSubject("/account/other")));

        Assert.Equal(
            """The precondition at index 0 is Precondition.Require({"type":"isSubjectPristine","payload":{"subject":"/account/1"}}), but Precondition.Require({"type":"isSubjectPristine","payload":{"subject":"/account/other"}}) was expected.""",
            exception.Message);
    }

    public static TheoryData<string, Precondition, Precondition> PreconditionsThatDiffer => new()
    {
        { "a populated subject where a pristine one is expected", Precondition.OnPopulatedSubject("/account/1"), Precondition.OnPristineSubject("/account/1") },
        { "a pristine subject where a populated one is expected", Precondition.OnPristineSubject("/account/1"), Precondition.OnPopulatedSubject("/account/1") },
        { "a pristine subject where a recursively pristine one is expected", Precondition.OnPristineSubject("/account/1"), Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/account/1", new PreconditionOptions(Recursive: true))) },
        { "a recursively pristine subject where a pristine one is expected", Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/account/1", new PreconditionOptions(Recursive: true))), Precondition.OnPristineSubject("/account/1") },
        { "a populated subject where a recursively populated one is expected", Precondition.OnPopulatedSubject("/account/1"), Precondition.Require(DatabasePrecondition.IsSubjectPopulatedPrecondition("/account/1", new PreconditionOptions(Recursive: true))) },
        { "a recursively populated subject where a populated one is expected", Precondition.Require(DatabasePrecondition.IsSubjectPopulatedPrecondition("/account/1", new PreconditionOptions(Recursive: true))), Precondition.OnPopulatedSubject("/account/1") },
        { "a revision where a recursive one is expected", Precondition.OnEventId("/account/1", "7"), Precondition.Require(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/account/1", "7", new PreconditionOptions(Recursive: true))) },
        { "a recursive revision where one of the subject alone is expected", Precondition.Require(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/account/1", "7", new PreconditionOptions(Recursive: true))), Precondition.OnEventId("/account/1", "7") },
    };

    [Theory]
    [MemberData(nameof(PreconditionsThatDiffer))]
    public async Task FailsThenPreconditionsOnAPreconditionThatDiffersNamingBoth(string name, Precondition declared, Precondition expected)
    {
        _ = name;

        var decision = await Given(Account.Decider).WhenAsync(new Open("golo", [declared]), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenPreconditions(expected));
        Assert.Equal($"The precondition at index 0 is {declared}, but {expected} was expected.", exception.Message);
        decision.ThenPreconditions(declared);
    }

    // The null-forgiving operator passes what a command of a caller without nullable reference types
    // can declare.
    [Fact]
    public async Task ShowsADeclaredPreconditionThatIsNull()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo", [null!]), TestContext.Current.CancellationToken);

        var exception = Assert.Throws<ExpectationFailedException>(() => decision.ThenPreconditions(Precondition.Unconditionally()));

        Assert.Equal("The precondition at index 0 is null, but Precondition.Unconditionally() was expected.", exception.Message);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesExpectedPreconditionsThatAreNull()
    {
        var decision = await Given(Account.Decider).WhenAsync(new Open("golo"), TestContext.Current.CancellationToken);

        Assert.Throws<ArgumentNullException>(() => decision.ThenPreconditions((IEnumerable<Precondition>)null!));
        var exception = Assert.Throws<ArgumentException>(() => decision.ThenPreconditions(Precondition.OnStateRead(), null!));

        Assert.Equal("expected", exception.ParamName);
        Assert.StartsWith("The expected preconditions hold a precondition that is null.", exception.Message, StringComparison.Ordinal);
    }

    // xUnit reports an exception whose type implements an interface named IAssertionException, from
    // whatever namespace, as a failed assertion rather than as an error, without the package
    // depending on xUnit.
    [Fact]
    public void FailsATestAsAnAssertionDoesInXunit()
    {
        Assert.Contains(typeof(ExpectationFailedException).GetInterfaces(), type => type.Name == "IAssertionException");
    }

    private static void Check<TCommand, TState>(Decision<TCommand, TState> decision, string assertion, Func<IEvent, bool> matches, params IEvent[] expected)
        where TCommand : ICommand
    {
        switch (assertion)
        {
            case "ThenEvents":
                decision.ThenEvents(expected);
                break;
            case "ThenNothing":
                decision.ThenNothing();
                break;
            case "ThenSomeEvent":
                decision.ThenSomeEvent(matches);
                break;
            case "ThenEveryEvent":
                decision.ThenEveryEvent(matches);
                break;
            case "ThenNoEvent":
                decision.ThenNoEvent(matches);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(assertion), assertion, "There is no such assertion.");
        }
    }

    public sealed record Account(bool IsOpen, string? Owner)
    {
        public static Account Initial { get; } = new(false, null);

        public static Decider<Open, Account> Decider { get; } = ArchitectureKit.Decider.For<Open, Account>(State(), Decide);

        public static State<Account> State() =>
            new State<Account>(Initial)
                .Evolve<Opened>((_, opened) => new Account(true, opened.Owner))
                .Evolve<Closed>((account, _) => account with { IsOpen = false })
                .UpcastWith(new Upcasters()
                    .Upcast("test.account.opened.v1", @event =>
                    [
                        @event with { Type = Opened.EventType, Data = JsonNode.Parse("""{"owner":"from the old shape"}""")! },
                    ])

                    // The first version named no owner, since the ID of an account was its owner, as
                    // in /account/jane.
                    .Upcast("test.account.opened.v0", @event =>
                    [
                        @event with { Type = Opened.EventType, Data = new JsonObject { ["owner"] = @event.Subject["/account/".Length..] } },
                    ]));

        public static IReadOnlyList<IEvent> Decide(Open command, Account account)
        {
            if (account.IsOpen)
            {
                throw new AccountAlreadyOpenException(account.Owner ?? string.Empty);
            }

            return command.Owner switch
            {
                "mallory" => throw new OwnerBannedException(command.Owner),
                "" => throw new PermanentException("No owner was given."),

                // Nothing to do, and nothing wrong either.
                "nobody" => [],

                _ => [new Opened(command.Owner)],
            };
        }
    }

    // Declares OnStateRead unless it is given other preconditions, so that the tests that are not
    // about preconditions need not say so.
    public sealed record Open(string Owner, IReadOnlyList<Precondition>? DeclaredPreconditions = null) : ICommand
    {
        public string Subject => "/account/1";

        public IReadOnlyList<Precondition> Preconditions => DeclaredPreconditions ?? [Precondition.OnStateRead()];
    }

    // Emits exactly the events it is handed, which is how the tests reach what the kit refuses.
    public sealed record Emit(IReadOnlyList<IEvent> Events, string Subject = "/account/1") : ICommand
    {
        public static Decider<Emit, Account> Decider { get; } = ArchitectureKit.Decider.For<Emit, Account>(Account.State(), Decide);

        // Ignores Measured as well, so that its rules let every event of the tests through except
        // UnheardOf.
        public static Decider<Emit, Account> MeasuringDecider { get; } = ArchitectureKit.Decider.For<Emit, Account>(Account.State().Ignore<Measured>(), Decide);

        public IReadOnlyList<Precondition> Preconditions => [Precondition.Unconditionally()];

        public static IReadOnlyList<IEvent> Decide(Emit command, Account account) => command.Events;
    }

    public sealed record Opened(string Owner) : IEvent<Opened>
    {
        public static string EventType => "test.account.opened";
    }

    // The same event as Opened, in a class of its own.
    public sealed record OpenedInAnotherShape(string Owner) : IEvent<OpenedInAnotherShape>
    {
        public static string EventType => "test.account.opened";
    }

    public sealed record Closed : IEvent<Closed>
    {
        public static string EventType => "test.account.closed";
    }

    public sealed record UnheardOf : IEvent<UnheardOf>
    {
        public static string EventType => "test.account.unheardOf";
    }

    // System.Text.Json writes no NaN by default, so this event cannot be written with one.
    public sealed record Measured(double Value) : IEvent<Measured>
    {
        public static string EventType => "test.account.measured";
    }

    // Has the type of Opened, with an owner that is written as raw JSON, as a converter may do.
    public sealed record OpenedRaw(RawJson Owner) : IEvent<OpenedRaw>
    {
        public static string EventType => "test.account.opened";
    }

    [JsonConverter(typeof(RawJsonConverter))]
    public sealed record RawJson(string Json);

    public sealed class RawJsonConverter : JsonConverter<RawJson>
    {
        public override RawJson Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new(JsonElement.ParseValue(ref reader).GetRawText());

        public override void Write(Utf8JsonWriter writer, RawJson value, JsonSerializerOptions options) => writer.WriteRawValue(value.Json);
    }

    // Has the type of Opened, but System.Text.Json writes no delegates, so it cannot be written.
    public sealed record Unwritable(Action Callback) : IEvent<Unwritable>
    {
        public static string EventType => "test.account.opened";
    }

    public sealed class AccountAlreadyOpenException(string owner) : DomainException($"The account is already open, owned by {owner}.")
    {
        public string Owner { get; } = owner;
    }

    public sealed class OwnerBannedException(string owner) : DomainException($"The owner {owner} is banned.");
}
