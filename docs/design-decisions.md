# Design decisions

Short records of the main technical decisions: the situation, what we chose, and what follows from it. Entries 1–9 are design choices; section 10 is what we learned getting `deploy/azure.sh` to work on the first real deployment.

## 1. Two containers, and only the API touches the database

**Context.** The project needs an MVC frontend and a Web API. Both could connect to the database directly.

**Decision.** The MVC app (`CTMaster.Web`) has no `DbContext` and no connection string. It calls the API for everything, including login. The API owns the database, including the Identity tables.

**Consequences.**
- Booking rules (conflict detection, 48 h cancellation) exist in one place and can't be bypassed.
- Only one app holds database credentials.
- Each page costs an extra HTTP hop, and the MVC app depends on the API being up: it shows "The API is unavailable" when it isn't.
- The two apps deploy and scale independently as separate containers.

## 2. Secrets never go in the repository

**Context.** The API needs three secrets: the database connection string, the JWT signing key (32+ characters, or the API refuses to start), and the seed password for demo accounts.

**Decision.**

| Where | How secrets are provided |
|---|---|
| Local `dotnet run` | `dotnet user-secrets` (the API project has a `UserSecretsId`) |
| Docker Compose | `.env`, git-ignored, from the `.env.example` template |
| Azure | Key Vault secrets, read through App Service **Key Vault references** with each app's **managed identity** |

On Azure, `deploy/azure.sh` generates the SQL admin password and the JWT key itself (`openssl rand`) and writes them straight into the vault. They're never printed, committed or stored in app settings.

