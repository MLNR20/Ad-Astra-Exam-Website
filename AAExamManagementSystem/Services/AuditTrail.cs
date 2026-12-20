using AAExamManagementSystem.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AAExamManagementSystem.Services;

public static class AuditActions
{
    public const string Create = "Create";
    public const string Read = "Read";
    public const string Update = "Update";
    public const string Delete = "Delete";
}

/// <summary>One record written during a request. Holds property names only, never their values.</summary>
public sealed record AuditChange(string Action, string Entity, string Key, string? Name, IReadOnlyList<string> Fields);

/// <summary>
/// The records a single request actually saved. <see cref="AuditChangeInterceptor"/> fills it and
/// <see cref="AuditLogMiddleware"/> turns it into an audit log entry once the request is done.
/// </summary>
public sealed class AuditTrail
{
    private static readonly string[] NameProperties = ["Name", "UserName", "Title", "QuestionTitle", "ChoiceText"];

    // Bookkeeping columns that change on their own and say nothing about what the user did.
    private static readonly HashSet<string> IgnoredFields = ["DateUpdated", "ConcurrencyStamp", "SecurityStamp", "NormalizedName"];

    private readonly List<AuditChange> _changes = [];
    private readonly List<(EntityEntry Entry, AuditChange Change)> _pending = [];

    public IReadOnlyList<AuditChange> Changes => _changes;

    /// <summary>True when the request wrote its own audit entry (sign-in, sign-out), so no second one is needed.</summary>
    public bool SelfAudited { get; private set; }

    internal void Capture(DbContext context)
    {
        _pending.Clear();
        context.ChangeTracker.DetectChanges();

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (entry.Entity is AuditLog)
            {
                SelfAudited = true;
                continue;
            }

            // Sessions and notifications are side effects of other actions, not records anyone manages.
            if (entry.Entity is RefreshToken or Notification)
            {
                continue;
            }

            _pending.Add((entry, Describe(entry)));
        }
    }

    internal void Commit()
    {
        foreach (var (entry, change) in _pending)
        {
            // Database-generated keys only exist once the insert has run.
            _changes.Add(change.Action == AuditActions.Create ? change with { Key = KeyOf(entry) } : change);
        }

        _pending.Clear();
    }

    internal void Discard() => _pending.Clear();

    private static AuditChange Describe(EntityEntry entry)
    {
        var fields = entry.State == EntityState.Modified
            ? entry.Properties
                .Where(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue))
                .Select(p => p.Metadata.Name)
                .Where(name => !IgnoredFields.Contains(name) && !name.StartsWith("Normalized"))
                .ToList()
            : [];

        var action = entry.State switch
        {
            EntityState.Added => AuditActions.Create,
            EntityState.Deleted => AuditActions.Delete,
            _ => IsSoftDelete(entry, fields) ? AuditActions.Delete : AuditActions.Update
        };

        var entity = entry.Metadata.ShortName() switch
        {
            nameof(ApplicationUser) => "User",
            nameof(ApplicationRole) => "Role",
            nameof(ApplicationUserRole) => "RoleAssignment",
            var other => other
        };

        var name = NameProperties
            .Select(p => entry.Metadata.FindProperty(p) is null ? null : entry.Property(p).CurrentValue as string)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

        return new AuditChange(action, entity, KeyOf(entry), name, fields);
    }

    // The app mostly "deletes" by flagging a record, which reaches the database as an update.
    private static bool IsSoftDelete(EntityEntry entry, List<string> changed) =>
        (changed.Contains("IsDeleted") && entry.Property("IsDeleted").CurrentValue is true)
        || (changed.Contains("IsActive") && entry.Property("IsActive").CurrentValue is false);

    private static string KeyOf(EntityEntry entry) =>
        string.Join(", ", entry.Metadata.FindPrimaryKey()!.Properties.Select(p => entry.Property(p.Name).CurrentValue));
}

/// <summary>Reports each successful save to the request's <see cref="AuditTrail"/>.</summary>
public sealed class AuditChangeInterceptor(AuditTrail trail) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        trail.Capture(eventData.Context!);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
        new(SavingChanges(eventData, result));

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        trail.Commit();
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default) =>
        new(SavedChanges(eventData, result));

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => trail.Discard();

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        trail.Discard();
        return Task.CompletedTask;
    }
}
