using Frontend.Services;
using Xunit;

namespace Tests;

public class ReturnUrlTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/account")]
    [InlineData("/match/3f2a?tab=rounds#top")]
    [InlineData("/match/Åsa och Bo")]
    public void PathInTheApp_IsKept(string url)
    {
        Assert.Equal(url, ReturnUrl.Safe(url));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("account")]
    [InlineData("https://evil.example")]
    [InlineData("//evil.example")]
    [InlineData("//\u0301evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("/\t/evil.example")]
    [InlineData("/\n/evil.example")]
    [InlineData("/\r/evil.example")]
    [InlineData("/\r\n/evil.example")]
    [InlineData("\t//evil.example")]
    [InlineData("/account\t")]
    [InlineData("/\0/evil.example")]
    [InlineData("/\u007f/evil.example")]
    public void UnsafeUrl_BecomesTheStartPage(string? url)
    {
        Assert.Equal("/", ReturnUrl.Safe(url));
        Assert.Equal(string.Empty, ReturnUrl.Query(url));
    }

    [Fact]
    public void Query_EscapesThePath()
    {
        Assert.Equal("?returnUrl=%2Fmatch%2F1%3Fa%3Db%26c", ReturnUrl.Query("/match/1?a=b&c"));
    }
}
