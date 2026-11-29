using System.Net;
using Microsoft.Extensions.Options;

namespace AAExamManagementSystem.Services;

public interface IPasswordResetNotifier
{
    /// <summary>False when no SMTP password is set, so no email can be sent.</summary>
    bool IsConfigured { get; }

    /// <summary>Emails a password reset link to the account's address. Never throws; failures are logged.</summary>
    void NotifyPasswordReset(string email, string firstName, string resetLink);
}

public class SmtpPasswordResetNotifier : IPasswordResetNotifier
{
    public const string Subject = "Reset your Ad Astra password";

    private readonly EmailSettings _settings;
    private readonly ILogger<SmtpPasswordResetNotifier> _logger;

    public SmtpPasswordResetNotifier(IOptions<EmailSettings> settings, ILogger<SmtpPasswordResetNotifier> logger)
    {
        _settings = settings.Value;
        _logger = logger;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_settings.Password);

    public void NotifyPasswordReset(string email, string firstName, string resetLink)
    {
        if (!IsConfigured)
        {
            _logger.LogWarning("Password reset email skipped: no 'ad-astra-exam-password' is configured.");
            return;
        }

        var body = BuildBody(firstName, resetLink);
        var htmlBody = BuildHtmlBody(firstName, resetLink);

        // Sent in the background so the page answers just as fast whether or not the account exists.
        _ = Task.Run(async () =>
        {
            try
            {
                await SmtpMail.SendAsync(_settings, email, Subject, body, htmlBody);
            }
            catch (Exception ex)
            {
                // The link is left out of the log: anyone holding it can change the password.
                _logger.LogError(ex, "Failed to send a password reset email.");
            }
        });
    }

    public static string BuildBody(string firstName, string resetLink) =>
        $"""
        Hi {firstName},

        We received a request to reset the password for your Ad Astra account. Open this link to choose a new one:

        {resetLink}

        If you didn't ask for this, you can ignore this email. Your password stays the same.
        """;

    public static string BuildHtmlBody(string firstName, string resetLink)
    {
        var name = WebUtility.HtmlEncode(firstName);
        var link = WebUtility.HtmlEncode(resetLink);

        const string paragraph = "margin:0 0 16px;font-size:16px;line-height:1.6;color:#333333;";

        return $"""
            <!DOCTYPE html>
            <html>
            <body style="margin:0;padding:0;background-color:#f4f5f9;font-family:'Segoe UI',Helvetica,Arial,sans-serif;">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background-color:#f4f5f9;padding:24px 0;">
            <tr><td align="center">
              <table role="presentation" width="600" cellpadding="0" cellspacing="0" style="width:100%;max-width:600px;">
                <tr><td style="background-color:#000000;padding:32px 40px;border-radius:8px 8px 0 0;">
                  <div style="font-size:24px;font-weight:bold;color:#ffffff;">Reset your password</div>
                </td></tr>
                <tr><td style="background-color:#ffffff;padding:32px 40px;">
                  <p style="{paragraph}">Hi <strong>{name}</strong>,</p>
                  <p style="{paragraph}">We received a request to reset the password for your Ad Astra account.</p>
                  <p style="margin:0 0 24px;">
                    <a href="{link}" style="display:inline-block;padding:12px 24px;background-color:#000000;color:#ffffff;font-weight:bold;text-decoration:none;border-radius:6px;">Choose a new password</a>
                  </p>
                  <p style="{paragraph}">If you didn't ask for this, you can ignore this email. Your password stays the same.</p>
                </td></tr>
                <tr><td style="padding:20px 40px;text-align:center;font-size:12px;color:#888888;">
                  This is an automated notification. Please do not reply to this email.
                </td></tr>
              </table>
            </td></tr>
            </table>
            </body>
            </html>
            """;
    }
}
