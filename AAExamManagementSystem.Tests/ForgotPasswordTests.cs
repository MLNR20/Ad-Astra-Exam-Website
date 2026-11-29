using System.Text;
using AAExamManagementSystem.Models.Entities;
using AAExamManagementSystem.Pages;
using AAExamManagementSystem.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace AAExamManagementSystem.Tests;

public class ForgotPasswordTests
{
    private const string Email = "ana@example.com";
    private const string PublicUrl = "https://exams.example.com";

    private readonly Mock<IPasswordResetNotifier> _notifier = new();
    private string? _sentLink;

    public ForgotPasswordTests()
    {
        _notifier.Setup(n => n.NotifyPasswordReset(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string _, string _, string link) => _sentLink = link);
    }

    private ForgotPasswordModel CreateModel(
        string environmentName,
        bool smtpConfigured,
        string? publicUrl = PublicUrl,
        bool accountExists = true,
        bool emailConfirmed = true,
        string? azureHost = null)
    {
        var user = new ApplicationUser { Id = "user-1", Email = Email, FirstName = "Ana" };
        var userManager = TestSupport.CreateUserManager();
        userManager.Setup(m => m.FindByEmailAsync(Email)).ReturnsAsync(accountExists ? user : null);
        userManager.Setup(m => m.IsEmailConfirmedAsync(user)).ReturnsAsync(emailConfirmed);
        userManager.Setup(m => m.GeneratePasswordResetTokenAsync(user)).ReturnsAsync("reset+token/==");

        _notifier.SetupGet(n => n.IsConfigured).Returns(smtpConfigured);

        var environment = Mock.Of<IWebHostEnvironment>(e => e.EnvironmentName == environmentName);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:PublicUrl"] = publicUrl,
                ["WEBSITE_HOSTNAME"] = azureHost,
            })
            .Build();

        var model = new ForgotPasswordModel(
            userManager.Object, _notifier.Object, environment, configuration, NullLogger<ForgotPasswordModel>.Instance);
        TestSupport.Attach(model, TestSupport.PrincipalFor());
        model.Request.Scheme = "https";
        model.Request.Host = new HostString("forged.example.net");
        model.Input.Email = Email;
        return model;
    }

    private static void AssertGenericConfirmation(IActionResult result) =>
        Assert.Equal("/ForgotPasswordConfirmation", Assert.IsType<RedirectToPageResult>(result).PageName);

    [Fact]
    public async Task KnownAccount_IsEmailedALinkToTheResetPage()
    {
        var model = CreateModel(Environments.Production, smtpConfigured: true);

        var result = await model.OnPostAsync();

        AssertGenericConfirmation(result);
        _notifier.Verify(n => n.NotifyPasswordReset(Email, "Ana", It.IsAny<string>()), Times.Once);

        var link = new Uri(_sentLink!);
        Assert.Equal($"{PublicUrl}/ResetPassword", link.GetLeftPart(UriPartial.Path));

        var query = QueryHelpers.ParseQuery(link.Query);
        Assert.Equal("user-1", query["userId"].ToString());
        Assert.Equal("reset+token/==", Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(query["code"].ToString())));
    }

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Production", false)]
    [InlineData("Staging", false)]
    [InlineData("Development", true)]
    public async Task ResetLink_IsNotPutOnThePage(string environmentName, bool smtpConfigured)
    {
        var model = CreateModel(environmentName, smtpConfigured);

        var result = await model.OnPostAsync();

        AssertGenericConfirmation(result);
        Assert.Empty(model.TempData);
    }

    [Fact]
    public async Task DevelopmentWithoutEmail_ShowsTheLinkOnTheConfirmationPage()
    {
        var model = CreateModel(Environments.Development, smtpConfigured: false, publicUrl: null);

        await model.OnPostAsync();

        var shown = Assert.IsType<string>(model.TempData["ResetLink"]);
        Assert.StartsWith("https://forged.example.net/ResetPassword?", shown);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task UnknownOrUnconfirmedAccount_GetsTheSameAnswerAndNoEmail(bool accountExists, bool emailConfirmed)
    {
        var model = CreateModel(
            Environments.Development, smtpConfigured: false, accountExists: accountExists, emailConfirmed: emailConfirmed);

        var result = await model.OnPostAsync();

        AssertGenericConfirmation(result);
        Assert.Empty(model.TempData);
        _notifier.Verify(n => n.NotifyPasswordReset(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task OutsideDevelopment_TheRequestHostIsNeverUsedInTheLink()
    {
        var model = CreateModel(Environments.Production, smtpConfigured: true, publicUrl: null);

        var result = await model.OnPostAsync();

        AssertGenericConfirmation(result);
        _notifier.Verify(n => n.NotifyPasswordReset(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task OnAzure_TheAppServiceHostNameIsUsed()
    {
        var model = CreateModel(
            Environments.Production, smtpConfigured: true, publicUrl: null, azureHost: "exams.azurewebsites.net");

        await model.OnPostAsync();

        Assert.StartsWith("https://exams.azurewebsites.net/ResetPassword?", _sentLink);
    }

    [Fact]
    public void Notifier_WithoutAPassword_IsNotConfigured()
    {
        var notifier = new SmtpPasswordResetNotifier(
            Options.Create(new EmailSettings()), NullLogger<SmtpPasswordResetNotifier>.Instance);

        Assert.False(notifier.IsConfigured);
        notifier.NotifyPasswordReset(Email, "Ana", $"{PublicUrl}/ResetPassword");
    }

    [Fact]
    public void EmailBodies_CarryTheLinkAndEncodeTheName()
    {
        var link = $"{PublicUrl}/ResetPassword?userId=1&code=abc";

        var text = SmtpPasswordResetNotifier.BuildBody("Ana", link);
        var html = SmtpPasswordResetNotifier.BuildHtmlBody("<b>Ana</b>", link);

        Assert.Contains(link, text);
        Assert.Contains("href=\"https://exams.example.com/ResetPassword?userId=1&amp;code=abc\"", html);
        Assert.DoesNotContain("<b>Ana</b>", html);
    }
}
