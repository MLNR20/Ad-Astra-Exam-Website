# Ad Astra Exam Management System

A web application for running recruitment entrance exams. Applicants register and book their exam slots, department editors review and grade the submissions, and administrators manage the question bank, users and departments.

Built with ASP.NET Core (.NET 10), Razor Pages, Entity Framework Core, SQL Server and SignalR. This is a portfolio project.

## Features

**Applicants**

- Register through a step-by-step form, pick a first and second choice department, and book a 90-minute slot for each
- Receive a styled HTML registration email with the password for each exam (when SMTP is configured)
- Sign in with their student number and exam password to start an exam
- Take a multi-page exam that opens at the booked time and saves progress between pages
- Track submitted attempts in the applicant portal, and apply again as a returning applicant

**Department editors and staff**

- Dashboard of applicants and attempts for their own department
- Live notifications when an exam is submitted
- Look up an applicant's exam password, for anyone who doesn't have it from email (editors and administrators)
- Automatic scoring for multiple-choice questions, manual grading for written answers, then approval
- Question authoring and exam page layout
- Exam preview, and editors can add staff to their department

**Administrators**

- Manage departments, sections, courses, users, roles, role assignments and announcements
- Analytics on applicants, scores and the question bank
- Audit log of sign-ins, sign-outs, and every record created, viewed, updated or deleted

**Security and platform**

- ASP.NET Core Identity with role-based authorization and account lockout
- Short-lived auth cookie renewed by a rotating 7-day refresh token (stored hashed, with reuse detection)
- Versioned REST API under `/api/v1`
- Soft deletes, and exam times handled in a configurable time zone (Philippine time by default)

## Tech stack

| Area | Technology |
|---|---|
| Web | ASP.NET Core Razor Pages and Web API (.NET 10) |
| Data | Entity Framework Core 10, SQL Server |
| Auth | ASP.NET Core Identity (cookies and refresh tokens) |
| Real time | SignalR |
| Mapping | AutoMapper |
| Front end | Bootstrap 5, Bootstrap Icons, SweetAlert, vanilla JavaScript |
| Tests | xUnit, Moq, EF Core InMemory |
| Delivery | Docker, GitHub Actions to Azure App Service |

## Getting started

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- SQL Server (Developer, Express or LocalDB)

### Run locally

1. Clone the repository.

   ```powershell
   git clone https://github.com/MLNR20/Ad-Astra-Exam-Website.git
   ```

   ```powershell
   cd Ad-Astra-Exam-Website
   ```

2. Point the app at your database. The default in `AAExamManagementSystem/appsettings.json` is a SQL Server instance on `localhost` with Windows authentication and a database named `EMS_dv`. To use something else, such as LocalDB, override it in your terminal:

   ```powershell
   $env:ConnectionStrings__DefaultConnection = "Server=(localdb)\MSSQLLocalDB;Database=AdAstraExam;Trusted_Connection=True"
   ```

3. Start the app.

   ```powershell
   dotnet run --project AAExamManagementSystem --launch-profile http
   ```

4. Open <http://localhost:5240>.

The first start creates the database, applies all migrations and seeds roles, departments, sample users and the exam questions, so it takes longer than later starts.

The refresh-token cookie is marked `Secure`. To try "Remember me" and silent session renewal, run over HTTPS instead and open <https://localhost:7216>:

```powershell
dotnet dev-certs https --trust
```

```powershell
dotnet run --project AAExamManagementSystem --launch-profile https
```

## Trying it out

| Sign-in page | Who it is for |
|---|---|
| `/Login` | Administrators and staff |
| `/ApplicantLogin` | Applicants |
| `/Signup` | New applicant registration |

Some of the seeded staff accounts:

| Username | Role | Department |
|---|---|---|
| `wdeditor` | Editor | Web Development |
| `mkeditor` | Editor | Marketing |
| `jsmith` | Instructor | Assigned at random |
| `fpatel` | Staffer | Assigned at random |

Seeded accounts, including the administrator, and their local passwords are defined in [`IdentitySeeder.cs`](AAExamManagementSystem/Data/IdentitySeeder.cs).

"Forgot password" emails a reset link to the account's address. When running in Development without email configured, the link appears on the confirmation page instead.

To try the applicant journey, register a new applicant at `/Signup`. The seeded applicant users have no applicant profile, so they cannot take an exam. Slots start every 90 minutes from 8:00 AM (the last at 6:30 PM, Philippine time), only upcoming ones can be booked, and an exam stays closed until its slot begins. Book the next slot to avoid a long wait.

Once the slot begins, "Take exam" on the applicant portal asks for the student number and an exam password. The registration email lists the password when email is configured. Otherwise, find it by signing in as an administrator, or as that department's editor, and opening the applicant under **Applicants**. Applying again as a returning applicant doesn't send an email, so those passwords come from staff.

## Configuration

Settings come from `appsettings.json` and can be overridden with environment variables.

| Environment variable | Purpose | Default |
|---|---|---|
| `ConnectionStrings__DefaultConnection` | SQL Server connection string | `localhost`, database `EMS_dv` |
| `ad-astra-exam-password` | SMTP password or relay key. Registration and password reset emails are skipped when empty | empty |
| `App__PublicUrl` | Public address of the site, used in password reset links | the Azure App Service host name, or the request address in Development |
| `Email__Host` | SMTP server | `smtp.gmail.com` |
| `Email__Port` | SMTP port | `587` |
| `Email__From` | Sender address | set in `appsettings.json` |
| `Email__Username` | SMTP login, if it differs from the sender | the sender address |
| `Exam__TimeZone` | Time zone used for exam slots | `Asia/Manila` |
| `RefreshToken__LifetimeDays` | Maximum length of a refreshed session | `7` |

For the email password, you can copy `.env.example` to `.env` (ignored by Git) and fill it in:

```powershell
Copy-Item .env.example .env
```

The `.env` file only fills in settings that are not already set, so use real environment variables to override anything in `appsettings.json`.

## Tests

```powershell
dotnet test
```

The suite covers services, page handlers, authorization rules, refresh tokens, exam scheduling and seeded data. It uses the EF Core in-memory provider, so no SQL Server is needed.

## Docker

```powershell
docker build -t adastra-exam .
```

```powershell
docker run -p 8080:8080 -e "ConnectionStrings__DefaultConnection=Server=host.docker.internal,1433;Database=AdAstraExam;User Id=<user>;Password=<password>;TrustServerCertificate=True" adastra-exam
```

The container needs a SQL Server it can reach over the network, using SQL authentication. It listens on <http://localhost:8080> and applies migrations on start.

## Deployment

Pushing to `main` runs [the GitHub Actions workflow](.github/workflows/main_adastraexamweb.yml), which builds the solution and deploys it to Azure App Service. The App Service must provide the connection string and any email settings. Password reset links use the App Service host name unless `App__PublicUrl` is set, for example to a custom domain. Other hosts must set `App__PublicUrl`.

## Project structure

```
AAExamManagementSystem/              Web app: pages, API controllers, services, SignalR hub, seeder
AAExamManagementSystem.Models/       Entities, DTOs, mapping profile
AAExamManagementSystem.Repository/   DbContext, repositories, unit of work, migrations
AAExamManagementSystem.Tests/        xUnit tests
docs/                                Architecture notes
```

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the request pipeline, authentication flow, domain model and CRUD pattern. It was written on 2026-10-26, so some details have changed since.
