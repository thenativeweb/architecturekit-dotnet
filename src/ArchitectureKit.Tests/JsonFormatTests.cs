using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xunit;

namespace ArchitectureKit.Tests;

public class JsonFormatTests
{
    [Fact]
    public void WritesPropertyNamesInCamelCase()
    {
        var json = JsonSerializer.Serialize(new BookBorrowed { BookTitle = "Dune", ReaderName = "Jane" }, JsonFormat.Options);

        Assert.Equal("""{"bookTitle":"Dune","readerName":"Jane","dueDate":null}""", json);
    }

    [Fact]
    public void KeepsANameThatIsGivenExplicitly()
    {
        var json = JsonSerializer.Serialize(new Labeled { Label = "x" }, JsonFormat.Options);

        Assert.Equal("""{"Label_Text":"x"}""", json);
    }

    [Fact]
    public void KeepsTheKeysOfADictionaryAsTheyAre()
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, int> { ["FirstKey"] = 1 }, JsonFormat.Options);

        Assert.Equal("""{"FirstKey":1}""", json);
    }

    [Fact]
    public void WritesAnEnumAsTextInCamelCase()
    {
        var json = JsonSerializer.Serialize(new Lending { Status = LendingStatus.OnHold, Previous = LendingStatus.Returned }, JsonFormat.Options);

        Assert.Equal("""{"status":"onHold","previous":"returned"}""", json);
    }

    [Fact]
    public void WritesAnEnumMemberByTheNameItIsGiven()
    {
        var json = JsonSerializer.Serialize(Genre.ScienceFiction, JsonFormat.Options);

        Assert.Equal("\"sci-fi\"", json);
    }

    [Fact]
    public void WritesTheFlagsOfAnEnumAsCommaSeparatedText()
    {
        var json = JsonSerializer.Serialize(Permissions.Read | Permissions.Write, JsonFormat.Options);

        Assert.Equal("\"read, write\"", json);
    }

    [Fact]
    public void LetsAnEnumWithAConverterOfItsOwnBeWrittenByIt()
    {
        var json = JsonSerializer.Serialize(Priority.High, JsonFormat.Options);

        Assert.Equal("2", json);
    }

    [Fact]
    public void RefusesToWriteAnEnumValueThatHasNoName()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Serialize((LendingStatus)42, JsonFormat.Options));
    }

    [Fact]
    public void ReadsPropertyNamesRegardlessOfTheirCase()
    {
        var bookBorrowed = JsonSerializer.Deserialize<BookBorrowed>("""{"BOOKTITLE":"Dune","readername":"Jane"}""", JsonFormat.Options);

        Assert.NotNull(bookBorrowed);
        Assert.Equal("Dune", bookBorrowed.BookTitle);
        Assert.Equal("Jane", bookBorrowed.ReaderName);
    }

    [Fact]
    public void SkipsUnknownPropertiesAndLeavesMissingOnesAtTheirDefault()
    {
        var bookBorrowed = JsonSerializer.Deserialize<BookBorrowed>("""{"bookTitle":"Dune","shelf":3}""", JsonFormat.Options);

        Assert.NotNull(bookBorrowed);
        Assert.Equal("Dune", bookBorrowed.BookTitle);
        Assert.Equal("", bookBorrowed.ReaderName);
        Assert.Null(bookBorrowed.DueDate);
    }

    [Fact]
    public void ReadsAnEnumFromItsText()
    {
        var lending = JsonSerializer.Deserialize<Lending>("""{"status":"onHold","previous":"returned"}""", JsonFormat.Options);

        Assert.NotNull(lending);
        Assert.Equal(LendingStatus.OnHold, lending.Status);
        Assert.Equal(LendingStatus.Returned, lending.Previous);
    }

    [Fact]
    public void CannotBeChanged()
    {
        Assert.True(JsonFormat.Options.IsReadOnly);
    }

    private sealed class BookBorrowed
    {
        public string BookTitle { get; init; } = "";

        public string ReaderName { get; init; } = "";

        public DateTimeOffset? DueDate { get; init; }
    }

    private sealed class Labeled
    {
        [JsonPropertyName("Label_Text")]
        public string Label { get; init; } = "";
    }

    private sealed class Lending
    {
        public LendingStatus Status { get; init; }

        public LendingStatus? Previous { get; init; }
    }

    private enum LendingStatus
    {
        Borrowed,
        OnHold,
        Returned,
    }

    private enum Genre
    {
        [JsonStringEnumMemberName("sci-fi")]
        ScienceFiction,
    }

    [Flags]
    private enum Permissions
    {
        None = 0,
        Read = 1,
        Write = 2,
    }

    [JsonConverter(typeof(JsonNumberEnumConverter<Priority>))]
    private enum Priority
    {
        Low,
        Normal,
        High,
    }
}
