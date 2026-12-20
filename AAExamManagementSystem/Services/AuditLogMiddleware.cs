using System.Security.Claims;
using System.Text;
using AAExamManagementSystem.Models.Entities;
using AAExamManagementSystem.Repository;
using Microsoft.AspNetCore.Mvc.Abstractions;

namespace AAExamManagementSystem.Services;

// Watches every request and records what it did to the data: creates, updates and deletes from what was
// actually saved (so a rejected form logs nothing), and reads when a signed-in user opens a single record.
public class AuditLogMiddleware
{
    private const int MaxListedChanges = 20;
    private const int MaxNameLength = 60;

    private readonly RequestDelegate _next;
    private readonly ILogger<AuditLogMiddleware> _logger;

    public AuditLogMiddleware(RequestDelegate next, ILogger<AuditLogMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, AuditTrail trail, IServiceScopeFactory scopes)
    {
        var completed = false;
        try
        {
            await _next(context);
            completed = true;
        }
        finally
        {
            // Runs after a failure too: whatever was saved before the error still happened.
            var entry = Describe(context, trail);
            if (entry is not null)
            {
                entry.IsActive = completed && context.Response.StatusCode < StatusCodes.Status400BadRequest;
                await SaveAsync(entry, scopes);
            }
        }
    }

    private static AuditLog? Describe(HttpContext context, AuditTrail trail)
    {
        if (trail.SelfAudited)
        {
            return null;
        }

        var action = context.GetEndpoint()?.Metadata.GetMetadata<ActionDescriptor>();
        var resource = action is null ? null : ResourceOf(action);
        var request = $"{context.Request.Method} {context.Request.Path}";
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (trail.Changes.Count > 0)
        {
            return new AuditLog
            {
                Type = PrimaryAction(trail.Changes, resource),
                ResponseBody = $"{Summarize(trail.Changes)}\n{request}",
                CreatedById = userId,
            };
        }

        var id = context.Request.RouteValues["id"]?.ToString() ?? context.Request.Query["id"].ToString();
        if (resource is null
            || string.IsNullOrEmpty(id)
            || userId is null
            || !HttpMethods.IsGet(context.Request.Method)
            || context.Response.StatusCode != StatusCodes.Status200OK)
        {
            return null;
        }

        return new AuditLog
        {
            Type = AuditActions.Read,
            ResponseBody = $"Viewed {resource} {id}\n{request}",
            CreatedById = userId,
        };
    }

    // "/Departments/Edit" and RolesController both name the record they manage: Department, Role.
    private static string? ResourceOf(ActionDescriptor action)
    {
        if (action.RouteValues.TryGetValue("page", out var page) && page is not null)
        {
            return page.Trim('/').Split('/')[0].TrimEnd('s');
        }

        return action.RouteValues.TryGetValue("controller", out var controller) ? controller?.TrimEnd('s') : null;
    }

    // A request can touch several records (a question and its choices); the one the page manages names it.
    private static string PrimaryAction(IReadOnlyList<AuditChange> changes, string? resource)
    {
        var primary = changes.FirstOrDefault(c => c.Entity == resource);
        if (primary is not null)
        {
            return primary.Action;
        }

        var actions = changes.Select(c => c.Action).Distinct().ToList();
        return actions.Count == 1 ? actions[0] : AuditActions.Update;
    }

    private static string Summarize(IReadOnlyList<AuditChange> changes)
    {
        var text = new StringBuilder();
        foreach (var change in changes.Take(MaxListedChanges))
        {
            if (text.Length > 0)
            {
                text.Append('\n');
            }

            text.Append(change.Action).Append(' ').Append(change.Entity);

            if (change.Name is { } name)
            {
                text.Append(" '").Append(name.Length > MaxNameLength ? name[..MaxNameLength] + "…" : name).Append('\'');
            }

            text.Append(" (").Append(change.Key).Append(')');

            if (change.Fields.Count > 0)
            {
                text.Append(": ").AppendJoin(", ", change.Fields);
            }
        }

        if (changes.Count > MaxListedChanges)
        {
            text.Append("\n+").Append(changes.Count - MaxListedChanges).Append(" more");
        }

        return text.ToString();
    }

    private async Task SaveAsync(AuditLog entry, IServiceScopeFactory scopes)
    {
        try
        {
            // A context of its own: saving through the request's would also flush edits a handler abandoned.
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.AuditLogs.Add(entry);
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            // The user's action has already happened; losing its log entry mustn't turn it into an error.
            _logger.LogError(ex, "Could not write the {Type} audit log entry.", entry.Type);
        }
    }
}
