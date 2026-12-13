# Library Management System

An ASP.NET Core MVC application for managing a small library's catalog, physical book copies, user accounts, borrowing and returns, fines, and operational audit history. Access is divided among Admin, Librarian, and User roles.

This repository contains the application source, its Identity migrations, a separately managed SQL Server schema script for the library data, and automated tests. It does not include a database or production credentials.

## Contents

- [Features](#features)
- [Technology](#technology)
- [Architecture](#architecture)
- [Data model and business rules](#data-model-and-business-rules)
- [Prerequisites](#prerequisites)
- [Clone, restore, and build](#clone-restore-and-build)
- [Configure SQL Server and initialize databases](#configure-sql-server-and-initialize-databases)
- [Provision the first Admin](#provision-the-first-admin)
- [Run and test](#run-and-test)
- [Security and operations](#security-and-operations)
- [Troubleshooting](#troubleshooting)
- [Limitations and contribution notes](#limitations-and-contribution-notes)

## Features

### Authentication and authorization

- Sign-in and sign-out use ASP.NET Core Identity and its EF Core store.
- The application seeds the `Admin`, `Librarian`, and `User` roles when it starts. The required Identity tables must already exist and be reachable.
- Separate authorization policies protect the Admin, Librarian, and User areas. Account and book management are not public registration flows.
- Accounts have an `IsActive` flag. Inactive accounts cannot log in; cookie validation checks the active state and signs out an account that is no longer active.
- Passwords require at least 12 characters, including uppercase, lowercase, digit, and non-alphanumeric characters. Identity locks an account for 15 minutes after five failed attempts.
- The initial Admin is provisioned separately through an interactive console command (see below). Admin account management can create Librarian and User accounts, edit details, activate/deactivate accounts, and delete accounts subject to safeguards. The final active Admin cannot deactivate itself or be deleted; accounts with transaction history are preserved.

### Admin

The dashboard summarizes accounts by role and active state, active book titles, copy availability, active and overdue borrowings, paid and unpaid fine accounts, unpaid balance, and the latest ten audit events. The account management screens filter by role/status and support safe account lifecycle operations.

### Librarian

- Create and edit book-title records, search/filter the catalog, and deactivate or reactivate titles. Deactivation keeps historical records intact and removes the title from the user catalog.
- Add physical copies with unique accession numbers. Copies have only `Available` and `Borrowed` states in this implementation.
- Search registered User-role accounts, check eligibility, issue a specific available copy, and process its return.
- Search current and historical borrowing records and view borrowing details.
- Review fine accounts and their charge history, and mark eligible fine accounts paid using a protected confirmation that is checked against current database state.

### User

Users have a personal dashboard, borrowing history, current borrowing details and due dates, a fine list/charge history, and a catalog of active book titles. Catalog search matches title, ISBN, author names, category, and publisher. Catalog results show total and available physical copies.

### Borrowing, fines, and audit

- Borrowing is for a physical copy, not just a title. A title can have many individually tracked copies.
- A borrowing lasts 14 days. A User may have at most three active borrowings and cannot borrow while an active borrowing is overdue or an unpaid positive-balance fine exists. Inactive accounts and non-User roles cannot borrow.
- A fine is calculated on return from the borrowing-time price and fine-rate snapshots. The rate is `0.0005` (0.05%) of that price per completed overdue hour. Partial hours are ignored, and the result is rounded to two decimal places using midpoint rounding away from zero.
- Fine accounts are unique per borrower and physical copy; separate copies can therefore have separate fine balances. Fine status values are `Paid` and `Unpaid`, with the database enforcing status/balance consistency.
- Borrowing and account changes use database transactions where multiple records or the two contexts must stay consistent. SQL constraints, filtered unique indexes, rowversion tokens, and transaction/locking checks protect key concurrent operations.
- Administrative, catalog, borrowing, return, fine, and provisioning actions write audit records. Borrowing history and audit records are preserved rather than removed to hide old activity.

## Technology

| Technology | Version / use |
|---|---|
| C# / ASP.NET Core MVC | .NET 10 (`net10.0`) |
| SDK used by this checkout | .NET SDK 10.0.402; other current .NET 10 SDK patch releases are suitable |
| Entity Framework Core | 10.0.16, including SQL Server provider and Design package |
| ASP.NET Core Identity | Identity EF Core package 10.0.16 |
| Database | Microsoft SQL Server; Windows LocalDB is the checked-in development example |
| Views and client assets | Razor Views, Bootstrap 5.3.3, jQuery, jQuery Validation, unobtrusive validation, and application JavaScript |
| Test framework | xUnit 2.9.3, Microsoft.NET.Test.Sdk 17.14.1, ASP.NET Core MVC Testing 10.0.16 |
| EF command-line tool | Local `dotnet-ef` tool 10.0.16, pinned in `.config/dotnet-tools.json` |

The project has no direct Fetch API/AJAX workflow; the current `wwwroot/js/site.js` is the MVC template placeholder. Razor forms and controller actions handle the workflows.

## Architecture

The web project follows MVC. Controllers enforce authorization and coordinate request handling; `BorrowingService`, `FineManagementService`, and `FineCalculationService` hold borrowing/fine operations; EF Core contexts access SQL Server; Razor views render pages and submit forms. Services and contexts are registered through ASP.NET Core dependency injection in `Program.cs`.

```text
Library Management System/
├── Controllers/                  MVC endpoints and role-protected workflows
├── Data/IdentityMigrations/      Identity EF Core migration and model snapshot
├── Database/Scripts/             Manually executed library database schema
├── Models/
│   ├── ApplicationIdentityDbContext.cs
│   ├── LibraryDbContext.cs
│   ├── Identity/ApplicationUser.cs
│   └── Library/                  Book, BookCopy, Borrowing, Fine, FineCharge, AuditLog
├── Properties/launchSettings.json
├── Security/                     Role seeding, Admin setup, cookie checks, transactions
├── Services/                     Borrowing, fine, and Pakistan time-zone logic
├── Tests/                        Unit and SQL-backed integration tests
├── ViewModels/{Account,Admin,Librarian,Shared,User}/
├── Views/                        Razor pages and shared layout
├── wwwroot/                      CSS, JavaScript, Bootstrap and jQuery assets
├── .config/dotnet-tools.json     Pinned local EF tool
├── appsettings.json              Safe shared logging/host settings
├── appsettings.Development.json  Local only; ignored by Git
└── Program.cs                    Configuration, DI, middleware, route, role seeding
```

The default MVC route is `{controller=Home}/{action=Index}/{id?}`. In non-Development environments, the app enables the exception handler, HSTS, and HTTPS redirection. Static assets are served through ASP.NET Core's static asset pipeline. The app does not automatically create either database or apply migrations at startup.

## Data model and business rules

### Two contexts, one SQL Server catalog

Both contexts use the same `ConnectionStrings:DefaultConnection` value, and the schema script expects their tables to coexist in the same database.

- **`ApplicationIdentityDbContext`** derives from `IdentityDbContext<ApplicationUser>`. It owns Identity user, role, claim, login, token, and user-role tables (`AspNet*`). Its migration is `Data/IdentityMigrations/20261211064502_InitialIdentity.cs`; Identity schema changes are managed through EF Core migrations.
- **`LibraryDbContext`** is database-first/scaffolded-style data access for the library tables. It does not have EF migrations in this project. `Database/Scripts/001_LibrarySchema.sql` creates these tables and their constraints/indexes; review and execute that script manually after Identity has created `dbo.AspNetUsers`.

The six library tables are:

| Table | Purpose |
|---|---|
| `Book` | Title/catalog metadata, ISBN, current price, active flag; ISBN is unique and price must be positive. |
| `BookCopy` | Individual physical item, accession number, title relationship, status, creation time, and SQL `rowversion`; accession numbers are unique. |
| `Borrowing` | Borrower, copy, issuing/receiving staff, timestamps, status, and immutable price/rate snapshots; references Identity users and a physical copy. |
| `Fine` | Borrower/copy fine account, outstanding amount, status, and timestamps; one account per borrower/copy. |
| `FineCharge` | A charge linked to a fine and borrowing, with price/rate snapshots, completed overdue hours, amount, and calculation time. |
| `AuditLog` | Actor snapshot, action, entity/record identifiers, UTC timestamp, and optional JSON details. Actor reference becomes null if its Identity account is removed. |

The script defines primary/foreign keys, check constraints, unique and filtered indexes, SQL `rowversion` on `BookCopy` and `Borrowing`, decimal precision, and UTC defaults. Its foreign keys to `AspNetUsers` make the initialization order important.

### Enforced rules

The application and schema enforce the 14-day due date, positive price/rate snapshots, valid Active/Returned borrowing state, one active borrowing per physical copy, allowed copy states (`Available`, `Borrowed`), and fine status/balance consistency (`Unpaid` with a positive balance, or `Paid` with zero). There is a maximum of one `FineCharge` for a borrowing. A filtered index prevents concurrent active loans of the same copy. Borrowing eligibility (three-loan limit, overdue check, unpaid-fine check, active account and User role) is enforced in service logic under transaction/locking safeguards.

## Prerequisites

### Windows

- Windows 10/11 or a supported Windows Server version.
- .NET 10 SDK (SDK includes the ASP.NET Core runtime needed for local execution). Visual Studio with the **ASP.NET and web development** workload is optional; VS Code is also suitable.
- SQL Server LocalDB for the checked-in Windows development connection, or another reachable SQL Server instance.
- Git. SQL Server Management Studio (SSMS) or `sqlcmd` is optional for running the SQL script.

Check tools in PowerShell:

```powershell
dotnet --version
dotnet --list-sdks
git --version
```

For LocalDB, also check `sqllocaldb info` in a Developer Command Prompt or a shell where the SQL Server LocalDB tools are installed.

### Linux

- A Linux distribution currently supported by .NET 10; use Microsoft's distribution-specific installation instructions. For Ubuntu 24.04, the current Ubuntu package feed provides the SDK:

  ```bash
  sudo apt-get update
  sudo apt-get install -y dotnet-sdk-10.0 git
  dotnet --version
  dotnet --list-sdks
  git --version
  ```

- A reachable SQL Server instance. LocalDB is Windows-only. Use SQL Server in a supported container/host or a separately administered SQL Server, and allow network access from the application. Configure the connection with encryption and a verifiable server certificate. Do not use `TrustServerCertificate=True` for a network database.
- The SDK includes the ASP.NET Core runtime for local `dotnet run`; a framework-dependent deployment host needs the ASP.NET Core 10 runtime.

The application targets .NET 10 and uses the cross-platform SQL Server EF Core provider, but this repository's SQL integration tests specifically require Windows-authenticated SQL Server LocalDB. Linux execution/build has not been verified by this project workflow; Linux users should run the suite's nine non-SQL tests there and run the SQL integration suite on a suitable Windows LocalDB runner.

For current installation instructions, see [Install .NET on Ubuntu](https://learn.microsoft.com/dotnet/core/install/linux-ubuntu-install) or Microsoft's [Linux installation overview](https://learn.microsoft.com/dotnet/core/install/linux).

## Clone, restore, and build

```bash
git clone https://github.com/Abdul-Muiz-27/Library-Management-System.git
cd Library-Management-System
dotnet restore "Library Management System.slnx"
dotnet tool restore
dotnet build "Library Management System.slnx" --configuration Debug
```

The solution contains the web app and the xUnit test project. Direct app dependencies and versions are declared in `Library Management System.csproj`; test dependencies are in `Tests/Library Management System.Tests.csproj`. The EF CLI tool is restored from the committed tool manifest; no global tool installation is required.

## Configure SQL Server and initialize databases

Use a development database you control. Identity and library data are expected in the **same database**. Do not point these setup instructions at production. The examples below use `LibraryManagementSystem` and are templates; replace server and authentication values for your SQL Server.

### 1. Configure the connection

ASP.NET Core reads `ConnectionStrings:DefaultConnection`. Environment variable form is `ConnectionStrings__DefaultConnection`.

On Windows with LocalDB, copy the ignored local settings example and edit it if needed:

```powershell
Copy-Item appsettings.Development.example.json appsettings.Development.json
$env:ASPNETCORE_ENVIRONMENT = 'Development'
```

The example uses `(localdb)\MSSQLLocalDB`, Windows Integrated Security, and the `LibraryManagementSystem` catalog. `appsettings.Development.json` is intentionally ignored by Git and must not contain credentials for a shared or production server.

For another SQL Server, set the connection for the current PowerShell session instead of writing credentials into a tracked file:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__DefaultConnection = 'Server=tcp:<server>,1433;Initial Catalog=LibraryManagementSystem;User ID=<user>;Password=<password>;Encrypt=True;TrustServerCertificate=False;MultipleActiveResultSets=True'
```

In Bash:

```bash
export ASPNETCORE_ENVIRONMENT=Development
export ConnectionStrings__DefaultConnection='Server=tcp:<server>,1433;Initial Catalog=LibraryManagementSystem;User ID=<user>;Password=<password>;Encrypt=True;TrustServerCertificate=False;MultipleActiveResultSets=True'
```

Use your SQL administrator's secure credential mechanism rather than committing a real password or printing it in shell history. For local development, a protected environment variable or a local secret store can be used. The app also reads `DataProtection:KeysPath`; it is optional in Development, but is mandatory outside Development and must be set to durable, access-controlled storage.

### 2. Create the empty database

Create `LibraryManagementSystem` on the selected SQL Server instance using SSMS, SQL Server tooling, or an administrator-approved process. The app does not create the database. Ensure the identity used for setup can create the Identity and library schema objects. Runtime permissions should be narrower and should not include schema-change rights.

### 3. Apply the Identity migration

From the repository root, with `ConnectionStrings__DefaultConnection` pointing at the intended database:

```powershell
dotnet tool restore
dotnet ef database update --context ApplicationIdentityDbContext
```

Keep `ASPNETCORE_ENVIRONMENT=Development` set in the shell while using EF tooling locally. The startup project requires a persistent `DataProtection:KeysPath` when it runs outside Development. This applies the existing Identity migration, including `dbo.AspNetUsers` and the other `AspNet*` tables. Do not create or add a library EF migration; the library schema is separately managed by the SQL script.

### 4. Execute the library schema script

Run `Database/Scripts/001_LibrarySchema.sql` against that same database, after the Identity migration succeeds. It explicitly requires `dbo.AspNetUsers`, creates the six library tables, and wraps its DDL in a transaction. It has not been run automatically by the application.

For Windows LocalDB with `sqlcmd` installed:

```powershell
sqlcmd -S '(localdb)\MSSQLLocalDB' -d LibraryManagementSystem -E -b -i .\Database\Scripts\001_LibrarySchema.sql
```

Alternatively, connect SSMS to the exact server and catalog, open the script, verify the selected database, and execute it. For a remote/database-container instance, use the SQL client appropriate to that instance and confirm the server/catalog before executing. Do not run the script against an existing data-bearing database without first reviewing the DDL and taking a verified backup.

### 5. Verify schemas, then provision Admin

Confirm the database has the expected `AspNet*` tables and `__EFMigrationsHistory` entry `20261211064502_InitialIdentity`, plus the six library tables (`Book`, `BookCopy`, `Borrowing`, `Fine`, `FineCharge`, `AuditLog`). Then follow [Provision the first Admin](#provision-the-first-admin). The app seeds the three roles during startup, so both schemas and database connectivity must be ready before launching it.

## Provision the first Admin

`InitialAdminProvisioner` creates the first active Admin account, assigns it the `Admin` role, and writes an `InitialAdminProvisioned` audit event. It refuses to create another Admin when one already exists. It prompts for username, optional email, password, and confirmation; password keystrokes are not echoed. The Identity password policy still applies.

Run it from an interactive terminal only, after both schemas are initialized and the configured database is the intended development database:

```powershell
dotnet run --project '.\Library Management System.csproj' -- --provision-initial-admin
```

```bash
dotnet run --project './Library Management System.csproj' -- --provision-initial-admin
```

Keep the terminal private, use a unique strong password, and do not put the password in command arguments, configuration, or source control. After the success message, sign in through the app and verify the Admin dashboard and account role. The command also requires an interactive terminal (redirected input/output is rejected).

## Run and test

Start the app from the repository root:

```powershell
dotnet run --project '.\Library Management System.csproj'
```

```bash
dotnet run --project './Library Management System.csproj'
```

The checked-in launch profile uses `http://localhost:5264`. Open the URL printed by `dotnet run` if the launch profile or port has been changed. Do not expose the Development environment publicly.

Run tests:

```bash
dotnet test 'Tests/Library Management System.Tests.csproj'
```

There are 28 tests: nine unit tests and 19 SQL-backed integration tests. The integration harness requires `LIBRARY_TEST_CONNECTION_STRING` to identify an already initialized, disposable Windows LocalDB database named `LibraryManagementSystem_Test`, using Windows Integrated Security. It verifies the catalog and required schemas and creates/cleans test records; it does not apply migrations or create the database. Never point it at `LibraryManagementSystem` or another data-bearing database. Without the required variable, those 19 tests are reported as skipped.

## Security and operations

- `appsettings.json` contains only shared logging and host settings. The current `appsettings.Development.json` on the development machine is excluded; a generic LocalDB example is committed as `appsettings.Development.example.json`.
- Supply shared/production connection strings using protected environment configuration or a secret store. Use encrypted SQL transport and validate certificates. Do not deploy the LocalDB example or set `TrustServerCertificate=True` for a network database.
- For every non-Development environment, configure `DataProtection:KeysPath` (environment variable `DataProtection__KeysPath`) as a persistent, access-controlled directory. Back up/protect the key ring and share it among app instances; keys are needed to decrypt protected fine confirmations and keep authentication data stable across restarts.
- The authentication cookie is HttpOnly, Secure-only, SameSite=Lax, and has a 30-minute sliding expiration. Non-Development runs use HSTS, HTTPS redirection, and the exception handler. Terminate TLS securely and configure trusted forwarded headers if a reverse proxy is used; the application does not configure custom trusted proxy addresses here.
- MVC state-changing actions use antiforgery validation. Razor output encoding is used. No API endpoints, file uploads, custom Fetch POST workflows, or health-check endpoint are present in the current implementation.
- The app writes normal ASP.NET Core logs to configured providers; no external monitoring sink is configured. Establish log access/retention, database backup/restore, and alerting for an actual deployment. Never commit database backups, Data Protection keys, local database files, passwords, tokens, or private certificates.
- Apply Identity migrations and the library DDL as reviewed deployment steps, not as app-startup behavior. Use a separate schema/deployment identity and a least-privilege runtime identity. Test backups by restoring to an isolated database.

## Troubleshooting

| Symptom | Checks |
|---|---|
| `dotnet` is missing or the wrong version appears | Install a supported .NET 10 SDK, open a new shell, then run `dotnet --list-sdks`. The project targets `net10.0`. |
| EF command `dotnet ef` is unavailable | Run `dotnet tool restore` from the repository root; confirm `.config/dotnet-tools.json` exists. |
| App says `DefaultConnection` is not configured | Set `ConnectionStrings__DefaultConnection`, or create your ignored Development file from the example. Check the current environment and shell session. |
| SQL connection/login failure | Verify server/instance, database name, authentication mode, network/firewall access, SQL permissions, and certificate trust. LocalDB is available only on Windows. |
| `dotnet ef database update` cannot connect | Confirm the configured catalog is the intended SQL Server database and the setup identity can create Identity tables. Do not point at the test or production database by accident. |
| Schema script says `dbo.AspNetUsers` is missing | Apply the Identity migration successfully to the same catalog first, then run the library script there. |
| Tables are missing after setup | Verify the selected database in the SQL client and check the migration history plus six library tables. The app does not run the schema script. |
| Admin command refuses or cannot read input | Use an interactive terminal with stdin/stdout attached, verify both schemas exist, and confirm no Admin already exists. Review Identity password requirements if creation fails. |
| Build fails after clone | Run `dotnet restore 'Library Management System.slnx'`, verify the .NET 10 SDK and network access to NuGet, then rebuild. |
| LocalDB is unavailable | Install the SQL Server Express LocalDB component, start/check the `MSSQLLocalDB` instance with `sqllocaldb`, or configure a reachable SQL Server using an environment variable. |
| Test reports SQL tests skipped | Set `LIBRARY_TEST_CONNECTION_STRING` to the verified Windows-authenticated LocalDB `LibraryManagementSystem_Test` database with both schemas. The test harness will reject another catalog. |
| Browser port is occupied | Stop the process using the port or change the local URL in `Properties/launchSettings.json` (a local developer change). |

## Limitations and contribution notes

- This project manages metadata and physical-copy availability, but does not implement lost/damaged/repair workflows, online payments, email notifications, file uploads, barcode hardware, or external identity providers.
- The repository does not declare an application license. Third-party static assets retain their own license files under `wwwroot/lib`; do not assume that those licenses grant rights to the application source.
- Linux support is a plausible ASP.NET Core/SQL Server configuration, not a verified project build or end-to-end test result. The LocalDB-based integration test harness is Windows-specific.
- Potential future work (not implemented) includes a Linux-capable disposable SQL integration environment, health checks, centralized structured logging/metrics, and additional deployment automation.

Contributions should preserve the separate Identity migration and manually managed library schema workflows. Include tests for changes and never commit local configuration, generated output, database contents, or credentials. No automated CI workflow is currently included.

## Related deployment planning

- [Production deployment runbook](PRODUCTION-DEPLOYMENT.md)
- [Hosting options and deployment plan](HOSTING-OPTIONS-AND-DEPLOYMENT-PLAN.md)
- [Deployment architecture decision record](DEPLOYMENT-ARCHITECTURE-DECISION.md)
