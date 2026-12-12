using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.DependencyInjection;
using EventSourcingDb;
using EventSourcingDb.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Xunit;

namespace ArchitectureKit.Tests;

public class DependencyInjectionTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private static readonly State<int> _countState = new State<int>(0).Evolve<BookBorrowed>((count, _) => count + 1);

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => ArchitectureKit.DependencyInjection.ServiceCollectionExtensions.AddArchitectureKit(null!, Configuration([])));
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddArchitectureKit(null!));
    }

    [Fact]
    public void ReturnsTheServicesToGoOnWith()
    {
        var services = new ServiceCollection();

        Assert.Same(services, services.AddArchitectureKit(Configuration([])));
    }

    [Fact]
    public async Task RegistersAStoreThatWritesWithTheSourceOfTheOptions()
    {
        await using var provider = Provider(new() { ["ArchitectureKit:Source"] = Source });
        var store = provider.GetRequiredService<Store>();
        var subject = UniqueNames.Subject("dependency-injection");
        var decider = Decider.For(_countState, (BorrowBook _, int _) => (IReadOnlyList<IEvent>)[new BookBorrowed()]);

        var written = await store.ExecuteAsync(decider, new BorrowBook(subject), TestContext.Current.CancellationToken);

        Assert.Equal(Source, Assert.Single(written).Source);
        Assert.Equal(1, await store.LoadAsync(_countState, subject, TestContext.Current.CancellationToken));
    }

    // A store that was built anew for every scope would start with an empty state cache each time.
    [Fact]
    public async Task RegistersTheStoreOnce()
    {
        await using var provider = Provider(new() { ["ArchitectureKit:Source"] = Source });
        await using var scope = provider.CreateAsyncScope();

        Assert.Same(provider.GetRequiredService<Store>(), scope.ServiceProvider.GetRequiredService<Store>());
    }

    // An application may ask for the runs whether it registers a projection or not, such as one
    // that registers its projections only under some condition, so they are there without one.
    [Fact]
    public async Task RegistersRunsThatAreEmptyWithoutAnyProjection()
    {
        await using var provider = Provider(new() { ["ArchitectureKit:Source"] = Source });

        Assert.Empty(provider.GetRequiredService<ProjectionRuns>());
    }

    // The runs that a projection is started into have to be the ones the application reads, in
    // whichever order the store and the projections are registered.
    [Fact]
    public void RegistersTheRunsOnceAlongsideTheProjections()
    {
        var configuration = Configuration(new() { ["ArchitectureKit:Source"] = Source });
        var storeFirst = new ServiceCollection();
        storeFirst.AddArchitectureKit(configuration);
        storeFirst.AddProjection(Subjects.Exact("/books"), _ => Projection.From((_, _) => Task.CompletedTask));
        var projectionFirst = new ServiceCollection();
        projectionFirst.AddProjection(Subjects.Exact("/books"), _ => Projection.From((_, _) => Task.CompletedTask));
        projectionFirst.AddArchitectureKit(configuration);

        Assert.Single(storeFirst, service => service.ServiceType == typeof(ProjectionRuns));
        Assert.Single(projectionFirst, service => service.ServiceType == typeof(ProjectionRuns));
    }

    [Fact]
    public async Task BindsTheOptionsFromTheSectionArchitectureKit()
    {
        await using var provider = Provider(new()
        {
            ["ArchitectureKit:Source"] = Source,
            ["ArchitectureKit:MaxCachedSubjects"] = "100",
            ["ArchitectureKit:ConflictRetries"] = "3",
            ["ArchitectureKit:IsHashVerificationEnabled"] = "true",
            ["ArchitectureKit:SignatureVerificationKey"] = Convert.ToBase64String(database.VerificationKey),
            ["ArchitectureKit:InitialReconnectDelay"] = "00:00:02",
            ["ArchitectureKit:MaxReconnectDelay"] = "00:05:00",
        });

        var options = provider.GetRequiredService<IOptions<ArchitectureKitOptions>>().Value;

        Assert.Equal(Source, options.Source);
        Assert.Equal(100, options.MaxCachedSubjects);
        Assert.Equal(3, options.ConflictRetries);
        Assert.True(options.IsHashVerificationEnabled);
        Assert.Equal(database.VerificationKey, options.SignatureVerificationKey);
        Assert.Equal(TimeSpan.FromSeconds(2), options.InitialReconnectDelay);
        Assert.Equal(TimeSpan.FromMinutes(5), options.MaxReconnectDelay);
    }

    [Fact]
    public async Task ConfiguresTheOptionsAfterTheyAreBound()
    {
        await using var provider = Provider(
            new() { ["ArchitectureKit:Source"] = Source, ["ArchitectureKit:ConflictRetries"] = "3" },
            options => options.ConflictRetries = 5);

        Assert.Equal(5, provider.GetRequiredService<IOptions<ArchitectureKitOptions>>().Value.ConflictRetries);
    }

    [Fact]
    public async Task VerifiesTheSignaturesWithTheKeyOfTheOptions()
    {
        var subject = UniqueNames.Subject("dependency-injection");
        var decider = Decider.For(_countState, (BorrowBook _, int _) => (IReadOnlyList<IEvent>)[new BookBorrowed()]);
        await new Store(database.Client, Source).ExecuteAsync(decider, new BorrowBook(subject), TestContext.Current.CancellationToken);

        await using var provider = Provider(new()
        {
            ["ArchitectureKit:Source"] = Source,
            ["ArchitectureKit:SignatureVerificationKey"] = Convert.ToBase64String(TestKeys.AnotherVerificationKey),
        });

        await Assert.ThrowsAsync<UnverifiedException>(() => provider.GetRequiredService<Store>().LoadAsync(_countState, subject, TestContext.Current.CancellationToken));
    }

    public static TheoryData<string, string, string> InvalidOptions => new()
    {
        { "MaxCachedSubjects", "-1", "The option MaxCachedSubjects needs a number of subjects that is not negative, not -1." },
        { "ConflictRetries", "-1", "The option ConflictRetries needs a number of retries that is not negative, not -1." },
        { "SignatureVerificationKey", Convert.ToBase64String(new byte[32]), "The option SignatureVerificationKey needs an Ed25519 public key in the PKIX format." },
        { "InitialReconnectDelay", "00:00:00", "The option InitialReconnectDelay needs a delay that is positive, not 00:00:00." },
        { "MaxReconnectDelay", "00:00:00.5", "The option MaxReconnectDelay needs a delay that is not below the one of the option InitialReconnectDelay, 00:00:01, not 00:00:00.5000000." },
        { "MaxReconnectDelay", "60.00:00:00", "The option MaxReconnectDelay needs a delay of at most 49.17:02:47.2940000, not 60.00:00:00." },
    };

    [Theory]
    [MemberData(nameof(InvalidOptions))]
    public async Task RefusesInvalidOptionsOnStartWithTheMessageOfTheStore(string option, string value, string message)
    {
        await using var provider = Provider(new() { ["ArchitectureKit:Source"] = Source, [$"ArchitectureKit:{option}"] = value });

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(provider));

        Assert.Equal([message], exception.Failures);
    }

    [Fact]
    public async Task RefusesOptionsThatContradictEachOtherOnStart()
    {
        await using var provider = Provider(new()
        {
            ["ArchitectureKit:Source"] = Source,
            ["ArchitectureKit:IsHashVerificationEnabled"] = "false",
            ["ArchitectureKit:SignatureVerificationKey"] = Convert.ToBase64String(database.VerificationKey),
        });

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(provider));

        Assert.Equal(
            ["The option IsHashVerificationEnabled cannot be turned off while the option SignatureVerificationKey is set, since checking a signature includes checking the hash."],
            exception.Failures);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task RefusesOptionsWithoutASourceOnStart(string? source)
    {
        await using var provider = Provider(new() { ["ArchitectureKit:Source"] = source });

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(provider));

        Assert.Equal(["The option Source needs the source of the events the store writes."], exception.Failures);
    }

    // The client checks its own options when the application starts as well, so that an
    // application without the address of the database does not start, rather than fail every
    // request as a transient failure, which a projection would try again forever.
    [Fact]
    public async Task RefusesToStartWithoutTheOptionsOfTheClient()
    {
        var configuration = Configuration(new() { ["ArchitectureKit:Source"] = Source });
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEventSourcingDb(configuration);
        services.AddArchitectureKit(configuration);

        await using var provider = services.BuildServiceProvider();

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => ValidateOnStartAsync(provider));

        Assert.Equal(typeof(EventSourcingDbOptions), exception.OptionsType);
    }

    // A client that the container resolves is a typed HttpClient, which must not be held on to, so
    // that the handlers below it can be renewed, for example to follow a change of DNS.
    [Fact]
    public async Task GetsAClientFromTheContainerForEveryRequest()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events([]));
        var clients = 0;
        var services = new ServiceCollection();
        services.AddTransient<IClient>(_ =>
        {
            Interlocked.Increment(ref clients);
            return fakeDatabase.CreateClient();
        });
        services.AddArchitectureKit(Configuration(new() { ["ArchitectureKit:Source"] = Source }));
        await using var provider = services.BuildServiceProvider();

        var store = provider.GetRequiredService<Store>();
        Assert.Equal(0, clients);

        await store.LoadAsync(_countState, "/books/42", TestContext.Current.CancellationToken);
        await store.LoadAsync(_countState, "/books/42", TestContext.Current.CancellationToken);
        Assert.Equal(2, clients);
    }

    // A container without a client is a mistake of the application, which waiting does not mend, so
    // a write must not report it as a transient failure of the database, and fails as a read does.
    [Fact]
    public async Task FailsAWriteWithoutAClientInTheContainerAsAReadDoes()
    {
        var services = new ServiceCollection();
        services.AddArchitectureKit(Configuration(new() { ["ArchitectureKit:Source"] = Source }));
        await using var provider = services.BuildServiceProvider();
        var store = provider.GetRequiredService<Store>();

        var reading = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.LoadAsync(_countState, "/books/42", TestContext.Current.CancellationToken));
        var writing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.WriteAsync([new EventOn("/books/42", new BookBorrowed())], [Precondition.Unconditionally()], TestContext.Current.CancellationToken));

        Assert.Equal(reading.Message, writing.Message);
    }

    [Fact]
    public async Task HandsTheStoreTheLoggerOfTheContainer()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var services = new ServiceCollection();
        services.AddFakeLogging();
        services.AddTransient<IClient>(_ => new UnreachableDatabase().CreateClient());
        services.AddArchitectureKit(Configuration(new() { ["ArchitectureKit:Source"] = Source }));
        await using var provider = services.BuildServiceProvider();
        var logs = provider.GetFakeLogCollector();

        var run = provider.GetRequiredService<Store>()
            .StartProjection(Subjects.Exact("/books"), Projection.From((_, _) => Task.CompletedTask), cancellationToken: cancellation.Token);
        await Eventually.HoldsAsync(() => logs.Count > 0);

        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(typeof(Store).FullName, logs.LatestRecord.Category);
        Assert.Equal(LogLevel.Warning, logs.LatestRecord.Level);
    }

    // Checks the options as the host does when the application starts. .NET 11 does that
    // asynchronously, and marks the synchronous way of .NET 10 as obsolete.
    private static async Task ValidateOnStartAsync(IServiceProvider provider)
    {
#if NET11_0_OR_GREATER
        await provider.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);
#else
        provider.GetRequiredService<IStartupValidator>().Validate();
        await Task.CompletedTask;
#endif
    }

    private ServiceProvider Provider(Dictionary<string, string?> settings, Action<ArchitectureKitOptions>? configureOptions = null)
    {
        settings["EventSourcingDb:BaseUrl"] = database.BaseUrl.ToString();
        settings["EventSourcingDb:ApiToken"] = database.ApiToken;

        var configuration = Configuration(settings);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEventSourcingDb(configuration);
        services.AddArchitectureKit(configuration, configureOptions);

        return services.BuildServiceProvider();
    }

    private static IConfiguration Configuration(Dictionary<string, string?> settings) => new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

    public sealed record BorrowBook(string Subject) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions => [Precondition.OnStateRead()];
    }

    public sealed record BookBorrowed : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.dependency-injection.book-borrowed";
    }
}
