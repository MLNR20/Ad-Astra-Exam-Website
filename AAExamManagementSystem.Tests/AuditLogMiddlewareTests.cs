using System.Security.Claims;
using AAExamManagementSystem.Models.Entities;
using AAExamManagementSystem.Repository;
using AAExamManagementSystem.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AAExamManagementSystem.Tests;

public class AuditLogMiddlewareTests
{
    private readonly ServiceProvider _services;

    public AuditLogMiddlewareTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddScoped<AuditTrail>()
            .AddScoped<AuditChangeInterceptor>()
            .AddDbContext<ApplicationDbContext>((sp, options) => options
                .UseInMemoryDatabase(database)
                .AddInterceptors(sp.GetRequiredService<AuditChangeInterceptor>()))
            .BuildServiceProvider();
    }

    // Runs one request through the middleware, with the handler standing in for the page or controller.
    private async Task RunAsync(
        string method,
        string page,
        Func<ApplicationDbContext, HttpContext, Task> handler,
        string? id = null,
        bool signedIn = true)
    {
        await using var scope = _services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = method;
        context.Request.Path = id is null ? page : $"{page}/{id}";
        if (id is not null)
        {
            context.Request.RouteValues["id"] = id;
        }

        if (signedIn)
        {
            context.User = TestSupport.PrincipalFor(Roles.Admin);
        }

        var descriptor = new PageActionDescriptor { RouteValues = new Dictionary<string, string?> { ["page"] = page } };
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(descriptor), page));

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var middleware = new AuditLogMiddleware(c => handler(db, c), NullLogger<AuditLogMiddleware>.Instance);
        await middleware.InvokeAsync(
            context,
            scope.ServiceProvider.GetRequiredService<AuditTrail>(),
            _services.GetRequiredService<IServiceScopeFactory>());
    }

    private async Task<T> QueryAsync<T>(Func<ApplicationDbContext, Task<T>> query)
    {
        await using var scope = _services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private Task<List<AuditLog>> LogsAsync() => QueryAsync(db => db.AuditLogs.ToListAsync());

    private async Task<Department> SeedDepartmentAsync()
    {
        var department = new Department { Name = "Engineering" };
        await QueryAsync(async db =>
        {
            db.Departments.Add(department);
            return await db.SaveChangesAsync();
        });
        return department;
    }

    [Fact]
    public async Task Creating_a_record_is_logged_with_its_name_key_and_user()
    {
        var department = new Department { Name = "Engineering" };

        await RunAsync("POST", "/Departments/Index", async (db, _) =>
        {
            db.Departments.Add(department);
            await db.SaveChangesAsync();
        });

        var log = Assert.Single(await LogsAsync());
        Assert.Equal("Create", log.Type);
        Assert.Contains($"Create Department 'Engineering' ({department.Id})", log.ResponseBody);
        Assert.Contains("POST /Departments/Index", log.ResponseBody);
        Assert.Equal("test-user", log.CreatedById);
        Assert.True(log.IsActive);
    }

    [Fact]
    public async Task An_update_lists_the_changed_fields_but_not_their_values()
    {
        var id = (await SeedDepartmentAsync()).Id;

        await RunAsync("POST", "/Departments/Edit", async (db, _) =>
        {
            var department = await db.Departments.SingleAsync(d => d.Id == id);
            department.Name = "Nursing";
            department.DateUpdated = DateTime.UtcNow;
            db.Departments.Update(department);
            await db.SaveChangesAsync();
        });

        var log = Assert.Single(await LogsAsync());
        Assert.Equal("Update", log.Type);
        Assert.Contains("Update Department 'Nursing'", log.ResponseBody);
        Assert.Contains(": Name\n", log.ResponseBody);
        Assert.DoesNotContain("Engineering", log.ResponseBody);
    }

    [Fact]
    public async Task Deactivating_a_record_is_logged_as_a_delete()
    {
        var id = (await SeedDepartmentAsync()).Id;

        await RunAsync("POST", "/Departments/Index", async (db, _) =>
        {
            var department = await db.Departments.SingleAsync(d => d.Id == id);
            department.IsActive = false;
            await db.SaveChangesAsync();
        });

        Assert.Equal("Delete", Assert.Single(await LogsAsync()).Type);
    }

    [Fact]
    public async Task Removing_a_record_is_logged_as_a_delete()
    {
        var id = (await SeedDepartmentAsync()).Id;

        await RunAsync("POST", "/Departments/Index", async (db, _) =>
        {
            db.Departments.Remove(await db.Departments.SingleAsync(d => d.Id == id));
            await db.SaveChangesAsync();
        });

        Assert.Equal("Delete", Assert.Single(await LogsAsync()).Type);
    }

    [Fact]
    public async Task The_record_the_page_manages_names_a_request_that_touches_several()
    {
        var id = (await SeedDepartmentAsync()).Id;

        await RunAsync("POST", "/Departments/Edit", async (db, _) =>
        {
            db.Sections.Add(new Section { Name = "Math" });
            var department = await db.Departments.SingleAsync(d => d.Id == id);
            department.Name = "Nursing";
            await db.SaveChangesAsync();
        });

        var log = Assert.Single(await LogsAsync());
        Assert.Equal("Update", log.Type);
        Assert.Contains("Create Section 'Math'", log.ResponseBody);
    }

    [Fact]
    public async Task Opening_one_record_is_logged_as_a_read()
    {
        await RunAsync("GET", "/Departments/Details", (_, _) => Task.CompletedTask, id: "42");

        var log = Assert.Single(await LogsAsync());
        Assert.Equal("Read", log.Type);
        Assert.Contains("Viewed Department 42", log.ResponseBody);
    }

    [Theory]
    [InlineData("GET", null, true, 200)]   // a list page, not one record
    [InlineData("GET", "42", false, 200)]  // nobody signed in
    [InlineData("GET", "42", true, 404)]   // nothing was there to read
    [InlineData("POST", "42", true, 200)]  // a rejected form: nothing saved
    public async Task Requests_that_read_or_change_no_record_are_not_logged(string method, string? id, bool signedIn, int status)
    {
        await RunAsync(method, "/Departments/Details", (_, context) =>
        {
            context.Response.StatusCode = status;
            return Task.CompletedTask;
        }, id, signedIn);

        Assert.Empty(await LogsAsync());
    }

    [Fact]
    public async Task A_request_that_writes_its_own_entry_gets_no_second_one()
    {
        await RunAsync("POST", "/Login", async (db, _) =>
        {
            db.Departments.Add(new Department { Name = "Engineering" });
            await db.SaveChangesAsync();
            db.AuditLogs.Add(new AuditLog { Type = "Login" });
            await db.SaveChangesAsync();
        });

        Assert.Equal("Login", Assert.Single(await LogsAsync()).Type);
    }

    [Fact]
    public async Task Session_tokens_are_not_logged()
    {
        await RunAsync("POST", "/Dashboard", async (db, _) =>
        {
            db.RefreshTokens.Add(new RefreshToken { UserId = "test-user", TokenHash = "hash" });
            await db.SaveChangesAsync();
        });

        Assert.Empty(await LogsAsync());
    }

    [Fact]
    public async Task Writing_the_log_does_not_save_edits_the_handler_abandoned()
    {
        var id = (await SeedDepartmentAsync()).Id;

        await RunAsync("GET", "/Departments/Edit", async (db, _) =>
        {
            (await db.Departments.SingleAsync(d => d.Id == id)).Name = "Never saved";
        }, id: id.ToString());

        Assert.Equal("Engineering", (await QueryAsync(db => db.Departments.SingleAsync())).Name);
        Assert.Single(await LogsAsync());
    }

    [Fact]
    public async Task A_change_saved_before_the_request_failed_is_logged_as_failed()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync("POST", "/Departments/Index", async (db, _) =>
        {
            db.Departments.Add(new Department { Name = "Engineering" });
            await db.SaveChangesAsync();
            throw new InvalidOperationException();
        }));

        Assert.False(Assert.Single(await LogsAsync()).IsActive);
    }
}
