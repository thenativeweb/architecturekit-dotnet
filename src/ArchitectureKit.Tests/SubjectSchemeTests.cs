using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class SubjectSchemeTests(DatabaseFixture database)
{
    private const string Workshops = "/tenant/{tenant}/workshop/{workshop}";

    private const string AllowedCharacters = "A-Z, a-z, 0-9, underscores, and hyphens";

    // The characters that EventSourcingDB allows in a segment of a subject.
    private const string DatabaseCharacters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-";

    [Fact]
    public void BuildsAndMatches()
    {
        var scheme = new SubjectScheme(Workshops);

        var subject = scheme.Build("acme", "go-cqrs");
        Assert.Equal("/tenant/acme/workshop/go-cqrs", subject);

        Assert.True(scheme.TryMatch(subject, out var values));
        Assert.Equal(new Dictionary<string, string> { ["tenant"] = "acme", ["workshop"] = "go-cqrs" }, values);
    }

    [Fact]
    public void BuildsAndMatchesWithoutPlaceholders()
    {
        var scheme = new SubjectScheme("/system/health");

        Assert.Equal("/system/health", scheme.Build());
        Assert.True(scheme.TryMatch("/system/health", out var values));
        Assert.Empty(values);
    }

    [Fact]
    public void ReportsItsPlaceholdersWithoutLettingThemBeChanged()
    {
        var scheme = new SubjectScheme(Workshops);

        Assert.Equal(["tenant", "workshop"], scheme.Placeholders);

        var placeholders = Assert.IsAssignableFrom<IList<string>>(scheme.Placeholders);
        Assert.Throws<NotSupportedException>(() => placeholders[0] = "tampered");
        Assert.Equal("tenant", scheme.Placeholders[0]);
    }

    [Theory]
    [InlineData("tenant/acme/workshop/go-cqrs")]
    [InlineData("/tenant/acme/workshop")]
    [InlineData("/tenant/acme/workshop/go-cqrs/more")]
    [InlineData("/client/acme/workshop/go-cqrs")]
    [InlineData("/tenant/acme/workshop/")]
    [InlineData("/tenant/acme/workshop/go.cqrs")]
    [InlineData("")]
    public void RejectsSubjectsThatDoNotFit(string subject)
    {
        var scheme = new SubjectScheme(Workshops);

        Assert.False(scheme.TryMatch(subject, out var values));
        Assert.Null(values);
    }

    [Theory]
    [InlineData("workshop/{id}", "The subject pattern 'workshop/{id}' must start with a slash.")]
    [InlineData("", "The subject pattern '' must start with a slash.")]
    [InlineData("/", "The subject pattern '/' has an empty segment.")]
    [InlineData("/workshop//{id}", "The subject pattern '/workshop//{id}' has an empty segment.")]
    [InlineData("/workshop/", "The subject pattern '/workshop/' has an empty segment.")]
    [InlineData("/a/{id}/b/{id}", "The subject pattern '/a/{id}/b/{id}' uses the placeholder 'id' twice.")]
    [InlineData("/workshop/{}", "The subject pattern '/workshop/{}' has an unnamed placeholder.")]
    [InlineData("/{}", "The subject pattern '/{}' has an unnamed placeholder.")]
    public void RefusesAMalformedPattern(string pattern, string message)
    {
        AssertRefused(() => new SubjectScheme(pattern), "pattern", message);
    }

    [Theory]
    [InlineData("/books.v2/{book}", "books.v2")]
    [InlineData("/my books/{book}", "my books")]
    [InlineData("/bücher/{book}", "bücher")]
    [InlineData("/../{book}", "..")]
    public void NamesWhatIsWrongWithALiteral(string pattern, string segment)
    {
        AssertRefused(
            () => new SubjectScheme(pattern),
            "pattern",
            $"The segment '{segment}' in the subject pattern '{pattern}' may only contain {AllowedCharacters}.");
    }

    // A placeholder is a whole segment in a single pair of braces, so a brace anywhere else is a
    // mistake, which says more than the characters.
    [Theory]
    [InlineData("/workshop/pre{id}", "pre{id}")]
    [InlineData("/workshop/{id", "{id")]
    [InlineData("/{a}}", "{a}}")]
    [InlineData("/{{a}}", "{{a}}")]
    [InlineData("/{a{b}", "{a{b}")]
    [InlineData("/{a}{b}", "{a}{b}")]
    [InlineData("/{}}", "{}}")]
    [InlineData("/{{}", "{{}")]
    [InlineData("/{a}b", "{a}b")]
    [InlineData("/{", "{")]
    [InlineData("/}", "}")]
    [InlineData("/a}", "a}")]
    public void NamesAMalformedSegment(string pattern, string segment)
    {
        AssertRefused(() => new SubjectScheme(pattern), "pattern", $"The segment '{segment}' in the subject pattern '{pattern}' is malformed.");
    }

    [Theory]
    [InlineData("/{a b}", "a b")]
    [InlineData("/{ä}", "ä")]
    [InlineData("/{.}", ".")]
    [InlineData("/x/{*}", "*")]
    [InlineData("/books/{book.id}", "book.id")]
    public void NamesWhatIsWrongWithAPlaceholder(string pattern, string placeholder)
    {
        AssertRefused(
            () => new SubjectScheme(pattern),
            "pattern",
            $"The placeholder '{placeholder}' in the subject pattern '{pattern}' may only contain {AllowedCharacters}.");
    }

    // A message may end up in a log, so what it quotes cannot start a line of its own.
    [Fact]
    public void QuotesControlCharactersInAMessage()
    {
        AssertRefused(
            () => new SubjectScheme("/books\n/{book}"),
            "pattern",
            $"The segment 'books\\n' in the subject pattern '/books\\n/{{book}}' may only contain {AllowedCharacters}.");
    }

    [Fact]
    public void AcceptsPlaceholderNamesWithEveryCharacterTheDatabaseAllows()
    {
        var scheme = new SubjectScheme("/tenant/{Tenant_2}/agreements/{license-agreement}/{_}/{-}/{0}");

        Assert.Equal(["Tenant_2", "license-agreement", "_", "-", "0"], scheme.Placeholders);

        var subject = scheme.Build("acme", "42", "a", "b", "c");
        Assert.Equal("/tenant/acme/agreements/42/a/b/c", subject);

        Assert.True(scheme.TryMatch(subject, out var values));
        Assert.Equal(
            new Dictionary<string, string> { ["Tenant_2"] = "acme", ["license-agreement"] = "42", ["_"] = "a", ["-"] = "b", ["0"] = "c" },
            values);

        Assert.True(scheme.TryGetValue(subject, "license-agreement", out var agreement));
        Assert.Equal("42", agreement);

        Assert.Equal([DatabaseCharacters], new SubjectScheme($"/{{{DatabaseCharacters}}}").Placeholders);
    }

    [Theory]
    [InlineData("user")]
    [InlineData("todo")]
    [InlineData("customer")]
    [InlineData("license-agreement")]
    [InlineData("master-agreement")]
    [InlineData("migration-ticket")]
    [InlineData("trial-license")]
    [InlineData("instance")]
    [InlineData("hour")]
    [InlineData("access")]
    [InlineData("key")]
    public void AcceptsThePlaceholderNamesThatApplicationsUse(string name)
    {
        var scheme = new SubjectScheme($"/things/{{{name}}}");

        Assert.True(scheme.TryGetValue(scheme.Build("42"), name, out var value));
        Assert.Equal("42", value);
    }

    [Fact]
    public void AcceptsLiteralsWithEveryCharacterTheDatabaseAllows()
    {
        var scheme = new SubjectScheme("/Tenant_2/{tenant}/work-shop/{workshop}");

        var subject = scheme.Build("acme", "42");
        Assert.Equal("/Tenant_2/acme/work-shop/42", subject);

        Assert.True(scheme.TryMatch(subject, out var values));
        Assert.Equal(new Dictionary<string, string> { ["tenant"] = "acme", ["workshop"] = "42" }, values);
        Assert.Equal("/Tenant_2", scheme.Root);
    }

    // What Check returns may reach the caller of an API, so it names only the placeholder, while
    // what Build throws is for the developer, so it names the pattern as well.
    [Theory]
    [InlineData(
        new[] { "acme" },
        "The subject needs 2 value(s), but got 1.",
        "The subject pattern '/tenant/{tenant}/workshop/{workshop}' needs 2 value(s), but got 1.")]
    [InlineData(
        new[] { "acme", "go-cqrs", "more" },
        "The subject needs 2 value(s), but got 3.",
        "The subject pattern '/tenant/{tenant}/workshop/{workshop}' needs 2 value(s), but got 3.")]
    [InlineData(
        new[] { "", "go-cqrs" },
        "The value for 'tenant' must not be empty.",
        "The value for 'tenant' in the subject pattern '/tenant/{tenant}/workshop/{workshop}' must not be empty.")]
    [InlineData(
        new[] { "acme", "go/cqrs" },
        "The value 'go/cqrs' for 'workshop' may only contain A-Z, a-z, 0-9, underscores, and hyphens.",
        "The value 'go/cqrs' for 'workshop' in the subject pattern '/tenant/{tenant}/workshop/{workshop}' may only contain A-Z, a-z, 0-9, underscores, and hyphens.")]
    public void NamesOnlyThePlaceholderWhenItChecksButThePatternWhenItBuilds(string[] values, string problem, string message)
    {
        var scheme = new SubjectScheme(Workshops);

        Assert.Equal(problem, scheme.Check(values));
        AssertRefused(() => scheme.Build(values), "values", message);

        Assert.False(scheme.TryBuild(values, out var subject, out var tried));
        Assert.Null(subject);
        Assert.Equal(problem, tried);
    }

    [Fact]
    public void ChecksAndTriesToBuildValuesThatFit()
    {
        var scheme = new SubjectScheme(Workshops);

        Assert.Null(scheme.Check("acme", "go-cqrs"));

        Assert.True(scheme.TryBuild(["acme", "go-cqrs"], out var subject, out var problem));
        Assert.Equal("/tenant/acme/workshop/go-cqrs", subject);
        Assert.Null(problem);
    }

    // A value that comes from outside may be missing altogether, which is the same mistake as an
    // empty one for the caller. The null-forgiving operator passes what a caller without nullable
    // reference types can pass.
    [Fact]
    public void TakesAMissingValueForAnEmptyOne()
    {
        var scheme = new SubjectScheme("/workshop/{workshop}");
        string[] values = [null!];

        Assert.Equal("The value for 'workshop' must not be empty.", scheme.Check(values));
    }

    [Theory]
    [InlineData("a.b")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("with space")]
    [InlineData("ümlaut")]
    [InlineData("a:b")]
    [InlineData("a@b")]
    [InlineData("a~b")]
    [InlineData("*")]
    [InlineData("a?b")]
    [InlineData("a#b")]
    [InlineData("a%2Fb")]
    [InlineData("a,b")]
    [InlineData("with/slash")]
    public void RefusesValuesWithCharactersTheDatabaseDoesNotAllow(string value)
    {
        var scheme = new SubjectScheme("/workshop/{workshop}");

        Assert.Equal($"The value '{value}' for 'workshop' may only contain {AllowedCharacters}.", scheme.Check(value));
        AssertRefused(
            () => scheme.Build(value),
            "values",
            $"The value '{value}' for 'workshop' in the subject pattern '/workshop/{{workshop}}' may only contain {AllowedCharacters}.");
    }

    [Theory]
    [InlineData("a\nb", "a\\nb")]
    [InlineData("a\u0000b", "a\\u0000b")]
    [InlineData("a'b", "a\\'b")]
    [InlineData("a\\b", "a\\\\b")]
    public void QuotesAValueThatTheDatabaseDoesNotAllow(string value, string quoted)
    {
        var scheme = new SubjectScheme("/workshop/{workshop}");

        Assert.Equal($"The value '{quoted}' for 'workshop' may only contain {AllowedCharacters}.", scheme.Check(value));
    }

    // A lone surrogate is no character, so it is written as the code unit it is. It is composed
    // here rather than passed as data, since xUnit passes data as UTF-8, which cannot hold it.
    [Fact]
    public void QuotesALoneSurrogate()
    {
        var scheme = new SubjectScheme("/workshop/{workshop}");
        var value = $"a{(char)0xd800}b";

        Assert.Equal($"The value 'a\\ud800b' for 'workshop' may only contain {AllowedCharacters}.", scheme.Check(value));
    }

    [Theory]
    [InlineData("UPPER")]
    [InlineData("lower")]
    [InlineData("MiXeD")]
    [InlineData("0123456789")]
    [InlineData("a_b")]
    [InlineData("a-b")]
    [InlineData("_")]
    [InlineData("-")]
    [InlineData("-_-")]
    [InlineData(DatabaseCharacters)]
    public void AcceptsValuesWithCharactersTheDatabaseAllows(string value)
    {
        var scheme = new SubjectScheme("/workshop/{workshop}");

        Assert.Null(scheme.Check(value));

        var subject = scheme.Build(value);
        Assert.Equal($"/workshop/{value}", subject);

        Assert.True(scheme.TryGetValue(subject, "workshop", out var matched));
        Assert.Equal(value, matched);
    }

    [Fact]
    public void AllowsExactlyTheCharactersTheDatabaseAllows()
    {
        var scheme = new SubjectScheme("/workshop/{workshop}");

        foreach (var character in SomeCharacters())
        {
            // In the middle, so that neither the first nor the last character alone decides.
            var value = $"a{character}b";
            var isAllowed = DatabaseCharacters.Contains(character, StringComparison.Ordinal);

            Assert.Equal(isAllowed, scheme.Check(value) is null);
            Assert.Equal(isAllowed, scheme.TryBuild([value], out _, out _));
            Assert.Equal(isAllowed, scheme.TryMatch($"/workshop/{value}", out _));

            // A slash in a literal separates two segments rather than being part of one.
            if (character == "/")
            {
                continue;
            }

            Assert.Equal(isAllowed, IsAccepted($"/{value}/{{workshop}}"));
            Assert.Equal(isAllowed, IsAccepted($"/workshop/{{{value}}}"));
        }

        static bool IsAccepted(string pattern)
        {
            try
            {
                _ = new SubjectScheme(pattern);

                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }

    [Fact]
    public async Task AgreesWithTheDatabaseOnEveryCharacter()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var parent = UniqueNames.Subject("characters");
        var eventType = UniqueNames.EventType("character");
        var scheme = new SubjectScheme($"{parent}/{{value}}");

        // The characters that Check accepts go into a single value, since the database takes a
        // subject only if it takes every character in it, and writing an event takes far longer
        // than having one refused.
        var accepted = string.Empty;

        foreach (var character in SomeCharacters())
        {
            // A slash separates segments, so the database takes it, but the subject would no
            // longer follow the pattern, which is why Check refuses it.
            if (character == "/")
            {
                continue;
            }

            var value = $"a{character}b";
            if (scheme.Check(value) is null)
            {
                accepted += character;
                continue;
            }

            // One write each, since the database refuses a write as a whole.
            var refusal = await Assert.ThrowsAsync<DbApiException>(() => WriteAsync([$"{parent}/{value}"]));
            Assert.True(
                refusal.Code == ErrorCodes.SubjectMalformed || (refusal.Code is null && refusal.Description.Contains("malformed subject", StringComparison.Ordinal)),
                $"The database refused '{value}' for another reason: {refusal.Code} {refusal.Description}");
        }

        string[] subjects = [scheme.Build(accepted), scheme.Build("_"), scheme.Build("-")];
        await WriteAsync(subjects);

        foreach (var subject in subjects)
        {
            var events = await database.Client.ReadEventsAsync(subject, new ReadEventsOptions(Recursive: false), cancellationToken).ToListAsync(cancellationToken);
            Assert.Single(events);
        }

        Task WriteAsync(string[] subjects) => database.Client.WriteEventsAsync(
            subjects.Select(subject => new EventCandidate("https://test.architecturekit.io", subject, eventType, new { })),
            token: cancellationToken);
    }

    [Theory]
    [InlineData("/instances/{instance}", "/instances")]
    [InlineData("/tenant/{tenant}/workshop/{workshop}", "/tenant")]
    [InlineData("/system/tenants/{tenant}", "/system/tenants")]
    [InlineData("/{tenant}/orders/{order}", "/")]
    [InlineData("/system/health", "/system/health")]
    public void ReportsItsRoot(string pattern, string root)
    {
        Assert.Equal(root, new SubjectScheme(pattern).Root);
    }

    // A recursive read from a subject covers that subject and every one below it, so this is what
    // makes reading from the root complete.
    [Theory]
    [InlineData("/tenant/{tenant}/workshop/{workshop}")]
    [InlineData("/{tenant}/orders/{order}")]
    [InlineData("/system/health")]
    public void BuildsEverySubjectUnderItsRoot(string pattern)
    {
        var scheme = new SubjectScheme(pattern);

        var subject = scheme.Build(scheme.Placeholders.Select(_ => "value"));
        var root = scheme.Root;

        Assert.True(subject == root || root == "/" || subject.StartsWith($"{root}/", StringComparison.Ordinal), $"'{subject}' is not under '{root}'.");
    }

    [Fact]
    public void ReportsItsPattern()
    {
        Assert.Equal(Workshops, new SubjectScheme(Workshops).Pattern);
    }

    [Fact]
    public void TakesTheValueOfAPlaceholderOutOfASubject()
    {
        var scheme = new SubjectScheme(Workshops);

        Assert.True(scheme.TryGetValue("/tenant/acme/workshop/go-cqrs", "tenant", out var tenant));
        Assert.Equal("acme", tenant);

        Assert.True(scheme.TryGetValue("/tenant/acme/workshop/go-cqrs", "workshop", out var workshop));
        Assert.Equal("go-cqrs", workshop);
    }

    [Theory]
    [InlineData("tenant/acme/workshop/go-cqrs")]
    [InlineData("/tenant/acme/workshop")]
    [InlineData("/client/acme/workshop/go-cqrs")]
    [InlineData("/tenant/acme/workshop/go.cqrs")]
    public void TakesNoValueOutOfASubjectThatDoesNotFollowThePattern(string subject)
    {
        var scheme = new SubjectScheme(Workshops);

        Assert.False(scheme.TryMatch(subject, out _));
        Assert.False(scheme.TryGetValue(subject, "tenant", out var value));
        Assert.Null(value);
    }

    // The mistake is in the code, so it is found whatever the subject is.
    [Theory]
    [InlineData("/tenant/{tenant}/workshop/{workshop}", "/tenant/acme/workshop/go-cqrs", "tennant")]
    [InlineData("/tenant/{tenant}/workshop/{workshop}", "/client/acme", "tennant")]
    [InlineData("/books/{book}", "/books/42", "books")]
    [InlineData("/books/{book}", "/books/42", "{book}")]
    [InlineData("/books/{book}", "/books/42", "")]
    public void RefusesAPlaceholderThePatternDoesNotHave(string pattern, string subject, string placeholder)
    {
        var scheme = new SubjectScheme(pattern);

        AssertRefused(
            () => scheme.TryGetValue(subject, placeholder, out _),
            "placeholder",
            $"The subject pattern '{pattern}' has no placeholder '{placeholder}'.");
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        var scheme = new SubjectScheme(Workshops);

        Assert.Throws<ArgumentNullException>(() => new SubjectScheme(null!));
        Assert.Throws<ArgumentNullException>(() => scheme.Build((IEnumerable<string>)null!));
        Assert.Throws<ArgumentNullException>(() => scheme.Check((IEnumerable<string>)null!));
        Assert.Throws<ArgumentNullException>(() => scheme.TryBuild(null!, out _, out _));
        Assert.Throws<ArgumentNullException>(() => scheme.TryMatch(null!, out _));
        Assert.Throws<ArgumentNullException>(() => scheme.TryGetValue(null!, "tenant", out _));
        Assert.Throws<ArgumentNullException>(() => scheme.TryGetValue("/tenant/acme/workshop/go-cqrs", null!, out _));
    }

    // Every ASCII character, and some beyond: letters outside ASCII, characters that look like the
    // ones the database allows, the replacement character, which invalid UTF-8 decodes to, and an
    // emoji, which takes two chars.
    private static IEnumerable<string> SomeCharacters() =>
        Enumerable.Range(0, 128).Select(code => ((char)code).ToString())
            .Concat(["\u0080", "ü", "ß", "é", "K", "‐", "１", "Ａ", "＿", "\U0001f600", "�"]);

    private static void AssertRefused(Action action, string parameterName, string message)
    {
        var exception = Assert.Throws<ArgumentException>(action);

        Assert.Equal(parameterName, exception.ParamName);
        Assert.Equal(new ArgumentException(message, parameterName).Message, exception.Message);
    }
}
