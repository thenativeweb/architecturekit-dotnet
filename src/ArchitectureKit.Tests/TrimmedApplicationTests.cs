using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Xunit;

namespace ArchitectureKit.Tests;

// A switch of AppContext holds for the whole process, so no other test runs while one is changed.
[CollectionDefinition(DisableParallelization = true)]
public sealed class ProcessWideSwitches;

[Collection(typeof(ProcessWideSwitches))]
public sealed class TrimmedApplicationTests
{
    private const string NullabilitySwitch = "System.Reflection.NullabilityInfoContext.IsSupported";

    // An application that is trimmed, as one for Native AOT is, turns off reading the annotations of
    // nullable reference types by reflection, which then fails, so the kit cannot tell whether an
    // item takes null, and takes it, as System.Text.Json does.
    [Fact]
    public async Task TakesNullForAnItemIfTheAnnotationsCannotBeRead()
    {
        AppContext.SetSwitch(NullabilitySwitch, false);

        try
        {
            var exchange = new Exchange().WithBody("application/json", """{"titles":[null]}""");

            var readingList = await HttpApi.BodyOfAsync<StrictDecodingTests.ReadingList>(exchange.HttpContext);

            Assert.Null(Assert.Single(Assert.IsType<List<string>>(readingList.Titles)));
        }
        finally
        {
            AppContext.SetSwitch(NullabilitySwitch, true);
        }
    }
}
