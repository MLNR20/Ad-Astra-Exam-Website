using AAExamManagementSystem.Data;
using AAExamManagementSystem.Hubs;
using AAExamManagementSystem.Models.Entities;
using AAExamManagementSystem.Models.Mapping;
using AAExamManagementSystem.Repository;
using AAExamManagementSystem.Services;
using Asp.Versioning;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

// Keep local and unspecified-kind DateTime values working: Npgsql 6+ otherwise only accepts UTC DateTimes.
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var builder = WebApplication.CreateBuilder(args);

// Secrets such as the Gmail app password live in a git-ignored .env at the repository root.
builder.Configuration.AddEnvFile(builder.Environment.ContentRootPath);

// Exam slots are booked in local time (Philippine time by default), whatever time zone the host runs in.
ExamClock.Configure(builder.Configuration["Exam:TimeZone"]);

// Add services to the container.
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToPage("/Index");
    options.Conventions.AllowAnonymousToPage("/Login");
    options.Conventions.AllowAnonymousToPage("/ApplicantLogin");
    options.Conventions.AllowAnonymousToPage("/Signup");
    options.Conventions.AllowAnonymousToPage("/ForgotPassword");
    options.Conventions.AllowAnonymousToPage("/ForgotPasswordConfirmation");
    options.Conventions.AllowAnonymousToPage("/ResetPassword");
    options.Conventions.AllowAnonymousToPage("/ResetPasswordConfirmation");
});
builder.Services.AddControllers();
builder.Services.AddSignalR();
builder.Services.AddAutoMapper(cfg => { }, typeof(MappingProfile));

// PostgreSQL by default; set Database:Provider to SqlServer to run on SQL Server (each has its own migrations).
var databaseProvider = DatabaseProvider.Parse(builder.Configuration[DatabaseProvider.ConfigKey]);
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    DatabaseProvider.Configure(options, databaseProvider, builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddScoped<DbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());

builder.Services.AddIdentity<ApplicationUser, ApplicationRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

// Archived users keep their username and email but no longer hold them, so lookups skip them.
builder.Services.Replace(ServiceDescriptor.Scoped<IUserStore<ApplicationUser>, ActiveUserStore>());

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Login";
    options.AccessDeniedPath = "/Login";

    // The auth cookie is short-lived; RefreshTokenMiddleware renews it from the 7-day refresh token.
    options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
    options.SlidingExpiration = true;

    // API callers get a status code rather than a redirect to the login page.
    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
});

builder.Services.Configure<CookiePolicyOptions>(CookieSecurity.Configure);

builder.Services.AddScoped<IClaimsTransformation, ActiveRoleClaimsTransformation>();
builder.Services.AddScoped<ActiveNameValidator>();
builder.Services.AddScoped<ActiveQuestionValidator>();
builder.Services.AddScoped<ActiveCorrectChoiceValidator>();
builder.Services.AddScoped<ActiveIdentityValidator>();
builder.Services.AddSingleton<IValidationAttributeAdapterProvider, UniqueActiveNameAdapterProvider>();

builder.Services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<IRoleService, RoleService>();
builder.Services.AddScoped<IRoleAssignmentService, RoleAssignmentService>();
builder.Services.AddScoped<ISectionService, SectionService>();
builder.Services.AddScoped<IDepartmentService, DepartmentService>();
builder.Services.AddScoped<ICourseService, CourseService>();
builder.Services.AddScoped<IChoiceService, ChoiceService>();
builder.Services.AddScoped<IQuestionService, QuestionService>();
builder.Services.AddScoped<QuestionChoiceService>();
builder.Services.AddScoped<IQuestionChoiceService>(sp => sp.GetRequiredService<QuestionChoiceService>());
builder.Services.AddScoped<NotificationService>();

builder.Services.Configure<RefreshTokenSettings>(builder.Configuration.GetSection("RefreshToken"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IRefreshTokenService, RefreshTokenService>();

builder.Services.Configure<EmailSettings>(builder.Configuration.GetSection("Email"));
builder.Services.PostConfigure<EmailSettings>(settings =>
    settings.Password = builder.Configuration["ad-astra-exam-password"]);
builder.Services.AddSingleton<IRegistrationNotifier, SmtpRegistrationNotifier>();

// Migrate and seed in the background so the server is already listening, and /healthz answering, while it runs.
builder.Services.AddSingleton<DatabaseInitializationState>();
builder.Services.AddSingleton<IDatabaseBootstrapper, DatabaseBootstrapper>();
builder.Services.AddHostedService<DatabaseInitializer>();

// Pings the site's own /healthz so a free-tier host does not put it to sleep. Off unless an address is known;
// Render supplies RENDER_EXTERNAL_URL on its own.
var keepAlive = builder.Configuration.GetSection("KeepAlive").Get<KeepAliveSettings>() ?? new KeepAliveSettings();
keepAlive.Url = string.IsNullOrWhiteSpace(keepAlive.Url) ? builder.Configuration["RENDER_EXTERNAL_URL"] : keepAlive.Url;
builder.Services.AddSingleton(keepAlive);
builder.Services.AddHttpClient("keep-alive", client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHostedService(sp => new KeepAliveService(
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("keep-alive"),
    sp.GetRequiredService<KeepAliveSettings>(),
    sp.GetRequiredService<ILogger<KeepAliveService>>()));

builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = true;
    options.ReportApiVersions = true;
}).AddMvc().AddApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
    options.SubstituteApiVersionInUrl = true;
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

// Holds back everything but /healthz until the database is ready (see DatabaseInitializer).
app.UseMiddleware<StartupGateMiddleware>();

app.UseHttpsRedirection();

app.UseRouting();

// Ahead of everything that writes a cookie.
app.UseCookiePolicy();

app.UseAuthentication();
app.UseMiddleware<RefreshTokenMiddleware>();
app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();
app.MapControllers();
// Anonymous and database-free, so an uptime monitor can keep a free-tier host awake.
app.MapGet("/healthz", () => Results.Ok("healthy"))
   .AllowAnonymous();
app.MapHub<NotificationHub>("/hubs/notifications");

app.Run();
