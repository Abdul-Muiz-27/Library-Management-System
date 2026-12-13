# Production deployment preparation

This document describes the existing two-context SQL Server setup. It is a manual runbook, not an automated deployment. No production database or hosting target is configured in this repository.

## Configuration and secrets

- Set `ASPNETCORE_ENVIRONMENT=Production` in the hosting environment. `Properties/launchSettings.json` is for local development and is not the production configuration source.
- Supply `ConnectionStrings__DefaultConnection` through the host's secret store or protected environment configuration. Use a production SQL Server endpoint and database. Do not copy the LocalDB value from `appsettings.Development.json`.
- Use encrypted SQL connections (`Encrypt=True`) and validate the SQL Server certificate. Never use `TrustServerCertificate=True` in production.
- Set `DataProtection__KeysPath` to a durable, access-controlled directory or mounted volume. All instances serving this application must share that key ring. Restrict access to the application identity and protect the storage volume/backups. Do not commit keys to source control.
- Configure the HTTPS endpoint and certificate at the host or trusted reverse proxy. If TLS terminates at a proxy, configure ASP.NET Core Forwarded Headers with explicit trusted proxy/network addresses before enabling redirect logic; do not trust arbitrary forwarded headers.
- Keep credentials and key material out of logs and deployment artifacts. `appsettings.Production.json` is optional; secrets should not be placed there unless the deployment system protects it.

The application reads normal ASP.NET Core configuration providers, so environment variables map with `__` (for example, `ConnectionStrings__DefaultConnection`). Startup fails with a clear error when the required connection string is absent. No production credentials are supplied here.

## One-time database initialization

Use a new, positively identified production database and a separate deployment identity. Do not point these steps at `LibraryManagementSystem` or `LibraryManagementSystem_Test`. The library schema script itself has a transaction and checks for `dbo.AspNetUsers`, but operators must still verify the target catalog before execution.

1. Create an empty production SQL Server database with the approved collation, encryption, storage, and recovery model selected by the database operator.
2. Provide the production connection string securely to the command environment (for EF tooling, use `ConnectionStrings__DefaultConnection`). Confirm the server and catalog using the SQL client before running any DDL.
3. Apply only the existing Identity migrations using the deployment identity:

   ```powershell
   dotnet ef database update --context ApplicationIdentityDbContext
   ```

   The application's runtime identity should not have permission to alter schemas or apply migrations.
4. Execute the approved `Database/Scripts/001_LibrarySchema.sql` once against that same verified catalog. Do not edit the script as part of deployment. It creates `Book`, `BookCopy`, `Borrowing`, `Fine`, `FineCharge`, and `AuditLog`, along with their constraints and indexes.
5. Verify in the production catalog that the six library tables, expected `AspNet*` Identity tables, the `__EFMigrationsHistory` entry for `InitialIdentity`, all named constraints/indexes in the script, and their foreign-key relationships exist and are enabled. Confirm the library schema's foreign keys to `AspNetUsers` resolve. Resolve any discrepancy before starting the site.
6. Run initial Admin provisioning from an interactive, secured administrative terminal with the same production connection setting:

   ```powershell
   dotnet run --no-build -- --provision-initial-admin
   ```

   The password is read without echo and must be entered twice. The provisioner refuses to create another Admin if one already exists. Run this only after both schemas exist; it writes the initial provisioning audit row.
7. Start the application with the production environment and settings. Verify a successful health check or login page, then verify that an authorized operator can sign in and that an unauthorized role receives access denied. Do not use an ordinary application startup as a schema migration mechanism.
8. After setup, use a least-privilege runtime SQL identity: grant only the table-level read/write operations the application needs, with narrowly scoped role-table access for role checks/seeding. Keep DDL and migration rights with the deployment identity. Validate the precise grants in a staging environment before production; the current app seeds the three required roles at startup.

## Authentication and request protections

- ASP.NET Core Identity enforces its configured password policy and lockout behavior; review and raise the default minimum length before launch. Do not disable lockout or expose different login messages for unknown, inactive, and incorrect-password accounts.
- The auth cookie is named, HttpOnly, Secure-only, SameSite=Lax, and expires after 30 minutes of inactivity with sliding renewal. Identity security-stamp validation remains enabled. Logout is an antiforgery-protected POST. Account deactivation rejects the next validated cookie and signs it out; security-stamp validation also invalidates stale credentials.
- New passwords require at least 12 characters plus uppercase, lowercase, numeric, and non-alphanumeric characters. Five failed attempts trigger a 15-minute lockout. The account creation view validates the minimum length before submission.
- Role policies remain separate for Admin, Librarian, and User. Admin account creation permits only Librarian or User; initial Admin creation is an explicit interactive provisioning command.
- Every MVC state-changing POST currently has antiforgery validation. There are no file upload endpoints or custom Fetch POST endpoints in the application. MVC model binding and Razor's normal output encoding are used; avoid `Html.Raw` for user-controlled text.
- Fine confirmation data is protected by ASP.NET Core Data Protection and checked against current fine state before marking an account Paid. Stable, shared, durable Data Protection keys are required across restarts and instances.

## Errors, logs, and operations

Production uses the exception handler and does not enable the developer exception page. The error view shows a request ID, not exception details. ASP.NET Core's standard logging providers write framework/application diagnostics to the configured host provider; configure retention and access at the host. Authentication failures are returned generically, but the app does not currently emit dedicated security-event logs for failed logins or authorization denials. Add monitoring/alerting at the hosting layer and evaluate structured security-event logging without recording passwords, tokens, full connection strings, or unnecessary personal data.

Before launch, exercise SQL outages and transaction rollback in a disposable staging environment. The borrowing, fine, and account services use database transactions for multi-table changes; monitor database exceptions and failed requests. Do not expose exception messages to clients.

## Backups and recovery

- Protect SQL backups and Data Protection key-ring backups with encryption and access controls equivalent to the live data.
- Choose backup frequency and retention from the library's acceptable recovery point and recovery time, database size, SQL Server edition, and operational staffing. No schedule is prescribed here because these assumptions are not known.
- Include Identity, library, and audit data in consistent database backups. Preserve borrowing history and audit records according to the institution's retention obligations.
- Test restores to an isolated server regularly, verify application connectivity against the restored copy, and retain a tested procedure for restoring the matching Data Protection key ring. A database restore without the key ring may invalidate active cookies and protected confirmation tokens.
- Do not store actual backups in the source repository.

## HTTPS and publishing

Non-development environments enable HSTS and HTTPS redirection. Confirm the public HTTPS endpoint works before launch. HSTS should be enabled only when HTTPS is consistently available; subdomain preload behavior is intentionally not assumed. Configure trusted forwarded headers ahead of HTTPS redirection when TLS terminates at a proxy.

Build and publish from the solution in Release mode. Supply all connection, key storage, HTTPS/proxy, and logging configuration externally at runtime. Inspect the publish directory before release; do not copy `appsettings.Development.json`, local data, or development credentials into a deployment package. Static assets are served from the application's configured static asset pipeline; verify the deployed package at the selected hosting platform.

## Remaining deployment dependencies

Production SQL Server/database, database and deployment identities, secret store, durable shared key storage, HTTPS certificate/termination, trusted proxy addresses (if any), logging/monitoring provider, backup/restore operations, and hosting/runtime target must be selected and verified by the deployment operator. This preparation does not deploy the application.
