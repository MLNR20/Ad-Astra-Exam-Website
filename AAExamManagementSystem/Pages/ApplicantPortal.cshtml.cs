using System.ComponentModel.DataAnnotations;
using AppRoles = AAExamManagementSystem.Models.Entities.Roles;
using AAExamManagementSystem.Models.Dtos;
using AAExamManagementSystem.Models.Entities;
using AAExamManagementSystem.Repository;
using AAExamManagementSystem.Services;
using AutoMapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AAExamManagementSystem.Pages;

[Authorize(Roles = AppRoles.Applicant)]
public class ApplicantPortalModel : PageModel
{
    private readonly ApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IMapper _mapper;
    private readonly IExamAccess _examAccess;

    public ApplicantPortalModel(
        ApplicationDbContext context, UserManager<ApplicationUser> userManager, IMapper mapper, IExamAccess examAccess)
    {
        _context = context;
        _userManager = userManager;
        _mapper = mapper;
        _examAccess = examAccess;
    }

    /// <summary>What the applicant types into the "Take exam" sign-in dialog.</summary>
    [BindProperty]
    public ExamSignInInput ExamSignIn { get; set; } = new();

    /// <summary>Opens the sign-in dialog as soon as the page loads.</summary>
    public bool ShowExamSignIn { get; set; }

    public ApplicantDto? Applicant { get; set; }
    public int AttemptCount { get; set; }

    /// <summary>How many applications the applicant has made: one per academic year they booked exams for.</summary>
    public int ApplicationCount { get; set; }
    public AttemptListItemDto? LatestAttempt { get; set; }
    public string? FirstChoice { get; set; }
    public string? SecondChoice { get; set; }
    public IList<PendingAttemptItem> PendingAttempts { get; set; } = new List<PendingAttemptItem>();

    public record PendingAttemptItem(string? Section, string? Password, DateTime? ScheduledStart, bool IsOpen);

    // The exam waits for its booked slot; the next pending exam is the one Take serves.
    public DateTime? NextExamOpensAt => PendingAttempts.FirstOrDefault() is { IsOpen: false } next ? next.ScheduledStart : null;

    public async Task OnGetAsync(bool examSignIn = false)
    {
        ShowExamSignIn = examSignIn;
        await LoadAsync();
    }

    // Checks the student number and exam password before letting the applicant into their next exam.
    public async Task<IActionResult> OnPostStartExamAsync()
    {
        var applicant = await LoadAsync();
        var user = await _userManager.GetUserAsync(User);
        if (applicant is null || user is null)
        {
            return Page();
        }

        var (attempt, _) = await ExamQueue.NextAsync(_context, applicant.Attempts);
        if (attempt is null)
        {
            // Nothing to sign in to; the exam page explains why.
            return RedirectToPage("/Attempts/Take");
        }

        ShowExamSignIn = true;

        // Wrong tries count toward the account lockout, so an exam password can't be guessed by repetition.
        if (await _userManager.IsLockedOutAsync(user))
        {
            return Refuse("Too many wrong tries. Wait a few minutes, then try again.");
        }

        if (!attempt.IsOpenAt(ExamClock.Now))
        {
            return Refuse("This exam isn't open yet.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var matches =
            string.Equals(ExamSignIn.StudentNo.Trim(), applicant.StudentNo.Trim(), StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrEmpty(attempt.Password)
                || string.Equals(ExamSignIn.ExamPassword.Trim(), attempt.Password, StringComparison.OrdinalIgnoreCase));

        _context.AuditLogs.Add(new AuditLog
        {
            Type = "Exam sign-in",
            ResponseBody = $"Exam sign-in {(matches ? "succeeded" : "failed")} for '{user.UserName}' (attempt {attempt.Id}).",
            IsActive = matches,
            CreatedById = user.Id,
        });
        await _context.SaveChangesAsync();

        if (!matches)
        {
            await _userManager.AccessFailedAsync(user);
            return Refuse("The student number or exam password is incorrect.");
        }

        await _userManager.ResetAccessFailedCountAsync(user);
        _examAccess.Grant(HttpContext, attempt.Id);
        return RedirectToPage("/Attempts/Take");
    }

    private PageResult Refuse(string message)
    {
        ModelState.AddModelError(string.Empty, message);
        return Page();
    }

    private async Task<Applicant?> LoadAsync()
    {
        var userId = _userManager.GetUserId(User);
        var applicant = await _context.Applicants
            .Include(a => a.Attempts)
            .ThenInclude(a => a.Answers)
            .ThenInclude(ans => ans.Question)
            .FirstOrDefaultAsync(a => a.UserId == userId);

        if (applicant is null)
        {
            return null;
        }

        Applicant = _mapper.Map<ApplicantDto>(applicant);
        FirstChoice = applicant.Attempts.ChoiceName(1);
        SecondChoice = applicant.Attempts.ChoiceName(2);
        // Attempts are created at signup, so only the ones with a date taken have actually been sat.
        var takenAttempts = applicant.Attempts.Where(a => a.DateTaken is not null).ToList();
        AttemptCount = takenAttempts.Count;
        ApplicationCount = Applicant.IsActive
            ? applicant.Attempts.Select(a => a.AcademicYear?.Trim().ToLowerInvariant()).Where(y => !string.IsNullOrEmpty(y)).Distinct().Count()
            : 0;

        var now = ExamClock.Now;
        PendingAttempts = applicant.Attempts
            .Where(a => a.DateTaken is null)
            .OrderBy(a => a.Id)
            .Select(a => new PendingAttemptItem(a.Section, a.Password, a.ScheduledStart, a.IsOpenAt(now)))
            .ToList();

        var attempt = takenAttempts.OrderByDescending(a => a.DateCreated).FirstOrDefault();
        if (attempt is not null)
        {
            LatestAttempt = new AttemptListItemDto
            {
                Id = attempt.Id,
                ApplicantName = $"{applicant.FirstName} {applicant.LastName}",
                StudentNo = applicant.StudentNo,
                Section = attempt.Section,
                DateTaken = attempt.DateTaken,
                TotalScore = attempt.TotalScore,
                MaxScore = attempt.Answers.Sum(ans => ans.Question.Score),
                PendingEvaluationCount = attempt.Answers.Count(ans => ans.IsCorrect == null),
                IsApproved = attempt.IsApproved,
                DateCreated = attempt.DateCreated,
            };
        }

        return applicant;
    }

    public class ExamSignInInput
    {
        [Required(ErrorMessage = "Enter your student number.")]
        [Display(Name = "Student number")]
        public string StudentNo { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your exam password.")]
        [Display(Name = "Exam password")]
        public string ExamPassword { get; set; } = string.Empty;
    }
}
