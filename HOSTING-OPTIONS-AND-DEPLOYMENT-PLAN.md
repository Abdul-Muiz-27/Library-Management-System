# Stage 15 — Hosting Options and Deployment Plan

**Assessment date:** 2026-12-12  
**Status:** Planning only. No provider or environment selected. No deployment or infrastructure work performed.

## 1. Project facts that affect hosting

- The web project targets `net10.0`, uses the ASP.NET Core Web SDK and EF Core SQL Server provider 10.0.16, and has no runtime identifier or self-contained publish setting. Plan for an ASP.NET Core/.NET 10 runtime on the host, or separately decide on a self-contained deployment model. .NET 10 is currently LTS and supported through November 14, 2028; production hosts still need monthly servicing updates. [Official .NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)
- Both `ApplicationIdentityDbContext` and `LibraryDbContext` use the same configured SQL Server connection string. The project does not select a production authentication mode or SQL Server endpoint. The EF Core SQL Server provider supports SQL Server 2012 onwards and Azure SQL, but that is a provider compatibility floor, not a recommendation to deploy an out-of-support server. Select a SQL Server version/service still within its vendor support lifecycle. [EF Core provider compatibility](https://learn.microsoft.com/en-us/ef/core/providers), [SQL Server lifecycle](https://learn.microsoft.com/en-us/sql/sql-server/end-of-support/sql-server-end-of-support-overview)
- Startup requires both `ConnectionStrings__DefaultConnection` and, outside Development, `DataProtection__KeysPath`. Startup then connects to SQL Server and runs `ApplicationRoleSeeder`; the app therefore needs database connectivity and the required Identity schema before it can serve requests.
- Identity tables are deployed by the existing EF migration. The six library tables are deployed separately by `Database/Scripts/001_LibrarySchema.sql`. The app does not call `Migrate` or `EnsureCreated` on startup. The repository pins `dotnet-ef` 10.0.16 in `.config/dotnet-tools.json` and references the EF design package.
- The runtime database identity must support normal Identity and library-table reads/writes, including the role seeder's existence check and insertion if a required role is absent. Keep DDL/migration rights with the separate deployment identity. Confirm least-privilege grants in staging.
- The SQL connection must reach the selected database from the application network. Use encrypted transport, validate the server certificate, and supply the connection through protected runtime configuration. Do not copy the Development LocalDB configuration into Production.
- The auth cookies and fine confirmation tokens use ASP.NET Core Data Protection. The application persists keys to the configured filesystem path; this path must survive restarts and be shared by instances that need to decrypt each other's cookies and tokens. Explicit filesystem persistence does not itself encrypt keys at rest, so protect the directory and backups and decide on an at-rest encryption mechanism. [Data Protection key storage guidance](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/default-settings)
- Static web assets are served by the app through `MapStaticAssets`; the project has no upload feature or app-managed document storage requirement. No CDN or separate static hosting is configured.
- Default ASP.NET Core logging is configured by log levels, but no durable log/monitoring provider or dedicated failed-login/authorization event logging is selected. Choose a host log sink, retention, access controls, alerting, and incident owner.
- `UseHsts` and `UseHttpsRedirection` run outside Development. TLS may terminate in the app server or at a proxy. A proxy deployment must ensure the original HTTPS scheme is forwarded and trusted before HTTPS redirection/HSTS; the current `Program.cs` does not explicitly configure `UseForwardedHeaders`.
- The app has no `AddHealthChecks`/`MapHealthChecks` endpoint. A host that requires a dedicated liveness/readiness probe needs an agreed probe design before launch; no endpoint is assumed here.
- Pakistan timezone resolution tries the Windows ID `Pakistan Standard Time` and falls back to the IANA ID `Asia/Karachi`, so the source accounts for Windows/Linux timezone naming.
- Initial Admin provisioning is an explicit one-off command that reads the password using an interactive terminal. The production schemas must exist first because it writes an audit row. A container or managed host without an interactive console requires a secured operator workflow to run that command from a trusted environment with database access.
- There are 28 existing tests: 9 service/timezone unit tests and 19 SQL-backed integration tests. `SqlServerTestScope` requires Windows-authenticated LocalDB with catalog exactly `LibraryManagementSystem_Test`; those integration tests cannot run unchanged against a normal Linux SQL Server service or a managed SQL endpoint. Plan a Windows LocalDB test runner for the current suite, or treat Linux production compatibility as separate from current integration-test runner compatibility. The Stage 13 record reports 28 passed; Stage 15 did not run tests.

## 2. Technically suitable hosting approaches

These are deployment patterns, not provider recommendations or selections.

| Approach | Compatibility and required pieces | Advantages | Tradeoffs and operational complexity |
|---|---|---|---|
| Windows server with IIS and SQL Server | Install the .NET 10 ASP.NET Core Hosting Bundle; configure an IIS site/app pool and service identity; provide SQL Server connectivity, certificate/HTTPS binding, protected configuration, and a durable Data Protection key directory. SQL Server may be on the same secured host or separate. | Native Windows administration and IIS integration; current LocalDB-based integration suite can run on a separate Windows test runner. IIS can manage the app process. | Operator owns Windows/IIS and SQL patching, firewalling, certificates, monitoring, backups and restore tests. Co-hosting app and database increases the impact of a host failure and requires careful resource isolation. LocalDB remains development/test-only. |
| Linux VM with ASP.NET Core behind Nginx (or another reverse proxy) and a separate SQL Server | Install the .NET 10 ASP.NET Core runtime; supervise the app with systemd or a container runtime; configure proxy TLS, trusted forwarded headers, firewall/network routes to SQL Server, and durable shared key storage. SQL Server can be a separately managed Windows/Linux service or managed SQL service. | Cross-platform ASP.NET Core support; app and database can be isolated; OS/process and network choices are flexible. | More Linux service, patching, proxy, TLS, log rotation and storage operations. The current app has no explicit forwarded-header configuration, so proxy/TLS behavior must be addressed and verified before launch. The current SQL integration suite remains Windows LocalDB-specific. |
| Managed application platform plus managed SQL Server-compatible database | Select an app service/container platform that supports .NET 10 (or a supported custom container), outbound/private network access to the SQL endpoint, secret injection, HTTPS/domain binding, durable Data Protection storage, log collection, and a SQL service compatible with this provider and the approved schema. | Platform may manage process restarts, TLS, platform patching, scaling and database backups; less host OS administration. | Platform-specific networking, deployment slots, identity and key-store behavior must be validated. Managed database features/restrictions and backup retention/restore options vary. Slot/instance key-ring sharing and at-rest key protection must be designed. No specific platform is selected. |
| VPS for app with separately hosted database service | Provision and harden a VM for the .NET 10 app, process manager/reverse proxy and HTTPS; secure private network access to a separate SQL Server service; configure external secrets, logs, backups and shared key storage. | Control over the app host with isolation from database operations; can use Windows or Linux app hosting depending on operations preference. | Highest operator responsibility for OS and app runtime patching, proxy/certificates, firewall, monitoring, key persistence and recovery. Requires a tested network and incident/restore procedure across two systems. |

ASP.NET Core supports IIS/Windows Service hosting on Windows and Kestrel with a process manager/reverse proxy on Linux; behind a proxy, forwarded scheme configuration is significant for redirects and security behavior. [Microsoft hosting guidance](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/), [proxy and load-balancer guidance](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer), [HTTPS guidance](https://learn.microsoft.com/en-us/aspnet/core/security/enforcing-ssl)

## 3. Deployment requirements checklist

Every item below needs an owner and a concrete decision before deployment.

### 1. Hosting provider and hosting plan

- [ ] Choose self-managed Windows, self-managed Linux, managed app platform, or another supported pattern.
- [ ] Record availability target, expected concurrent use, support ownership, maintenance windows, and operational contact.
- [ ] Confirm the plan supports .NET 10 or an approved self-contained/container deployment, process restart, outbound SQL connectivity, TLS, persistent key storage, and required logging.
- **Why / information needed:** These determine runtime availability, operational responsibility, and whether the platform satisfies app requirements.

### 2. Application hosting environment

- [ ] Choose OS, .NET runtime/deployment model, CPU/memory sizing, app process supervisor, and deployment directory/container image.
- [ ] Decide single instance or multiple instances. If multiple, provide a shared Data Protection key ring and verify rolling restart behavior.
- [ ] Confirm static assets from the published application are served and that writable persistent storage is provided only where needed (Data Protection keys).
- [ ] Decide whether the platform requires liveness/readiness probes; the app currently has no dedicated health endpoint.
- [ ] Identify patching cadence, restart policy, log destination, alert routing, and access policy.
- **Why / information needed:** The project has no production host, container, process manager, health check, or persistent volume definition.

### 3. Production SQL Server and database

- [ ] Choose a supported SQL Server/SQL-compatible managed database edition and version; verify provider compatibility, SQL features, service limits, and vendor support lifecycle.
- [ ] Create the production catalog through the approved DBA process. Confirm server name, catalog, collation, recovery model, region/location, and data residency requirements.
- [ ] Define separate deployment and runtime identities. Deployment identity applies the existing Identity migration and approved library schema script. Runtime identity has only required application DML and role-seeding permissions, with no DDL.
- [ ] Confirm network route, firewall allow-list/private endpoint, DNS, port, TLS certificate validation, and connection-pool limits between app and database.
- [ ] Plan a disposable staging database to validate migrations, the SQL script, permissions, transactions, backup/restore, and application behavior before production.
- **Why / information needed:** Both contexts share this database; the app must connect at startup and during all requests. The two schema mechanisms must be run once in order against the verified production catalog.

### 4. Domain and HTTPS

- [ ] Choose public host name(s), DNS owner, certificate owner/renewal method, TLS termination location, and minimum TLS policy.
- [ ] If a reverse proxy/load balancer terminates TLS, configure trusted proxy addresses and forwarded headers before HSTS/HTTPS redirection; confirm no redirect loop.
- [ ] Decide HSTS duration and whether subdomains are in scope only after all covered endpoints are HTTPS-capable.
- **Why / information needed:** The app enforces HTTPS redirection outside Development, but DNS, certificate and proxy topology are not present in the project.

### 5. Connection strings and secrets

- [ ] Supply `ConnectionStrings__DefaultConnection` using a secret manager or protected host configuration. Do not use the LocalDB value or commit production values.
- [ ] Select the database authentication mechanism supported by the environment and deployed SQL client; confirm how credentials/identity are rotated.
- [ ] Set `ASPNETCORE_ENVIRONMENT=Production` and `DataProtection__KeysPath` for the production process.
- [ ] Require encrypted SQL transport with certificate validation; verify the effective connection properties without exposing the secret in logs.
- **Why / information needed:** Missing connection and key-path settings fail startup. No production values or identity method are encoded in the repo.

### 6. Data Protection key storage

- [ ] Choose durable filesystem/volume or an approved external key store and the sharing model for instances, slots, and rollback versions.
- [ ] Restrict read/write/create access to the app identity; decide key-at-rest encryption because explicit filesystem persistence disables the framework's automatic at-rest protection.
- [ ] Include protected keys in the recovery plan; test that a restored app can unprotect cookies/tokens created before restore.
- **Why / information needed:** Losing or splitting key rings invalidates cookies and protected fine confirmations. Microsoft's guidance warns that an explicit filesystem repository needs appropriate permissions and separate at-rest protection decisions. [Key storage documentation](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview)

### 7. Logging and monitoring

- [ ] Select centralized log sink, retention period, access policy, time zone, alert thresholds, and incident owner.
- [ ] Decide how to monitor startup failures, database connectivity, application exceptions, authentication/authorization events, resource saturation, and backup failures.
- [ ] Ensure logs exclude passwords, cookie/token content, connection strings, and unnecessary personal data.
- [ ] Decide whether a host-level probe is sufficient or whether a dedicated health endpoint is required before selecting the platform.
- **Why / information needed:** The project sets log levels but does not configure a durable provider, monitoring, alerts, or health endpoints.

### 8. Backup and recovery

- [ ] Define acceptable recovery point objective (RPO) and recovery time objective (RTO), retention, off-site/isolated backup location, encryption, and backup owner.
- [ ] Select database recovery model and matching full/differential/log backup plan based on those objectives and the chosen SQL service.
- [ ] Include the entire shared database (Identity, library and audit records) and the matching Data Protection key ring in recovery planning.
- [ ] Schedule isolated restoration drills; record measured restore time and post-restore app verification steps.
- **Why / information needed:** Backup cadence cannot be selected without data-loss tolerance, service recovery targets, database size, and the chosen SQL service. A backup strategy is incomplete until restores have been tested. [SQL Server backup and recovery guidance](https://learn.microsoft.com/en-us/sql/relational-databases/backup-restore/back-up-and-restore-of-sql-server-databases/)

### 9. Initial Admin provisioning

- [ ] Identify an authorized operator and secure interactive terminal with network access to the production database.
- [ ] Apply the Identity migration and library schema script first, then run `dotnet run --no-build -- --provision-initial-admin` using the secured production configuration.
- [ ] Ensure the entered password meets current policy; confirm it is not echoed, logged, stored in shell history, or shared. Record the operator and verify Admin login and audit entry.
- [ ] Retain the separate runtime/deployment identities and do not repeat provisioning after an Admin exists.
- **Why / information needed:** The provisioner requires an interactive terminal and writes an audit row. Some managed platforms do not provide an interactive console, so the one-off operator path must be decided in advance.

### 10. Deployment and rollback procedure

- [ ] Select CI/build owner, source revision approval, artifact storage, signing/scanning requirements, deployment window, staged rollout method, and production smoke checks.
- [ ] Build/publish Release with a supported .NET 10 deployment model; verify no Development settings, secrets, or test artifacts are present.
- [ ] Run Identity migrations and the approved library SQL script as separate controlled database steps, not ordinary app startup. Verify schema before the app receives traffic.
- [ ] Define rollback trigger, who can initiate it, previous application artifact retention, and compatibility plan for database changes. Do not assume that rolling back an app binary reverses the Identity migration or library script.
- [ ] Verify login, role-denial behavior, static assets, database-backed workflows, HTTPS redirect, logs, backups and recovery contact in a staging environment before production.
- **Why / information needed:** The repo contains no deployment pipeline or hosting configuration. Identity migrations and library SQL are distinct and do not have a unified automatic rollback procedure.

## 4. Compatibility concerns and findings

### Hosting compatibility concerns

1. **Reverse proxy/TLS termination:** `Program.cs` does not explicitly call `UseForwardedHeaders`. If a proxy forwards HTTPS as HTTP to Kestrel, HTTPS redirection may loop and the app may not recognize the original scheme. This must be verified or configured for the selected proxy before launch. Microsoft documents that forwarded-header middleware should run before HTTPS redirection and HSTS. This is a deployment compatibility issue; no code was changed in Stage 15.
2. **Health probes:** There is no dedicated health-check endpoint. A hosting plan that requires an application probe must decide how to provide it before deployment.
3. **Linux test runner:** Production application code appears cross-platform and contains both Windows and IANA timezone IDs. The current SQL integration test harness, however, explicitly requires Windows-authenticated LocalDB, making those 19 integration tests Windows-runner-specific without a future approved test setup change.
4. **Initial Admin workflow:** The initial Admin command requires interactive `Console.ReadKey`. Decide how an operator will run it securely if the selected host/container has no interactive console.
5. **Data Protection at-rest protection:** The app requires a configured persistent filesystem path in non-Development, but that explicit repository does not automatically protect keys at rest. Storage encryption and access controls remain deployment requirements.
6. **Database-gated startup:** Role seeding runs before the server starts listening. Database outage, unavailable Identity schema, or insufficient role-table permissions can prevent an application restart or rollout from becoming healthy.

### Actual project defects identified

- **No dedicated health endpoint** may prevent integration with platforms that require a health-check URL. This is not a blocker for every host; decide probe strategy before selecting a plan.
- **No explicit forwarded-header middleware** is configured for a generic reverse proxy. This is a defect for a TLS-terminating proxy topology unless the hosting integration provides and correctly enables it. The app should not be deployed behind a proxy until this is resolved and verified. It is intentionally not fixed in this assessment.

## 5. Decisions requiring the owner's input

1. Preferred operating model: managed platform or self-managed host; if self-managed, Windows or Linux?
2. Availability, expected usage/concurrency, maintenance window, and who will operate the system?
3. SQL Server service/version/region, authentication method, network boundary, data-residency requirements, and who administers it?
4. Domain and TLS termination location; will there be a reverse proxy, load balancer, or multiple app instances?
5. Required RPO, RTO, backup retention, and restore-drill owner?
6. What host logging/monitoring and alert destination should be used, and is a health endpoint required?
7. Who will perform one-time Admin provisioning, and from which secured interactive environment?
8. What deployment approval, rollback owner, and maintenance process should govern releases?

No provider, plan, price, credentials, domain, connection string, or secret has been chosen or generated in this assessment.

## References

- [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)
- [ASP.NET Core hosting and deployment](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/)
- [ASP.NET Core proxy and load-balancer configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer)
- [Enforce HTTPS in ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/enforcing-ssl)
- [Data Protection key management and default storage](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/default-settings)
- [EF Core database provider compatibility](https://learn.microsoft.com/en-us/ef/core/providers)
- [SQL Server lifecycle](https://learn.microsoft.com/en-us/sql/sql-server/end-of-support/sql-server-end-of-support-overview)
- [SQL Server backup and restore strategy](https://learn.microsoft.com/en-us/sql/relational-databases/backup-restore/back-up-and-restore-of-sql-server-databases/)