**Consequences.**
- Nothing secret is committed. The app settings in the portal only show references like `@Microsoft.KeyVault(VaultName=ctmaster-kv;SecretName=Jwt--Key)`.
- No registry or vault passwords exist: the apps authenticate as their managed identities.
- Secret names use `--` because Key Vault doesn't allow `:`. The app settings map them to .NET's `__`, for example `Jwt__Key` → `Jwt:Key`.
- Teammates who need the SQL password read it from the vault (see [deployment.md](deployment.md#giving-a-teammate-database-access)).

## 3. Forwarded headers behind App Service

**Context.** App Service handles HTTPS at its front end and forwards plain HTTP to the container on port 8080. Without extra setup, the app thinks every request is HTTP. The login cookie uses `CookieSecurePolicy.SameAsRequest`, so it would never be marked `Secure`, and `UseHttpsRedirection` in the API would misjudge the scheme.

**Decision.** Both apps call `UseForwardedHeaders()` first, trusting `X-Forwarded-Proto` and `X-Forwarded-For`. `KnownIPNetworks` and `KnownProxies` are cleared, so the headers are accepted from any proxy.

**Consequences.**
- On Azure the app sees `https`, and the login cookie is sent with `secure` (verified on the live site).
- Clearing the known proxies is safe here only because the container port isn't reachable from the internet: every request comes through App Service. It would not be safe on a host where clients could reach the app directly.

## 4. Persistent data-protection keys

**Context.** ASP.NET Core encrypts the login cookie and anti-forgery tokens with data-protection keys. By default these are stored inside the container, so every restart or redeploy creates new keys: all users are logged out and open forms fail.

**Decision.** The MVC app stores its keys in the folder named by `DataProtection:KeysPath`, with the application name fixed to `CTMaster.Web`. Without the setting, the default behaviour applies.

| Where | Keys folder |
|---|---|
| Docker Compose | `/home/app/.aspnet/DataProtection-Keys`, on the `web-keys` volume |
| Azure | `/home/DataProtection-Keys`, on App Service's persistent `/home` storage (`WEBSITES_ENABLE_APP_SERVICE_STORAGE=true`) |

**Consequences.**
- Users stay logged in across restarts. This was tested both in Docker and on Azure by restarting the container while logged in.
- The keys are stored unencrypted in storage only this app can reach. Encrypting them with a Key Vault key would be a later improvement.
- With more than one instance, all instances share `/home`, so they share the keys.

## 5. Application Insights through Azure Monitor OpenTelemetry

**Context.** The proposal promised monitoring. App Service doesn't instrument custom containers automatically, so the apps must send telemetry themselves.

**Decision.** Both apps reference `Azure.Monitor.OpenTelemetry.AspNetCore` and call `AddOpenTelemetry().UseAzureMonitor()` **only when** `APPLICATIONINSIGHTS_CONNECTION_STRING` is set. The deploy script sets it from `ctmaster-appi`.

**Consequences.**
- On Azure, requests, dependencies (API calls, SQL), exceptions and logs go to Application Insights.
- Local and Docker runs need no Azure resources and send nothing.
- It uses Microsoft's current OpenTelemetry-based package instead of the older Application Insights SDK.

## 6. Azure SQL free offer with connection retries

**Context.** A Basic database costs about $5/month. Azure SQL's free offer costs nothing within a monthly allowance, but the database pauses after 1 hour idle. While it resumes (usually under a minute), connections fail with error 40613 "database not currently available".

**Decision.** The script creates the database on the free offer (serverless, 1 vCore), set to pause rather than bill if the allowance runs out. The API turns on `EnableRetryOnFailure()`, so EF Core retries transient errors, including 40613, with growing delays.

**Consequences.**
- No database cost for a class project. The free allowance is far more than the app uses.
- The first page after an idle hour takes 30–60 seconds. Log in before a demo to wake it.
- With retries on, EF Core refuses transactions you start yourself unless they run inside its execution strategy. `BookingService.InVenueLockAsync` already wrapped its transaction in `CreateExecutionStrategy().ExecuteAsync(...)`, so no other change was needed. This was checked by making bookings against SQL Server with retries on.
- `SQL_SKU=Basic` gives an always-on paid database instead.

## 7. Region and App Service tier

**Context.** The Azure for Students subscription has a policy, "Allowed resource deployment regions", that only allows **francecentral, denmarkeast, westus2, belgiumcentral and swedencentral**. Canada Central, the first choice, was refused (`RequestDisallowedByAzure`). On top of that, App Service quota is set per region:

| Region | F1 (Free) | B1 (Basic) |
|---|---|---|
| France Central | 0 quota | 0 quota |
| West US 2 | 0 quota | 0 quota |
| Sweden Central | OK | OK |
| Belgium Central | OK | OK |
| Denmark East | OK | OK |

**Decision.** Everything goes in **Sweden Central** on a **B1** Linux plan shared by both apps. We chose B1 over the free F1 tier because F1 has no always-on (apps sleep after about 20 minutes) and a 60-CPU-minute daily limit per app. Both risk a slow or stopped app during the demo.

**Consequences.**
- About $13/month for the plan, and the apps are always running.
- Keeping all resources in one region avoids slower cross-region database calls.
- About 80–100 ms from Montreal, which isn't noticeable for this app.
- The script takes `LOCATION` and `PLAN_SKU` overrides if quotas change.

## 8. A deployment script instead of the portal

**Context.** The deployment is 9 resources plus identities, role assignments, Key Vault references and 13 app settings. Done by hand in the portal, it takes about 2–4 hours for a first-timer, and one typo (`_` for `__`, a missing `WEBSITES_PORT`) gives a container that won't start with an unhelpful error.

**Decision.** `deploy/azure.sh` builds everything with the Azure CLI. Each step first checks whether its resource exists, so the script can be re-run safely. `deploy` rebuilds and rolls out the current commit; `teardown` deletes everything.

**Consequences.**
- Setup takes about 20–30 minutes, and a redeploy is one command.
- The infrastructure is written down in the repository, so it can be reviewed and reproduced.
- Images are tagged with the git commit, so you can tell exactly which version is live.
- We still went through the portal afterwards to understand each resource and take screenshots.

## 9. Images tagged by commit only

**Context.** Tagging every image `:latest` makes it impossible to tell which version runs, and pushing a second tag failed on our registry (see 10.3).

**Decision.** Each image gets one tag, the short git commit (plus `-dirty` for uncommitted changes), and the apps are pointed at that exact tag.

**Consequences.** Rolling back means pointing the app at an older tag. Commit before deploying, or the live tag ends in `-dirty`.

## 10. Lessons from the first Azure deployment

The first real `setup` run took five attempts. Every failure had the same root cause: Azure returned success for a create before the resource or permission was usable everywhere. Azure's control plane, Microsoft Entra ID and the data-plane services each update on their own schedule (eventual consistency).

### 10.1 Resources and permissions not visible right after creation

**What happened.** The vault was created, but the next `az keyvault show` said it didn't exist. A new role assignment for the vault returned success, but reading a secret straight after gave `Forbidden` (`ForbiddenByRbac`). A new app's managed identity wasn't found when assigning it a role.

**Fix.** A `retry` helper (10 attempts, 15 s apart) now wraps:
- lookups right after a create (vault, App Insights, registry, web app, identity)
- role assignment creation
- a wait until the vault's secrets can actually be listed, before any secret is read or written

The retry messages go to **stderr**. Some retried commands are captured into variables, such as `sql_password=$(retry az keyvault secret show ...)`, and a message on stdout would have been saved as part of the password.

**A risk we caught along the way.** The script used to treat any failure of `az keyvault secret show` as "secret missing" and generate a new one. A `Forbidden` during the permission delay looked the same as "missing", so a re-run could have overwritten `sql-admin-password` with a new value that no longer matched the SQL server. Waiting for vault access before touching secrets prevents this.

### 10.2 `az acr login` failing on a new registry

**What happened.** Right after the registry was created, `az acr login` failed with "Unable to authenticate using AAD or admin login credentials". A minute later the same command worked.

**Fix.** The login is retried. It usually succeeds on the second or third attempt.

### 10.3 Pushing a second tag returned 404

**What happened.** `docker buildx build --push` with both `:<commit>` and `:latest` pushed the first tag, then got `404 Not Found` from the registry's blob upload for `:latest`. Each push also included a provenance (build metadata) attestation.

**Fix.** Push one tag only, the commit, with `--provenance=false`. Nothing used `:latest` anyway.

### 10.4 `az webapp create` with a private image

**What happened.** Two problems with one command:
1. Creating the app together with its identity, its `AcrPull` role and managed-identity image pulling failed on a follow-up read inside the CLI ("ResourceNotFound") after the app had been created. The identity was never assigned.
2. When `--container-registry-url` is given, the CLI adds the registry to the image name itself. We had passed the full name, so the image became `ctmasteracr.azurecr.io/ctmasteracr.azurecr.io/ctmaster-api:...`.

**Fix.** The steps are separated so each can be retried and re-run on its own:
1. Create the app from a public placeholder image (`mcr.microsoft.com/dotnet/samples:aspnetapp`), which needs no registry access. If the CLI fails on its follow-up read, wait until the app is visible.
2. `az webapp identity assign`, which is safe to repeat.
3. Grant `AcrPull` on the registry, and `Key Vault Secrets User` on the vault to the API only (least privilege: the MVC app has no secrets).
4. Turn on `acrUseManagedIdentityCreds`.
5. Set the image directly with `--linux-fx-version "DOCKER|ctmasteracr.azurecr.io/<image>:<tag>"`, so there's exactly one place the full name is written.

### Takeaway

On Azure, "created" doesn't mean "ready". Any script that creates a resource and then uses it straight away needs retries, and every step should be safe to run twice. The other Azure surprises (the region policy and the per-region quotas) were not code problems: they only showed up when deploying, which is why the proposal's plan to deploy early was the right call.
