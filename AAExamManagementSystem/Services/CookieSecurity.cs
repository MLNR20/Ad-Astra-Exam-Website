namespace AAExamManagementSystem.Services;

public static class CookieSecurity
{
    /// <summary>
    /// The minimum every cookie leaves with, the framework's own (sign-in, antiforgery, TempData) included.
    /// A cookie that asks for something stricter, such as SameSite=Strict, keeps it.
    /// </summary>
    public static void Configure(CookiePolicyOptions options)
    {
        options.HttpOnly = Microsoft.AspNetCore.CookiePolicy.HttpOnlyPolicy.Always;
        // Not left to Request.IsHttps: behind a proxy that ends TLS, the app sees plain HTTP.
        options.Secure = CookieSecurePolicy.Always;
        options.MinimumSameSitePolicy = SameSiteMode.Lax;
    }
}
