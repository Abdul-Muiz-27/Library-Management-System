# Stage 16 — Final Hosting Architecture Recommendation

**Status:** Proposed for owner review; not selected or deployed.  
**Assessment date:** 2026-12-12

## Decision summary

**Proposed default:** Azure App Service on Windows with the .NET 10 runtime, paired with Azure SQL Database in the same region, using one production database for both existing EF Core contexts and the library tables. This is a recommendation to evaluate and approve, not a provider or subscription selection.

This managed pattern best fits a small-to-medium MVC application when the priority is reducing server and database maintenance. It is technically compatible with the ASP.NET Core and SQL Server provider model, and Microsoft documents App Service deployment for ASP.NET Core, including .NET 10, and SQL Server EF provider support for Azure SQL. Exact region availability, selected plan capabilities, service limits, and prices have not been checked and remain unverified. [App Service .NET 10 deployment](https://learn.microsoft.com/en-us/azure/app-service-web/web-sites-dotnet-get-started), [EF Core SQL Server provider](https://learn.microsoft.com/en-us/ef/core/providers/sql-server/)

Before deployment, validate a few project-specific items: trusted HTTPS forwarding through the selected App Service front end, a durable `DataProtection__KeysPath` and at-rest key protection, SQL authentication and network access, the existing app's lack of an EF retry strategy, and the one-time interactive Admin provisioning route. None were configured or changed in this stage.

## 1. Project hosting requirements and sizing assumptions

### Application and usage

- The project is ASP.NET Core MVC on `net10.0`; its package references are EF Core/Identity 10.0.16. It is framework-dependent by default and has no Runtime Identifier or self-contained publish setting. The host must provide ASP.NET Core/.NET 10, or a future approved deployment build must choose another runtime packaging model. .NET 10 is currently LTS with support through November 14, 2028; monthly servicing updates remain necessary. [Official .NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)
- It has three roles: Admin, Librarian, and User. Admin and Librarian activity is likely to be staff-driven; User traffic is likely to include catalog reads and borrowing/history operations. These are workload assumptions only; the project contains no active-user count, concurrent-user target, traffic metrics, or load-test result.
- For a small initial workload, a single app instance and one SQL database are a reasonable planning baseline, subject to a platform plan that meets the owner's availability requirement. Do not infer a numeric user capacity from the source. Record peak concurrent sessions and request/transaction rates, then test. More users or availability requirements may require additional app instances and/or a larger SQL service. Scale-out needs a shared Data Protection key ring; the database remains the shared system of record.
- MVC request handling is stateless at the application level; no distributed session store or file upload store is configured. Static assets are published with the app and served by `MapStaticAssets`. Persistent app-side storage is required for Data Protection keys.
- The app calls `ApplicationRoleSeeder` before starting the web server, so production SQL connectivity, required Identity schema, and required role-table permissions are startup requirements. App restart/rollout may not become healthy while the database is unavailable.
- The initial Admin command requires an interactive terminal. A managed host without an interactive console needs an approved, secured operator process with database access.

### Database and recovery

- `ApplicationIdentityDbContext` and `LibraryDbContext` connect to the same SQL Server catalog using `ConnectionStrings__DefaultConnection`. This application cannot be split across separate Identity and library databases without an approved code/design change.
- The EF Core SQL Server provider documentation lists Microsoft SQL Server 2019 onwards and Azure SQL Database as supported engines. Choose a currently supported SQL service/version and verify the service's T-SQL, transaction, collation, and compatibility-level behavior against the existing schema and queries. SQL Server 2022 and SQL Server 2025 are examples still within their published support lifecycles as of this assessment. [Provider support](https://learn.microsoft.com/en-us/ef/core/providers/sql-server/), [SQL Server 2022 lifecycle](https://learn.microsoft.com/en-us/lifecycle/products/sql-server-2022), [SQL Server 2025 lifecycle](https://learn.microsoft.com/en-us/lifecycle/products/sql-server-2025)
- The deployment identity applies the existing Identity migration and, separately, `Database/Scripts/001_LibrarySchema.sql`; application startup does not migrate the database. The runtime identity needs scoped application reads/writes and role seeding, not DDL. The exact permissions must be validated in staging.
- Require encrypted SQL transport and certificate validation. Keep the connection value in protected platform configuration/secret storage. Network rules must permit only the app and authorized deployment/operations paths to reach the database.
- Set backup and retention from approved Recovery Point Objective (RPO) and Recovery Time Objective (RTO), then prove restore on an isolated target. Preserve Identity, all library records, audit history, and matching Data Protection keys. Restore testing is required; a configured backup alone is not evidence of recoverability. [SQL Server backup strategy guidance](https://learn.microsoft.com/en-us/sql/relational-databases/backup-restore/back-up-and-restore-of-sql-server-databases/)

### Security, operations, and cost

- HTTPS, a domain or approved internal hostname, and certificate renewal must be supplied by the hosting environment. `Program.cs` enables HSTS and HTTPS redirection outside Development. If a proxy terminates TLS, its forwarded headers must be trusted and processed before HSTS/HTTPS redirection. [ASP.NET Core proxy guidance](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer)
- Configure `DataProtection__KeysPath` to persistent storage. The app explicitly persists keys to a filesystem path; explicit persistence does not automatically encrypt the key ring at rest. Choose access controls, at-rest encryption, backup and a key-sharing model for instances, slots, and rollback. [Data Protection storage guidance](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/default-settings)
- Configure a durable log destination, retention, access controls, monitoring and alert ownership. No dedicated health endpoint or platform log/monitoring sink is configured in the project. Confirm whether an existing public route suffices for basic liveness, or whether a health endpoint and database readiness check must be added in a later approved change.
- App Service on Windows uses IIS. Microsoft documents framework-dependent ASP.NET Core hosting and platform app settings; however, the selected region, plan, quotas, maintenance behavior and pricing must be verified before purchase. [App Service hosting and configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/azure-apps/?view=aspnetcore-10.0), [App Service app configuration](https://learn.microsoft.com/en-us/azure/app-service/configure-common)
- **No price or budget is estimated.** The managed proposal has recurring app compute and SQL compute/storage charges, plus any networking, logs, key storage, domain and extended backup retention. A self-managed VM shifts more work to OS/SQL licensing or edition choices, patching, monitoring, backup storage and staff time. Relative cost depends on region, uptime, capacity, retention, licenses and existing subscriptions; no budget or usage data was supplied.

## 2. Shortlisted architectures

### A. Proposed: managed Windows application hosting and managed SQL

| Component | Proposed design |
|---|---|
| Application service / OS | Azure App Service, Windows; ASP.NET Core hosted through IIS integration. Use framework-dependent Release publish with the .NET 10 runtime. Microsoft documentation describes .NET 10 App Service deployment; availability in the chosen region/plan must still be confirmed. |
| Database | Azure SQL Database, one database for both existing contexts and the library schema, in the same selected region as the app. This is supported by the EF SQL Server provider; test the existing script, raw SQL, row locking/transactions, and permissions in a disposable staging DB first. |
| Database connectivity | Encrypted connection using a secret-managed setting. Prefer private network access where the selected plan and network design support it. The repository does not configure a managed-identity token flow; do not assume one is ready. Validate the chosen SQL credential/identity and firewall path. |
| Data Protection | Set `DataProtection__KeysPath` to the selected plan's persistent, app-accessible shared home/storage path. Confirm the exact Windows path and lifetime behavior for the plan. Protect the XML key ring at rest and account for slot isolation; App Service documentation says the default key folder is shared across instances in a slot but keys are not protected at rest and slots have separate rings. |
| HTTPS/domain | Bind the approved custom domain and certificate at App Service or an approved edge proxy. Verify `UseHttpsRedirection` and HSTS against the real forwarded scheme; confirm App Service/IIS integration behavior and any additional proxy configuration. |
| Secrets | Store the SQL connection setting in platform-protected configuration or a secret store. Restrict who can read/manage app settings; inject `ASPNETCORE_ENVIRONMENT=Production` and the key path without placing secrets in the publish artifact. |
| Backup/monitoring | Configure SQL service backup retention and geo/recovery options to approved RPO/RTO; run restore drills. Select app logs, metrics, alerts, retention and access policy. Microsoft describes automated point-in-time backups for Azure SQL Database, but exact retention/recovery capabilities depend on configuration and the selected service/tier. [Azure SQL backup overview](https://learn.microsoft.com/en-us/azure/azure-sql/database/automated-backups-overview?view=azuresql) |
| Deployment/rollback | Build Release in a controlled pipeline, publish artifact, then separately run the existing Identity migration and approved library SQL script with deployment credentials. Validate schema before app traffic; deploy the app after. Preserve the prior app artifact. Database rollback is not automatic; restore/corrective migrations require a separately approved recovery plan. Avoid slot swaps until key-ring sharing and rollback behavior are validated. |

**Advantages:** least server and database maintenance of the two options; supported app/database families; platform can provide process hosting, runtime options, app configuration, and managed database operations. The app can start at one instance and scale after real usage measurements.

**Disadvantages/limitations:** service-specific networking, key path, key encryption, TLS forwarding, deployment, restore and monitoring behavior must be confirmed. SQL transient-failure retry behavior is not configured: the project calls `UseSqlServer` without `EnableRetryOnFailure`. EF guidance says retries are automatic for `UseAzureSql`, but this project does not use that extension; applying retries to the current code requires review because it uses explicit database transactions. Validate failure behavior in staging and approve any code change separately. [EF SQL provider resiliency guidance](https://learn.microsoft.com/en-us/ef/core/providers/sql-server/#connection-resiliency)

**Complexity:** low-to-medium platform operations, medium deployment preparation because the current proxy, Data Protection, health monitoring, SQL retry, and Admin workflow assumptions need validation. **Cost:** unknown; managed services create recurring service charges, with tier and region not selected.

### B. Alternative: Windows Server application host with IIS and separate SQL Server

| Component | Alternative design |
|---|---|
| Application service / OS | Windows Server VM with IIS and the matching .NET 10 ASP.NET Core Hosting Bundle; dedicated app-pool identity. Framework-dependent Release publish. |
| Database | Separate Windows-hosted SQL Server 2022/2025 instance or an internally managed SQL Server service; one catalog for both contexts. Keep app and DB on separate hosts/networks where the security and operational team can support it. |
| Database connectivity | Private server-to-server route, encrypted SQL connection with certificate validation, SQL/runtime identity separated from the migration identity. Validate firewall, authentication, pooling and scoped grants. |
| Data Protection | Persistent restricted directory on durable storage, with a deliberate at-rest encryption method and backup. A single app instance avoids cross-instance key distribution; any second app server must share the ring. |
| HTTPS/domain | IIS TLS binding for approved public/internal hostname, certificate issuance/renewal, firewall and optional external proxy. Configure and verify forwarded scheme if another proxy terminates TLS ahead of IIS. |
| Secrets | Protected IIS/server configuration or enterprise secret store; no secrets in source or publish files. Define credential rotation and admin access. |
| Backup/monitoring | DBA-managed full/differential/log plan as determined by recovery objectives, encrypted isolated backup storage, restore drills and application/key-ring recovery test. Centralize Windows, IIS, app and SQL logs and alerts. |
| Deployment/rollback | Controlled Release publish and separate migration/script execution, with a retained application artifact. Back up and test DB before schema changes; roll back app files only when schema compatibility is confirmed. OS, IIS, SQL and .NET patch schedules are owner-managed. |

**Advantages:** Windows/IIS and LocalDB are familiar to the current development/test setup; ASP.NET Core works natively with IIS; SQL Server is directly aligned to the existing provider and approved SQL script. Hosting can remain inside an institution-managed network.

**Disadvantages/limitations:** LocalDB test compatibility does not establish production sizing or security. The owner/operators must patch and secure Windows/IIS/SQL, maintain certificates, manage network segmentation, monitor capacity, and own backup/restore reliability. Separate hosts add network and operational work; co-hosting app and DB would reduce isolation and expand failure impact.

**Complexity:** medium-to-high, mostly operational. **Cost:** unknown; VM compute, Windows/SQL licensing or edition, storage, backup, and administrator time all depend on existing entitlements and the required availability level.

## 3. Architecture comparison and recommendation

| Criterion | A. Managed App Service + Azure SQL | B. Windows IIS + separate SQL Server |
|---|---|---|
| Existing-project compatibility | Strong provider/runtime fit. Requires validation for App Service key path, proxy/TLS, SQL transient failures, and SQL script behavior. | Strong direct Windows/SQL fit; still requires production network, key protection and service configuration. |
| Security | Managed perimeter/runtime features can reduce host maintenance; access, identity, private network and key protection still require configuration. | Fine-grained control, but security depends on operator patching and hardening two services/hosts. |
| Deployment simplicity | Preferred: fewer host services to maintain. Schema steps and initial Admin workflow remain manual. | More operator-controlled steps, IIS and SQL administration. |
| Database reliability | Managed SQL service may offer managed backups/recovery features; selected tier, region, RPO/RTO and restore procedure are unverified. | Depends on chosen SQL edition, redundancy, backup implementation, monitoring and DBA operations. |
| Maintenance | Lower host/engine maintenance burden; validate platform runtime update and service windows. | Higher: Windows, IIS, .NET, SQL, endpoint security, storage and backup maintenance. |
| Scalability | App/database capacity options depend on the selected plans. Scale only after measuring; shared key ring needed for multiple instances. | Requires VM resizing or adding app/database capacity and configuring sharing, load balancing and failover. |
| Cost | Ongoing managed-service charges; actual plan/region and retained backup/log costs unknown. | VM, Windows/SQL entitlements, storage, backup and operations labor; may reuse existing infrastructure, which is unknown. |

### Recommendation

Use **Architecture A as the default to price and validate**, conditional on confirming a suitable Azure subscription/region/plan and meeting the prerequisites below. For a small-to-medium library system with no dedicated operations team identified, a managed app service and managed SQL service reduce day-to-day OS and database administration. The project already uses ASP.NET Core and EF Core SQL Server; the SQL Server provider explicitly supports Azure SQL, and App Service documentation covers ASP.NET Core/.NET 10 hosting. This recommendation does not claim the service is cheaper or more reliable at a particular tier.

Start with one app instance and one SQL database only if the approved availability target allows it. Measure usage before scaling. If the service requires higher availability or throughput, revise the plan for app instance count, SQL capacity/redundancy, shared keys, network controls and cost.

Architecture B is the alternative if the institution already operates Windows Server and SQL Server, requires an internal network, or prefers to retain operational control. It is not preferred by default because the organization would own more patching, monitoring, database availability and restore work.

No vendor account, plan, database, secret, domain or infrastructure was created. Provider/region/plan capability and price are not yet confirmed; the recommendation is contingent on owner approval and provider-specific verification.

## 4. Proposed request and data flow

```mermaid
flowchart LR
    U[Browser: Admin, Librarian, User] -->|HTTPS, approved domain| D[DNS and TLS endpoint]
    D -->|Forwarded HTTPS request| P[Azure App Service front end / IIS]
    P --> A[ASP.NET Core MVC on .NET 10<br/>Production configuration]
    S[Protected app settings / secret store] -.->|Connection string, environment, key path| A
    A <-->|Encrypted SQL connection<br/>same database for both DbContexts| DB[(Azure SQL Database<br/>Identity + Library schema)]
    A <-->|Persisted key ring<br/>durable shared path| K[(Data Protection key storage)]
    DB -->|Managed backup service, configured retention| B[(Protected backup / restore points)]
    A -->|Application and platform diagnostics| L[Central logs, metrics, alerts]
    DB -->|Database health and backup alerts| L
    O[Authorized deployment operator] -->|Identity migration and approved SQL script<br/>separate deployment identity| DB
    O -->|Interactive one-time Admin provisioning<br/>after both schemas exist| A
```

This diagram is a proposal, not an existing deployment. Exact private network links, key store, backup target, probe URL, and log/alert products depend on approved service and plan choices.

## 5. Decisions requiring owner approval

“Recommended default” is a planning position only; mandatory decisions must be confirmed before configuration or purchase.

| Decision | Technical status | Options and recommended default |
|---|---|---|
| Hosting provider/account | Mandatory before provisioning | Azure is the recommended option to evaluate for managed App Service + Azure SQL; Windows/IIS + SQL Server is the alternative. Confirm existing account, region, support ownership and compliance. |
| Application hosting plan | Mandatory before sizing/purchase | Choose Windows App Service plan or Windows Server VM/IIS. Default: managed Windows App Service, framework-dependent .NET 10, one instance initially if the availability requirement permits. Exact runtime/region/plan capability is unverified until selected. |
| Windows or Linux | Mandatory for app plan | Recommended: Windows for the proposed App Service/IIS path and simplest fit with the current LocalDB-based test runner. Linux is technically feasible but still requires SQL integration tests to run on a Windows LocalDB runner unless the test setup is changed later. |
| Database provider/service/version | Mandatory | Recommended to evaluate Azure SQL Database; alternative is institution-operated SQL Server 2022/2025. Confirm same-catalog support, service/region availability, SQL feature compatibility, authentication, private connectivity, capacity, maintenance and lifecycle. |
| Domain and HTTPS | Mandatory before public access; internal hostname still needed for restricted access | Supply public domain or approved internal DNS name, TLS owner, certificate renewal and termination point. Do not publish over plain HTTP. |
| Budget | Mandatory before purchase; amount not supplied | Obtain regional estimates for app, SQL capacity, storage, backup retention, logs, network and support. No price is estimated here. |
| Public internet or restricted access | Mandatory security decision | Choose public login with protective controls, or restrict by VPN/IP/network/identity access if the library's user access model allows it. Default cannot be inferred from the role design. |
| Backup retention and recovery targets | Mandatory before DB setup | Define RPO, RTO, retention, off-site/geo requirements, restore-test owner and audit-history obligations. Select recovery settings only after these values are approved. |
| Data Protection storage and encryption | Mandatory before production startup | Provide durable shared path/key store, ACLs, at-rest protection, backups and slot/rollback sharing plan. Current code fails production startup if `DataProtection__KeysPath` is absent. |
| Logging/monitoring | Basic diagnostics mandatory; exact preferences may be decided during plan selection | Choose sink, retention/access, alerts, incident contact, and probe approach. Add dedicated health endpoint or security-event logging only through a later approved code change. |
| SQL authentication and secret handling | Mandatory | Choose SQL credential vs supported workload identity, secret store, rotation, network path and role grants. Managed identity is not wired explicitly in this source; verify connection-provider support and configuration before choosing it. |
| Initial Admin operator | Mandatory before first usable deployment | Name an authorized operator and secured interactive environment with production DB access; perform only after both schemas exist; verify login and audit record. |
| Deployment/rollback owner | Mandatory before release | Choose pipeline/approvals, artifact retention, schema-change owner, rollback triggers, and restore/escalation authority. Preserve a known-good app artifact and treat database restore/migration rollback separately. |

## 6. Outstanding technical risks and prerequisites

1. **SQL retry behavior:** `Program.cs` calls `UseSqlServer` without `EnableRetryOnFailure`. EF Core guidance calls out retry configuration for `UseSqlServer`; managed SQL transient failures could surface as failed requests. Existing services use explicit transactions, so any retry strategy must be validated with those transactions in staging. Resolve or accept this risk before production service selection. [Provider resiliency guidance](https://learn.microsoft.com/en-us/ef/core/providers/sql-server/#connection-resiliency)
2. **Proxy scheme handling:** Verify the selected Windows App Service/IIS integration and any additional front end preserve the original HTTPS scheme before HSTS and redirection. If not, a later approved code/configuration change is required; no proxy configuration was made.
3. **Data Protection key protection:** Set a durable path and choose explicit at-rest protection. Key persistence alone does not encrypt the key ring. Confirm sharing across instances and any deployment slots.
4. **Health/readiness:** There is no dedicated health-check endpoint. Decide whether a public static liveness route is enough or a later approved endpoint should check database readiness.
5. **Initial Admin command:** Verify an interactive and secured execution path; managed app consoles may not provide the terminal semantics the provisioner requires.
6. **Database availability at startup:** Role seeding connects before request serving. The app host must have SQL available during restarts and deployment, and runtime permissions must permit the role existence checks/seeding behavior.
7. **Scale and cost are unmeasured:** No concurrent-user estimate, load test, region, availability target, subscription, or budget was supplied. Obtain workload measurements and written provider estimates before choosing capacity.
8. **Test environment compatibility:** The 19 integration tests require Windows LocalDB catalog `LibraryManagementSystem_Test`; preserve and run them on a suitable Windows test runner. The 9 remaining tests are unit/timezone tests. The Stage 13 baseline is 28 passing tests; none were run for this planning stage.

## 7. Deployment prerequisites before any implementation

- Owner approves a provider, region, plan, network exposure and budget.
- Provider confirms .NET 10 runtime availability, service lifecycle, network/security/backup features and selected region capacity.
- A separate staging environment validates existing Identity migration, library script, SQL permissions, transaction behavior and a production-like release artifact.
- Forwarded HTTPS scheme behavior, SQL resiliency, health/probe design, Data Protection path/key protection, and rollback/key-ring sharing are resolved.
- RPO/RTO, backup retention, isolated restore drills and audit/data retention are approved.
- Secret handling, database identity, TLS certificate/domain and operational contacts are defined.
- A secure interactive initial Admin provisioning workflow and deployment/rollback owner are documented.

## References

- [.NET 10 support lifecycle](https://dotnet.microsoft.com/en-us/platform/support/policy)
- [Deploy ASP.NET Core to Azure App Service](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/azure-apps/?view=aspnetcore-10.0)
- [Azure App Service .NET 10 example](https://learn.microsoft.com/en-us/azure/app-service-web/web-sites-dotnet-get-started)
- [EF Core SQL Server provider, supported databases and resiliency](https://learn.microsoft.com/en-us/ef/core/providers/sql-server/)
- [ASP.NET Core Data Protection key persistence](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/default-settings)
- [ASP.NET Core forwarded headers](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer)
- [Azure SQL Database automated backups](https://learn.microsoft.com/en-us/azure/azure-sql/database/automated-backups-overview?view=azuresql)
- [SQL Server backup and restore planning](https://learn.microsoft.com/en-us/sql/relational-databases/backup-restore/back-up-and-restore-of-sql-server-databases/)
