using System.Security.Claims;
using AAExamManagementSystem.Hubs;
using AAExamManagementSystem.Models.Entities;
using AAExamManagementSystem.Pages;
using AAExamManagementSystem.Pages.Attempts;
using AAExamManagementSystem.Repository;
using AAExamManagementSystem.Services;
using AutoMapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using AppRoles = AAExamManagementSystem.Models.Entities.Roles;

namespace AAExamManagementSystem.Tests;

public class ExamSignInTests
{
    private const string UserId = "applicant-user";
    private const string StudentNo = "2026-0042";
    private const string ExamPassword = "AY2728WEB4821";

    private sealed class Fixture
    {
        public ApplicationDbContext Db { get; } = TestSupport.CreateContext();
        public Mock<UserManager<ApplicationUser>> Users { get; } = TestSupport.CreateUserManager();
        public Mock<IExamAccess> Access { get; } = new();
        public ApplicationUser User { get; } = new() { Id = UserId, UserName = "ana" };
        public Attempt Attempt { get; }

        public Fixture(DateTime? opensAt = null)
        {
            Db.QuestionTypes.Add(new QuestionType { Id = 1, Name = QuestionTypes.MultipleChoice });
            var web = new Section { Name = "Web Development" };
            Db.Sections.Add(web);
            Db.SaveChanges();
            Db.Questions.Add(new Question { QuestionTitle = "Pick one", QuestionTypeId = 1, SectionId = web.Id, Score = 1 });

            Attempt = new Attempt { Section = web.Name, ChoiceNumber = 1, Password = ExamPassword };
            if (opensAt is { } start)
            {
                Attempt.SetSchedule(DateOnly.FromDateTime(start), TimeOnly.FromDateTime(start));
            }

            var applicant = new Applicant
            {
                FirstName = "Ana", LastName = "Cruz", StudentNo = StudentNo, Email = "ana@example.test",
                AcademicYear = "2026-2027", UserId = UserId,
            };
            applicant.Attempts.Add(Attempt);
            Db.Applicants.Add(applicant);
            Db.SaveChanges();

            Users.Setup(m => m.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(UserId);
            Users.Setup(m => m.GetUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(User);
        }

        public ApplicantPortalModel Portal(string studentNo = StudentNo, string password = ExamPassword)
        {
            var mapper = new Mock<IMapper>();
            mapper.Setup(m => m.Map<Models.Dtos.ApplicantDto>(It.IsAny<object>())).Returns(new Models.Dtos.ApplicantDto());

            var model = new ApplicantPortalModel(Db, Users.Object, mapper.Object, Access.Object)
            {
                ExamSignIn = new ApplicantPortalModel.ExamSignInInput { StudentNo = studentNo, ExamPassword = password },
            };
            TestSupport.Attach(model, TestSupport.PrincipalFor(AppRoles.Applicant));
            return model;
        }

        public TakeModel Take()
        {
            var notifications = new NotificationService(Db, Mock.Of<IHubContext<NotificationHub>>(), Mock.Of<IMapper>(), Users.Object);
            var model = new TakeModel(
                Db, Users.Object, new QuestionChoiceService(Db), notifications, NullLogger<TakeModel>.Instance, Access.Object);
            TestSupport.Attach(model, TestSupport.PrincipalFor(AppRoles.Applicant));
            return model;
        }

        public void AssertNotSignedIn() =>
            Access.Verify(a => a.Grant(It.IsAny<HttpContext>(), It.IsAny<int>()), Times.Never);
    }

    private static void AssertSentToSignIn(IActionResult result)
    {
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal("/ApplicantPortal", redirect.PageName);
        Assert.Equal(true, redirect.RouteValues!["examSignIn"]);
    }

    [Theory]
    [InlineData(StudentNo, ExamPassword)]
    [InlineData("  2026-0042 ", " ay2728web4821 ")]
    public async Task RightDetails_OpenTheExam(string studentNo, string password)
    {
        var f = new Fixture();

        var result = await f.Portal(studentNo, password).OnPostStartExamAsync();

        Assert.Equal("/Attempts/Take", Assert.IsType<RedirectToPageResult>(result).PageName);
        f.Access.Verify(a => a.Grant(It.IsAny<HttpContext>(), f.Attempt.Id), Times.Once);
        f.Users.Verify(m => m.ResetAccessFailedCountAsync(f.User), Times.Once);
        Assert.True(Assert.Single(await f.Db.AuditLogs.ToListAsync()).IsActive);
    }

    [Theory]
    [InlineData("2026-9999", ExamPassword)]
    [InlineData(StudentNo, "AY2728WEB0000")]
    public async Task WrongDetails_KeepTheDialogOpenAndCountTowardLockout(string studentNo, string password)
    {
        var f = new Fixture();
        var model = f.Portal(studentNo, password);

        var result = await model.OnPostStartExamAsync();

        Assert.IsType<PageResult>(result);
        Assert.True(model.ShowExamSignIn);
        Assert.Contains("The student number or exam password is incorrect.",
            model.ModelState[string.Empty]!.Errors.Select(e => e.ErrorMessage));
        f.Users.Verify(m => m.AccessFailedAsync(f.User), Times.Once);
        f.AssertNotSignedIn();
    }

    [Fact]
    public async Task ALockedOutAccount_IsRefusedEvenWithTheRightDetails()
    {
        var f = new Fixture();
        f.Users.Setup(m => m.IsLockedOutAsync(f.User)).ReturnsAsync(true);

        Assert.IsType<PageResult>(await f.Portal().OnPostStartExamAsync());

        f.AssertNotSignedIn();
    }

    [Fact]
    public async Task AnExamThatHasNotStarted_CannotBeSignedInto()
    {
        var f = new Fixture(opensAt: ExamClock.Now.Date.AddDays(2).AddHours(8));

        Assert.IsType<PageResult>(await f.Portal().OnPostStartExamAsync());

        f.AssertNotSignedIn();
    }

    [Fact]
    public async Task ExamPage_WithoutSigningIn_SendsTheApplicantToTheSignIn()
    {
        var f = new Fixture();

        AssertSentToSignIn(await f.Take().OnGetAsync());
        AssertSentToSignIn(await f.Take().OnPostAsync(1, "submit"));
        Assert.Null((await f.Db.Attempts.SingleAsync()).DateTaken);
    }

    [Fact]
    public async Task ExamPage_AfterASubmission_KeepsTheScoreOnScreenBeforeTheNextSignIn()
    {
        var f = new Fixture();
        var model = f.Take();
        model.SubmittedScore = 1;

        var result = await model.OnGetAsync();

        Assert.IsType<PageResult>(result);
        Assert.True(model.NeedsExamSignIn);
    }

    [Fact]
    public async Task ExamPage_AfterSigningIn_ShowsTheQuestions()
    {
        var f = new Fixture();
        f.Access.Setup(a => a.IsGranted(It.IsAny<HttpContext>(), f.Attempt.Id)).Returns(true);
        var model = f.Take();

        Assert.IsType<PageResult>(await model.OnGetAsync());

        Assert.NotEmpty(model.CurrentPageQuestions);
    }

    [Fact]
    public void Cookie_GrantsOnlyTheExamThatWasSignedInto()
    {
        var access = new ExamAccessCookie(new EphemeralDataProtectionProvider());
        var signIn = new DefaultHttpContext();
        access.Grant(signIn, 7);
        var cookie = signIn.Response.Headers.SetCookie.ToString().Split(';')[0];

        var next = new DefaultHttpContext();
        next.Request.Headers.Cookie = cookie;
        var forged = new DefaultHttpContext();
        forged.Request.Headers.Cookie = $"{ExamAccessCookie.CookieName}=7";

        Assert.True(access.IsGranted(next, 7));
        Assert.False(access.IsGranted(next, 8));
        Assert.False(access.IsGranted(forged, 7));
        Assert.False(access.IsGranted(new DefaultHttpContext(), 7));
    }
}
