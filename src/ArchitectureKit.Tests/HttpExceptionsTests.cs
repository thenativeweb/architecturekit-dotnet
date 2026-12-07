using System;
using ArchitectureKit.AspNetCore;
using Xunit;

namespace ArchitectureKit.Tests;

public class HttpExceptionsTests
{
    // A caller may be told the text of the exception, so by default it says what the status
    // means, in a sentence that names neither the kit nor HTTP.
    [Fact]
    public void SayWhatTheirStatusMeansByDefault()
    {
        Assert.Equal("The request is unauthorized.", new UnauthorizedException().Message);
        Assert.Equal("The request is forbidden.", new ForbiddenException().Message);
        Assert.Equal("The request is malformed.", new MalformedRequestException().Message);
        Assert.Equal("The requested resource was not found.", new NotFoundException().Message);
        Assert.Equal("The request body is too large.", new RequestTooLargeException().Message);
        Assert.Equal("The media type of the request is not supported.", new UnsupportedMediaTypeException().Message);
    }

    [Fact]
    public void KeepTheTextAndTheInnerExceptionTheyAreGiven()
    {
        var inner = new InvalidOperationException("The token expired.");

        var exception = new UnauthorizedException("The token of the caller could not be verified.", inner);

        Assert.Equal("The token of the caller could not be verified.", exception.Message);
        Assert.Same(inner, exception.InnerException);
    }
}
