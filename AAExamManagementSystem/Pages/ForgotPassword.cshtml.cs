using System.ComponentModel.DataAnnotations;
using System.Text;
using AAExamManagementSystem.Models.Entities;
using AAExamManagementSystem.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace AAExamManagementSystem.Pages
{
    public class ForgotPasswordModel : PageModel
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IPasswordResetNotifier _notifier;
        private readonly IWebHostEnvironment _environment;
        private readonly IConfiguration _configuration;
        private readonly ILogger<ForgotPasswordModel> _logger;

        public ForgotPasswordModel(
            UserManager<ApplicationUser> userManager,
            IPasswordResetNotifier notifier,
            IWebHostEnvironment environment,
            IConfiguration configuration,
            ILogger<ForgotPasswordModel> logger)
        {
            _userManager = userManager;
            _notifier = notifier;
            _environment = environment;
            _configuration = configuration;
            _logger = logger;
        }

        [BindProperty]
        public ForgotPasswordInput Input { get; set; } = new();

        public void OnGet()
        {
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (!ModelState.IsValid)
            {
                return Page();
            }

            Input.Email = Input.Email.Trim();

            var user = await _userManager.FindByEmailAsync(Input.Email);
            if (user is not null && await _userManager.IsEmailConfirmedAsync(user))
            {
                await SendResetLinkAsync(user);
            }

            // The same answer either way, so the page doesn't reveal which emails have accounts.
            return RedirectToPage("/ForgotPasswordConfirmation");
        }

        private async Task SendResetLinkAsync(ApplicationUser user)
        {
            var siteUrl = ResolveSiteUrl();
            if (siteUrl is null)
            {
                _logger.LogError("Password reset email skipped: set 'App:PublicUrl' to the address of this site.");
                return;
            }

            var token = await _userManager.GeneratePasswordResetTokenAsync(user);
            var resetLink = QueryHelpers.AddQueryString($"{siteUrl}/ResetPassword", new Dictionary<string, string?>
            {
                ["userId"] = user.Id,
                ["code"] = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token)),
            });

            _notifier.NotifyPasswordReset(user.Email!, user.FirstName, resetLink);

            // Whoever sees this link can take over the account, so it is only ever shown on a developer's
            // machine that has no mail server to deliver it.
            if (!_notifier.IsConfigured && _environment.IsDevelopment())
            {
                TempData["ResetLink"] = resetLink;
            }
        }

        // The emailed link can't be built from the request's Host header outside development: anyone can forge
        // that header and have the token sent to their own site.
        private string? ResolveSiteUrl()
        {
            var publicUrl = _configuration["App:PublicUrl"];
            if (!string.IsNullOrWhiteSpace(publicUrl))
            {
                return publicUrl.Trim().TrimEnd('/');
            }

            // Azure App Service sets this to the site's host name.
            var azureHost = _configuration["WEBSITE_HOSTNAME"];
            if (!string.IsNullOrWhiteSpace(azureHost))
            {
                return $"https://{azureHost}";
            }

            return _environment.IsDevelopment()
                ? $"{Request.Scheme}://{Request.Host}{Request.PathBase}"
                : null;
        }

        public class ForgotPasswordInput
        {
            [Required]
            [EmailAddress]
            [Display(Name = "Email address")]
            public string Email { get; set; } = string.Empty;
        }
    }
}
