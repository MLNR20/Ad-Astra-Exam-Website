using Microsoft.AspNetCore.DataProtection;

namespace AAExamManagementSystem.Services;

/// <summary>
/// Remembers, for this browser, which exam the applicant has signed in to with their student number and exam
/// password. The exam page serves no questions until then.
/// </summary>
public interface IExamAccess
{
    void Grant(HttpContext context, int attemptId);

    bool IsGranted(HttpContext context, int attemptId);
}

/// <summary>Keeps the grant in an encrypted browser-session cookie, so it can't be written by hand.</summary>
public class ExamAccessCookie : IExamAccess
{
    public const string CookieName = "ems.exam";

    // Far longer than a 90 minute sitting, so a grant never runs out in the middle of an exam.
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);

    private readonly ITimeLimitedDataProtector _protector;

    public ExamAccessCookie(IDataProtectionProvider provider) =>
        _protector = provider.CreateProtector("ExamAccess").ToTimeLimitedDataProtector();

    public void Grant(HttpContext context, int attemptId) =>
        context.Response.Cookies.Append(CookieName, _protector.Protect(attemptId.ToString(), Lifetime), new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
        });

    public bool IsGranted(HttpContext context, int attemptId)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var value) || string.IsNullOrEmpty(value))
        {
            return false;
        }

        try
        {
            return _protector.Unprotect(value) == attemptId.ToString();
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            // Expired, tampered with, or protected by keys this server no longer has.
            return false;
        }
    }
}
