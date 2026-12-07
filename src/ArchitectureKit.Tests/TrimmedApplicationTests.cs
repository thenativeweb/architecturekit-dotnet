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

    // System.Text.Json shares its metadata between options with the same settings, and the kit reads
    // the annotations of a member once, so the type is one that no other test decodes, whose
    // annotations are read while the switch is turned off.
    public sealed record Wishlist(List<string> Titles);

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

            var wishlist = await HttpApi.BodyOfAsync<Wishlist>(exchange.HttpContext);

            Assert.Null(Assert.Single(wishlist.Titles));
        }
        finally
        {
            AppContext.SetSwitch(NullabilitySwitch, true);
        }
    }
}
