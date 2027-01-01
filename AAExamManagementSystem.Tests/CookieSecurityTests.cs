using AAExamManagementSystem.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.CookiePolicy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AAExamManagementSystem.Tests;

public class CookieSecurityTests
{
    // Runs the real middleware over a plain-HTTP request, as the app sees one behind a proxy that ends TLS.
    private static async Task<string> SetCookieFor(Action<IResponseCookies> write)
    {
        var options = new CookiePolicyOptions();
        CookieSecurity.Configure(options);
        var middleware = new CookiePolicyMiddleware(
            context =>
            {
                write(context.Response.Cookies);
                return Task.CompletedTask;
            },
            Options.Create(options),
            NullLoggerFactory.Instance);

        var context = new DefaultHttpContext();
        context.Request.Scheme = "http";
        await middleware.Invoke(context);

        return context.Response.Headers.SetCookie.ToString().ToLowerInvariant();
    }

    [Fact]
    public async Task ACookieWithNoFlags_LeavesHttpOnlySecureAndSameSite()
    {
        var header = await SetCookieFor(cookies => cookies.Append("c", "v"));

        Assert.Contains("httponly", header);
        Assert.Contains("secure", header);
        Assert.Contains("samesite=lax", header);
    }

    [Fact]
    public async Task ACookieAskingForStrict_KeepsIt()
    {
        var header = await SetCookieFor(cookies => cookies.Append("c", "v", new CookieOptions { SameSite = SameSiteMode.Strict }));

        Assert.Contains("samesite=strict", header);
    }

    [Fact]
    public async Task ACookieAskingForSameSiteNone_IsRaisedToLax()
    {
        var header = await SetCookieFor(cookies => cookies.Append("c", "v", new CookieOptions { SameSite = SameSiteMode.None }));

        Assert.Contains("samesite=lax", header);
    }

    [Fact]
    public async Task DeletingACookie_CarriesTheSameFlags()
    {
        var header = await SetCookieFor(cookies => cookies.Delete("c"));

        Assert.Contains("httponly", header);
        Assert.Contains("secure", header);
        Assert.Contains("samesite=lax", header);
    }
}
