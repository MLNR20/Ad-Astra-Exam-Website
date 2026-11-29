using AAExamManagementSystem.Services;

namespace AAExamManagementSystem.Tests;

public class RegistrationEmailTests
{
    private static readonly RegisteredExam Web = new("Web Development", "AY2728WEB4821");
    private static readonly RegisteredExam Managing = new("Managing", "AY2728MAN0042");

    [Fact]
    public void BuildBody_ListsTheApplicantAndEveryExamChoice()
    {
        var body = SmtpRegistrationNotifier.BuildBody("Ana", "Reyes", "2026-0042", "2026-2027", new[] { Web, Managing });

        Assert.Contains("Applicant: Ana Reyes", body);
        Assert.Contains("Student No.: 2026-0042", body);
        Assert.Contains("Exam choices:", body);
        Assert.Contains("1. Web Development", body);
        Assert.Contains("2. Managing", body);
    }

    [Fact]
    public void BuildBody_PutsEachPasswordUnderItsOwnExam()
    {
        var body = SmtpRegistrationNotifier.BuildBody("Ana", "Reyes", "1", "2026-2027", new[] { Web, Managing })
            .ReplaceLineEndings("\n");

        Assert.Contains("1. Web Development\n     Exam password: AY2728WEB4821\n", body);
        Assert.Contains("2. Managing\n     Exam password: AY2728MAN0042\n", body);
        Assert.Contains("sign in with your student number", body);
    }

    [Fact]
    public void BuildHtmlBody_PutsEachPasswordAfterItsOwnExam()
    {
        var html = SmtpRegistrationNotifier.BuildHtmlBody("Ana", "Reyes", "1", "2026-2027", new[] { Web, Managing });

        var positions = new[] { "Web Development", "AY2728WEB4821", "Managing", "AY2728MAN0042" }
            .Select(text => html.IndexOf(text, StringComparison.Ordinal))
            .ToArray();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order(), positions);
    }

    [Fact]
    public void BothBodies_LeaveOutAMissingPassword()
    {
        var exams = new[] { new RegisteredExam("Managing", null) };

        Assert.DoesNotContain("Exam password:", SmtpRegistrationNotifier.BuildBody("Ana", "Reyes", "1", "2026-2027", exams));
        Assert.DoesNotContain(">Exam Password<", SmtpRegistrationNotifier.BuildHtmlBody("Ana", "Reyes", "1", "2026-2027", exams));
    }

    [Fact]
    public void BuildBody_WithOneExam_UsesTheSingularHeading()
    {
        var body = SmtpRegistrationNotifier.BuildBody("Ana", "Reyes", "1", "2026-2027", new[] { Managing });

        Assert.Contains("Exam choice:", body);
        Assert.DoesNotContain("Exam choices:", body);
    }

    [Fact]
    public void BuildBody_WelcomesTheApplicantAndExplainsTheExam()
    {
        var body = SmtpRegistrationNotifier.BuildBody("Ana", "Reyes", "1", "2026-2027", new[] { Managing });

        Assert.StartsWith("Welcome to Ad Astra!", body);
        Assert.Contains("Glad to have you, Ana Reyes!", body);
        Assert.Contains("entrance exam", body);
        Assert.Contains("90 minutes", body);
        Assert.Contains("change your answers", body);
        Assert.Contains("Don't share your exam password", body);
    }

    [Fact]
    public void BuildHtmlBody_ListsTheDetailsAndEveryExamChoice()
    {
        var html = SmtpRegistrationNotifier.BuildHtmlBody("Ana", "Reyes", "2026-0042", "2026-2027", new[] { Web, Managing });

        Assert.Contains("Welcome to Ad Astra", html);
        Assert.Contains("<strong>Ana Reyes</strong>", html);
        Assert.Contains("2026-0042", html);
        Assert.Contains("2026-2027", html);
        Assert.Contains("Choice 1", html);
        Assert.Contains("Web Development", html);
        Assert.Contains("Managing", html);
        Assert.Contains("Don't share your exam password", html);
        Assert.Contains("Please do not reply to this email.", html);
    }

    [Fact]
    public void BuildHtmlBody_EncodesApplicantInput()
    {
        var html = SmtpRegistrationNotifier.BuildHtmlBody(
            "<script>alert(1)</script>", "O'Neil", "1", "2026-2027", new[] { new RegisteredExam("R&D <Lab>", "<i>pw</i>") });

        Assert.DoesNotContain("<i>pw</i>", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("<Lab>", html);
        Assert.Contains("R&amp;D &lt;Lab&gt;", html);
    }

    [Fact]
    public void BuildSubject_NamesTheApplicantOnASingleLine()
    {
        var subject = SmtpRegistrationNotifier.BuildSubject("Ana\r\nBcc: someone@example.com");

        Assert.DoesNotContain('\n', subject);
        Assert.DoesNotContain('\r', subject);
        Assert.StartsWith("Welcome to Ad Astra, Ana", subject);
    }

    [Fact]
    public void EnvFileParse_ReadsKeysQuotesAndComments()
    {
        var values = EnvFileConfiguration.Parse(new[]
        {
            "# a comment",
            "",
            "ad-astra-exam-password=\"abcd efgh ijkl mnop\"",
            "export PLAIN=value",
            "SINGLE='quoted'",
            "WITH_EQUALS=a=b",
            "not a pair",
        });

        Assert.Equal("abcd efgh ijkl mnop", values["ad-astra-exam-password"]);
        Assert.Equal("value", values["PLAIN"]);
        Assert.Equal("quoted", values["SINGLE"]);
        Assert.Equal("a=b", values["WITH_EQUALS"]);
        Assert.Equal(4, values.Count);
    }
}
