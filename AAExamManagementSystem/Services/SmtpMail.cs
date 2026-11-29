using System.Net;
using System.Net.Mail;

namespace AAExamManagementSystem.Services;

/// <summary>Sends one message with the configured SMTP server. Shared by every notifier.</summary>
internal static class SmtpMail
{
    public static async Task SendAsync(EmailSettings settings, string recipient, string subject, string body, string htmlBody)
    {
        // Google shows app passwords in groups of four separated by spaces; the spaces are not part of it.
        var password = new string(settings.Password!.Where(c => !char.IsWhiteSpace(c)).ToArray());

        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            EnableSsl = true,
            Credentials = new NetworkCredential(string.IsNullOrWhiteSpace(settings.Username) ? settings.From : settings.Username.Trim(), password),
            Timeout = 15_000,
        };

        using var message = new MailMessage(new MailAddress(settings.From, "Ad Astra Recruitment"), new MailAddress(recipient))
        {
            Subject = subject,
            Body = body,
            IsBodyHtml = false,
        };
        message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(htmlBody, null, "text/html"));

        await client.SendMailAsync(message);
    }
}
