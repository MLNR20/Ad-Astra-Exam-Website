using AAExamManagementSystem.Models.Entities;
using AAExamManagementSystem.Repository;
using Microsoft.EntityFrameworkCore;

namespace AAExamManagementSystem.Services;

/// <summary>
/// Decides which of an applicant's exams comes next, so the exam page and the sign-in on the applicant portal
/// always mean the same one.
/// </summary>
public static class ExamQueue
{
    /// <summary>
    /// The first untaken attempt, in signup order, whose department has questions, along with the department's
    /// name. Both are null when there is none.
    /// </summary>
    public static async Task<(Attempt? Attempt, string? SectionName)> NextAsync(
        ApplicationDbContext context, IEnumerable<Attempt> attempts)
    {
        foreach (var pending in attempts.Where(a => a.DateTaken is null).OrderBy(a => a.Id))
        {
            var sectionName = await ResolveSectionNameAsync(context, pending.Section);
            if (sectionName is not null)
            {
                return (pending, sectionName);
            }
        }

        return (null, null);
    }

    private static async Task<string?> ResolveSectionNameAsync(ApplicationDbContext context, string? choice)
    {
        if (string.IsNullOrWhiteSpace(choice))
        {
            return null;
        }

        var trimmedChoice = choice.Trim();

        var hasQuestions = await context.Questions
            .AnyAsync(q => q.IsActive && q.Section.IsActive && q.Section.Name.ToLower() == trimmedChoice.ToLower());

        if (!hasQuestions)
        {
            return null;
        }

        return await context.Sections
            .Where(s => s.IsActive && s.Name.ToLower() == trimmedChoice.ToLower())
            .Select(s => s.Name)
            .FirstAsync();
    }
}
