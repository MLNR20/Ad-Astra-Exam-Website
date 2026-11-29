using AAExamManagementSystem.Models.Dtos;
using AAExamManagementSystem.Models.Entities;
using AAExamManagementSystem.Pages;
using AAExamManagementSystem.Repository;
using AAExamManagementSystem.Services;
using AutoMapper;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Moq;

namespace AAExamManagementSystem.Tests;

public class SignupEmailTests
{
    [Fact]
    public async Task ASuccessfulSignup_EmailsEachExamWithTheAttemptsPassword()
    {
        var db = TestSupport.CreateContext();
        db.QuestionTypes.Add(new QuestionType { Id = 1, Name = QuestionTypes.MultipleChoice });
        foreach (var name in new[] { "Web Development", "Marketing" })
        {
            var section = new Section { Name = name };
            section.Questions.Add(new Question { QuestionTitle = $"{name} question", QuestionTypeId = 1 });
            db.Sections.Add(section);
        }
        db.SaveChanges();

        var userManager = TestSupport.CreateUserManager();
        userManager.Setup(m => m.CreateAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);
        userManager.Setup(m => m.AddToRoleAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);

        var applicant = new Applicant
        {
            FirstName = "Ana", LastName = "Cruz", StudentNo = "2026-1", AcademicYear = "2026-2027",
        };
        var mapper = new Mock<IMapper>();
        mapper.Setup(m => m.Map<Applicant>(It.IsAny<object>())).Returns(applicant);

        IReadOnlyList<RegisteredExam>? emailed = null;
        var notifier = new Mock<IRegistrationNotifier>();
        notifier
            .Setup(n => n.NotifyRegistration(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<RegisteredExam>>()))
            .Callback((string _, string _, string _, string _, string _, IReadOnlyList<RegisteredExam> exams) => emailed = exams);

        var day = DateOnly.FromDateTime(ExamClock.Now.AddDays(2));
        var model = new SignupModel(
            userManager.Object,
            TestSupport.CreateSignInManager(userManager.Object).Object,
            Mock.Of<IGenericRepository<Applicant>>(),
            mapper.Object,
            db,
            notifier.Object)
        {
            Input = new ApplicantRegisterDto
            {
                UserName = "ana", Password = "secret-password", Email = "ana@example.test", StudentNo = "2026-1",
                FirstChoice = "Web Development", FirstExamDate = day, FirstExamTime = ExamSchedule.Slots[0],
                SecondChoice = "Marketing", SecondExamDate = day, SecondExamTime = ExamSchedule.Slots[1],
            },
        };
        TestSupport.Attach(model, TestSupport.PrincipalFor());

        var result = await model.OnPostAsync();

        Assert.Equal("/SignupSuccess", Assert.IsType<RedirectToPageResult>(result).PageName);
        Assert.Equal(applicant.Attempts.Select(a => new RegisteredExam(a.Section!, a.Password)), emailed);
        Assert.Equal(new[] { "Web Development", "Marketing" }, emailed!.Select(e => e.Department));
        Assert.All(emailed!, exam => Assert.False(string.IsNullOrEmpty(exam.Password)));
    }
}
