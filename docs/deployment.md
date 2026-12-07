# Deployment

CTMaster ships as two Docker images, `ctmaster-api` and `ctmaster-web`. Locally they run with Docker Compose. On Azure they run on App Service, built and deployed by `deploy/azure.sh`.

## Docker

### Images

Both Dockerfiles are multi-stage: the .NET 10 SDK image restores and publishes, and the smaller `aspnet:10.0` runtime image runs the result. Build them from the repository root:

```bash
docker build -f src/CTMaster.Api/Dockerfile -t ctmaster-api .
docker build -f src/CTMaster.Web/Dockerfile -t ctmaster-web .
```

| | Detail |
|---|---|
| Port | Both listen on **8080** (`ASPNETCORE_HTTP_PORTS=8080`) |
| User | Non-root (`USER $APP_UID`, the image's built-in `app` user) |
| Web keys folder | The web image creates `/home/app/.aspnet/DataProtection-Keys` owned by `app`, so a mounted volume is writable |
| Build context | `.dockerignore` keeps `bin/`, `obj/`, `.git/`, `tests/`, `docs/` and `.env` out of the images |

### Docker Compose

`docker-compose.yml` runs the whole stack locally:

| Service | Image | Host port | Notes |
|---|---|---|---|
| `sqlserver` | `mcr.microsoft.com/mssql/server:2022-latest` | 1433 | Health check runs `SELECT 1` with `sqlcmd`; data in the `sqldata` volume |
| `api` | built from `src/CTMaster.Api/Dockerfile` | 5156 | Starts only when `sqlserver` is healthy; migrates and seeds on start |
| `web` | built from `src/CTMaster.Web/Dockerfile` | 5160 | Calls the API at `http://api:8080/`; cookie keys in the `web-keys` volume |

Secrets come from `.env`, which is git-ignored. Copy `.env.example` and fill it in:

| Variable | Used for |
|---|---|
| `SA_PASSWORD` | SQL Server `sa` password, also used in the API's connection string |
| `JWT_KEY` | `Jwt__Key`, at least 32 characters (`openssl rand -base64 48`) |
| `SEED_DEFAULT_PASSWORD` | `Seed__DefaultPassword` for the 5 seeded accounts |
| `ASPNETCORE_ENVIRONMENT` | `Development` (default) or `Production` |

Both passwords need 8+ characters with an upper-case letter, a lower-case letter, a digit and a symbol.

```bash
docker compose up --build      # start
docker compose down            # stop
docker compose down -v         # stop and delete the database and cookie keys
```

## Azure

### Prerequisites

- Azure CLI, logged in with `az login`, on the subscription to use (`az account show`)
- Docker running (the script builds and pushes the images)
- Run from the repository root. Commit first: images are tagged with the git commit, plus `-dirty` if there are uncommitted changes

### Commands

```bash
SEED_DEFAULT_PASSWORD='<demo password>' ./deploy/azure.sh setup   # create everything, then deploy (~20–30 min)
./deploy/azure.sh deploy      # rebuild, push and roll out the current commit
./deploy/azure.sh teardown    # delete the resource group (type its name to confirm) and purge the vault
```

`setup` is safe to run again: every step checks whether its resource already exists, and secrets are only generated once. If it stops halfway, fix the cause and run it again.

### Overrides

Every name is an environment variable with a default. Azure names for the vault, registry, SQL server and web apps are global, so override any that are taken. Use the same overrides for every later `deploy` and `teardown`.

| Variable | Default | |
|---|---|---|
| `LOCATION` | `swedencentral` | Must be a region your subscription allows |
| `RG` | `ctmaster-rg` | |
| `KV`, `ACR`, `SQL_SERVER`, `SQL_DB`, `SQL_ADMIN` | `ctmaster-kv`, `ctmasteracr`, `ctmaster-sql`, `ctmaster-db`, `ctmasteradmin` | |
| `LOGS`, `APPI`, `PLAN`, `API_APP`, `WEB_APP` | `ctmaster-logs`, `ctmaster-appi`, `ctmaster-plan`, `ctmaster-api`, `ctmaster-mvc` | |
| `SQL_SKU` | `free` | Azure SQL free offer; any other value is used as a service objective, such as `Basic` |
| `PLAN_SKU` | `B1` | `F1` also works (free, no always-on) |

Example: `SEED_DEFAULT_PASSWORD='...' KV=ctmaster-kv2 ./deploy/azure.sh setup`

### Resources

All in resource group `ctmaster-rg`, in Sweden Central.

| Resource | Name | Tier | Purpose |
|---|---|---|---|
| Key Vault | `ctmaster-kv` | Standard, RBAC permissions | Secrets: `ConnectionStrings--DefaultConnection`, `Jwt--Key`, `Seed--DefaultPassword`, `sql-admin-password` |
| Azure SQL | `ctmaster-sql` / `ctmaster-db` | Free offer (serverless, 1 vCore, auto-pause) | Database. Firewall rule `AllowAzureServices` lets App Service connect |
| Log Analytics + Application Insights | `ctmaster-logs`, `ctmaster-appi` | Pay per GB | Logs, requests, errors and traces from both apps |
| Container Registry | `ctmasteracr` | Basic | Stores the two images |
| App Service plan | `ctmaster-plan` | B1 Linux | Runs both apps, always on |
| Web app | `ctmaster-api` | | API container |
| Web app | `ctmaster-mvc` | | MVC container |

### App settings

`@KV(...)` below is a Key Vault reference, `@Microsoft.KeyVault(VaultName=ctmaster-kv;SecretName=...)`. App Service reads the secret with the app's managed identity, so the value never appears in the settings.

| Setting | `ctmaster-api` | `ctmaster-mvc` |
|---|---|---|
| `WEBSITES_PORT` | `8080` | `8080` |
| `WEBSITES_ENABLE_APP_SERVICE_STORAGE` | `false` | `true` (keeps `/home` across restarts) |
| `ASPNETCORE_ENVIRONMENT` | `Production` | `Production` |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | from `ctmaster-appi` | from `ctmaster-appi` |
| `ConnectionStrings__DefaultConnection` | `@KV(ConnectionStrings--DefaultConnection)` | — |
| `Jwt__Key` | `@KV(Jwt--Key)` | — |
| `Seed__DefaultPassword` | `@KV(Seed--DefaultPassword)` | — |
| `Api__BaseUrl` | — | `https://<api host>/` |
| `DataProtection__KeysPath` | — | `/home/DataProtection-Keys` |

Both apps are HTTPS-only, have FTPS disabled and run the image `ctmasteracr.azurecr.io/ctmaster-<api|web>:<commit>`.

### Managed identities

Each web app has a system-assigned managed identity. No registry or vault passwords are stored anywhere.

| Identity | Role | On | Why |
|---|---|---|---|
| `ctmaster-api`, `ctmaster-mvc` | AcrPull | `ctmasteracr` | Pull images (`acrUseManagedIdentityCreds = true`) |
| `ctmaster-api` only | Key Vault Secrets User | `ctmaster-kv` | Resolve Key Vault references (the MVC app has no secrets, so it gets no vault access) |
| You (the person running the script) | Key Vault Secrets Officer | `ctmaster-kv` | Write the secrets during setup |

### Secrets

| Secret | Value |
|---|---|
| `sql-admin-password` | Generated by the script |
| `Jwt--Key` | Generated by the script (`openssl rand -base64 48`) |
| `Seed--DefaultPassword` | The `SEED_DEFAULT_PASSWORD` you pass to `setup` |
| `ConnectionStrings--DefaultConnection` | Built from the SQL server, database, admin user and password |

Secrets are only written if they don't exist yet, so re-running `setup` never changes them.

### Cost

About **$18 USD/month**: B1 plan about $13, Basic registry about $5. The free Azure SQL offer costs nothing within its monthly allowance, and Key Vault, Log Analytics and Application Insights stay near $0 at this traffic. Stopping the apps does not stop the plan's charges; `teardown` does.

## Smoke test after a deploy

The first start takes a few minutes: the image pull, migrations and seeding.

1. `curl -i https://ctmaster-api.azurewebsites.net/api/venues` returns **401** (it's up and requires a token).
2. Open https://ctmaster-mvc.azurewebsites.net and log in as `admin@ctmaster.local`.
3. The venue list shows the seeded venues.
4. As a member, request a future slot; then, as the admin, approve it and check the calendar.
5. Restart `ctmaster-mvc` (`az webapp restart -g ctmaster-rg -n ctmaster-mvc`); you are still logged in.
6. In the portal, **Settings → Environment variables** on `ctmaster-api` shows green ticks next to the Key Vault references.

## Troubleshooting

| Symptom | What to do |
|---|---|
| App won't start | `az webapp log tail -g ctmaster-rg -n ctmaster-api` (or `ctmaster-mvc`), or **Log stream** in the portal |
| Key Vault references show red | The app's vault access is still taking effect. Wait a few minutes, then `az webapp restart -g ctmaster-rg -n ctmaster-api` |
| First load takes 30–60 s | The free database pauses after 1 hour idle and wakes on the first connection. The API retries while it resumes. **Log in once 5 minutes before a demo** |
| A request fails once after a long idle period | The database took longer to resume than the retries allow; refresh |
| Database stays paused all month | The free monthly allowance ran out (the script chose "pause" rather than "bill"). Wait for the next month, or move the database to a paid tier in the portal |
| `setup` fails with a region or quota error | See [design-decisions.md](design-decisions.md#7-region-and-app-service-tier). Retry with another allowed `LOCATION` |
| `teardown` then `setup` says the vault name is taken | The old vault is soft-deleted: `az keyvault purge -n ctmaster-kv -l <old location>` |

## Giving a teammate database access

The SQL firewall only allows Azure services. To connect from a laptop (SSMS, Azure Data Studio, `dotnet ef`):

```bash
az sql server firewall-rule create -g ctmaster-rg -s ctmaster-sql -n <teammate> \
  --start-ip-address <their IP> --end-ip-address <their IP>
az keyvault secret show --vault-name ctmaster-kv -n sql-admin-password --query value -o tsv
```

Server `ctmaster-sql.database.windows.net`, database `ctmaster-db`, user `ctmasteradmin`. Remove the rule afterwards with `az sql server firewall-rule delete`.
