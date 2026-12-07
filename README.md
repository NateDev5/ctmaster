# CTMaster (Champlain Ticket Master)

CTMaster lets student clubs and staff reserve campus venues for events, such as the Main Auditorium or Gymnasium A. Members search venues, request a time slot and follow it in My Reservations. Admins from Student Life manage venues, approve or reject requests and see a month calendar. A request that overlaps an approved reservation for the same venue is refused.

**Live:** MVC site https://ctmaster-mvc.azurewebsites.net · API https://ctmaster-api.azurewebsites.net

## Features

| Who | What they can do |
|---|---|
| Member | Search venues by name, category or a free date; see a venue's busy slots for the next 30 days; request a slot; view and cancel their reservations (up to 48 h before the start) |
| Admin | Create, edit and deactivate venues; approve or reject pending requests; month calendar of pending and approved reservations |
| System | Refuses overlapping bookings, even when two requests arrive at the same moment; all times are UTC |

There is no sign-up page: accounts are created by the seeder (see [Seeded accounts](#seeded-accounts)).

## Tech stack

.NET 10 · ASP.NET Core MVC (frontend) and Web API (backend) · EF Core with SQL Server · ASP.NET Core Identity + JWT bearer tokens · xUnit · Docker · Azure (App Service, Azure SQL, Key Vault, Container Registry, Application Insights)

## Repository layout

| Path | Contents |
|---|---|
| `src/CTMaster.Api` | Web API: controllers, `BookingService` (booking rules), EF Core `ApplicationDbContext`, migrations, seeder, JWT auth |
| `src/CTMaster.Web` | MVC frontend: controllers, Razor views, `ApiClient` + `BearerHandler`. No database access |
| `tests/CTMaster.Tests` | xUnit tests for tokens, login, reservations and booking rules |
| `tests/e2e` | Playwright browser tests of the whole app (MVC + API + database) |
| `deploy/azure.sh` | Creates and updates the whole Azure deployment |
| `docker-compose.yml`, `src/*/Dockerfile` | Local full stack in containers |
| `docs/` | Proposal, architecture, deployment and design decisions |

## Quick start

### Option A: dotnet on your machine

The API applies migrations and seeds the database on every start. It refuses to start without a JWT key and a seed password, so set both once with user secrets:

```bash
dotnet user-secrets set "Jwt:Key" "$(openssl rand -base64 48)" --project src/CTMaster.Api
dotnet user-secrets set "Seed:DefaultPassword" "ChangeMe_Demo123!" --project src/CTMaster.Api
```

The seed password needs 8+ characters with an upper-case letter, a lower-case letter, a digit and a symbol.

```bash
dotnet run --project src/CTMaster.Api    # http://localhost:5156
dotnet run --project src/CTMaster.Web    # http://localhost:5160
```

The default connection string points at SQL Server LocalDB, which is Windows-only. On Linux or macOS, use Option B, or override `ConnectionStrings:DefaultConnection` with your own SQL Server.

### Option B: Docker Compose

```bash
cp .env.example .env     # then replace every value
docker compose up --build
```

MVC: http://localhost:5160 · API: http://localhost:5156. This starts SQL Server 2022, the API and the MVC app. `docker compose down -v` also deletes the database.

### Option C: tests

```bash
dotnet test
```

The suite has 31 tests: 29 run anywhere using SQLite. The 2 tests in `BookingConcurrencyTests` need a real SQL Server, because they test row locking under simultaneous approvals. They are skipped (not failed) unless one is available: LocalDB on Windows, or a server set in `CTMASTER_TEST_SQLSERVER`, for example the Compose container:

```bash
CTMASTER_TEST_SQLSERVER="Server=localhost,1433;User Id=sa;Password=<SA_PASSWORD>;TrustServerCertificate=True" dotnet test
```

### Option D: end-to-end browser tests

62 Playwright tests drive a real browser through the app: login and access control, venue search and filters, booking rules (overlaps, 48-hour cancellation, validation), admin venue management, approvals, the calendar, and security checks (anti-forgery, tokens, cookie flags, HTML escaping). Each test creates its own venue, so the suite can be run again and again. Needs Node.js and the Compose stack running (Option B):

```bash
cd tests/e2e
npm install
npx playwright install chromium
npx playwright test            # all 62 tests against http://localhost:5160
npx playwright show-report     # HTML report, with traces for any failure
```

The password comes from `SEED_DEFAULT_PASSWORD` in `.env`. The tests tagged `@readonly` (30 of them) create no data, so they are safe to run against the live site:

```bash
SEED_DEFAULT_PASSWORD='<demo password>' npm run test:live
```

Don't run the full suite against Azure: it adds test venues and reservations to the demo database.

## Seeded accounts

| Email | Name | Roles |
|---|---|---|
| admin@ctmaster.local | Student Life Admin | Admin, Member |
| maya.chen@ctmaster.local | Maya Chen | Member |
| liam.tremblay@ctmaster.local | Liam Tremblay | Member |
| sofia.rossi@ctmaster.local | Sofia Rossi | Member |
| noah.gagnon@ctmaster.local | Noah Gagnon | Member |

All five share one password: `Seed:DefaultPassword` locally, `SEED_DEFAULT_PASSWORD` in `.env` for Docker, and the Key Vault secret `Seed--DefaultPassword` on Azure. The seeder also creates 6 categories, 22 venues and 32 reservations dated relative to the day it runs.

## Documentation

- [Architecture](docs/architecture.md): components, request flow, auth, API, booking rules, data model
- [Deployment](docs/deployment.md): Docker and Azure (`deploy/azure.sh`), settings, costs, troubleshooting
- [Design decisions](docs/design-decisions.md): why things are built the way they are, and lessons from the first Azure deployment
- [Project proposal](docs/proposal.md)
