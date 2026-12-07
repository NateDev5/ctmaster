# Architecture

CTMaster is two ASP.NET Core apps that run as separate containers: an MVC frontend (`CTMaster.Web`) and a Web API (`CTMaster.Api`). Only the API talks to the database.

## Runtime view

```mermaid
flowchart LR
  B([Browser]) -- "HTTPS + login cookie" --> MVC
  subgraph MVC["CTMaster.Web (MVC)"]
    C[Cookie auth<br/>stores the JWT]
    H[ApiClient + BearerHandler]
  end
  subgraph API["CTMaster.Api (Web API)"]
    A["POST /api/auth/token<br/>Identity"]
    R[Controllers<br/>JWT + roles]
    S[BookingService<br/>booking rules + venue lock]
  end
  DB[(SQL Server / Azure SQL<br/>app tables + Identity tables)]
  H -- "1. email + password" --> A
  A -- "2. JWT (60 min)" --> H
  H -- "3. REST + Bearer JWT" --> R
  R --> S --> DB
  A --> DB
```

### Request flow

1. The browser sends the MVC app's login cookie with each request.
2. The MVC controller calls the API through `ApiClient`. `BearerHandler` (a `DelegatingHandler`) reads the JWT stored in the cookie and adds `Authorization: Bearer <token>`.
3. The API validates the token (issuer, audience, signature, lifetime) and the role, then the controller calls `BookingService` or `VenueService`.
4. The services use EF Core to read and write SQL Server.

### Why only the API touches the database

The MVC project has no `DbContext` and no connection string. All business rules, including conflict detection, live in one place (the API), so they cannot be bypassed by a second code path. The database, including the ASP.NET Core Identity tables for users and roles, is owned by the API.

## Authentication

| Step | What happens | Where |
|---|---|---|
| Login | MVC posts email + password to `POST /api/auth/token` | `AccountController.Login` (Web), `AuthController.Token` (API) |
| Check | API checks the password with Identity. Wrong email or password give the same 401 message; failed attempts count towards Identity's lockout | `AuthController` |
| Token | API returns a JWT signed with HMAC-SHA256, valid for `Jwt:ExpiresMinutes` (60), plus the user's id, name, email, roles and expiry | `TokenService` |
| Claims | Short JWT names: `sub` (user id), `name`, `email`, `role`, plus `jti`. Claim mapping is turned off so the names are the same everywhere | `AppClaimTypes`, `Program.cs` (`MapInboundClaims = false`) |
| Session | MVC signs the user in with an encrypted cookie that stores the token, and the cookie expires with the token | `AccountController.Login` |
| Each call | `BearerHandler` attaches the token | `ApiClient.cs` |
| Expiry | API returns 401 → MVC signs the user out and redirects to the login page. 403 → "Access denied" page | `BaseController.Failure` |

Every API endpoint needs a valid token unless marked `[AllowAnonymous]` (only the login endpoint, and in Development the OpenAPI document at `/openapi/v1.json` and Swagger UI at `/swagger`). This is set with a fallback authorization policy in `Program.cs`.

## API endpoints

| Method and path | Role | Purpose |
|---|---|---|
| `POST /api/auth/token` | anonymous | Log in, get a JWT |
| `GET /api/auth/me` | any signed-in user | The caller's profile |
| `GET /api/categories` | any signed-in user | Venue categories |
| `GET /api/venues` | any signed-in user | Search: `search`, `categoryId`, `freeFrom`/`freeTo` (no approved booking in that range), `includeInactive` (admins only) |
| `GET /api/venues/{id}` | any signed-in user | One venue (admins also see inactive ones) |
| `GET /api/venues/{id}/availability?from&to` | any signed-in user | Pending and approved slots in a range |
| `POST /api/venues`, `PUT /api/venues/{id}` | Admin | Create or update a venue |
| `DELETE /api/venues/{id}` | Admin | Deactivate a venue (kept for history) |
| `GET /api/reservations/mine` | Member | The caller's reservations |
| `GET /api/reservations/{id}` | Member | One reservation |
| `POST /api/reservations` | Member | Request a slot (created as Pending) |
| `POST /api/reservations/{id}/cancel` | Member | Cancel your own reservation |
| `GET /api/admin/reservations` | Admin | List, filtered by `from`, `to`, `venueId`, `status` |
| `GET /api/admin/reservations/calendar?year&month` | Admin | Pending and approved reservations of one month |
| `POST /api/admin/reservations/{id}/approve` · `/reject` | Admin | Decide a pending request |

Booking errors map to HTTP codes in `BookingResultExtensions`: validation → 400, too late to cancel → 400, not your reservation → 403, not found → 404, overlap or wrong status → 409. Errors are returned as `ProblemDetails`, and the MVC app shows their message.

## Booking rules

The rules live in `BookingRules` and `BookingService`.

| Rule | Detail |
|---|---|
| No overlap | Two slots overlap when each starts before the other ends. Back-to-back slots (10:00 end, 10:00 start) are fine. Only **approved** reservations block a slot |
| Checked twice | When a request is created, and again when an admin approves it, since another overlapping request may have been approved in between |
| Future only | A request must start in the future; a request that has already started can no longer be approved |
| Inactive venues | Refuse new requests |
| Status changes | Only Pending can be approved or rejected; only Pending or Approved can be cancelled, and only by their owner |
| 48 h cancellation | Members can cancel until 48 hours before the start (exactly 48 h is still allowed). After that Student Life is planning the setup |
| UTC | The API stores and compares UTC. A time without a time zone is taken as UTC, and the MVC app enters and shows times in UTC |
| Database check | A check constraint (`CK_Reservations_EndAfterStart`) refuses an end time that is not after the start |

### Preventing double booking under concurrency

"Check, then insert" is not enough on its own: two simultaneous requests could both see the slot as free. Every write that can change a venue's schedule (create, approve, reject, cancel) runs in `InVenueLockAsync` / `InReservationLockAsync`:

1. Begin a transaction.
2. `UPDATE Venues SET BookingVersion = BookingVersion + 1 WHERE Id = @venue`. The row lock this takes is held until the transaction ends, so a second request for the **same** venue waits here. Requests for different venues don't wait for each other.
3. Run the overlap check and the change.
4. Commit if it succeeded, otherwise roll back.

The transaction runs inside EF Core's execution strategy, so it also works with connection retries turned on (`EnableRetryOnFailure`, used on Azure SQL). `BookingConcurrencyTests` checks this against real SQL Server: 8 simultaneous approvals of overlapping requests let exactly one through.

## Data model

```mermaid
erDiagram
  Category ||--o{ Venue : groups
  Venue ||--o{ Reservation : has
  ApplicationUser ||--o{ Reservation : makes
  Category {
    int Id
    string Name "unique"
    string Description
  }
  Venue {
    int Id
    string Name "unique"
    string Location
    int Capacity
    bool IsActive
    int BookingVersion
  }
  Reservation {
    int Id
    string Title
    string Notes
    datetime StartTime
    datetime EndTime
    string Status
    datetime CreatedAt
    datetime StatusChangedAt
  }
  ApplicationUser {
    string Id
    string Email
    string FullName
  }
```

- `ApplicationUser` extends Identity's `IdentityUser`. Roles are `Member` and `Admin`, and the admin has both.
- `Status` is stored as text: `Pending`, `Approved`, `Rejected` or `Cancelled`.
- Deletes are restricted: venues are deactivated, not deleted, so reservation history stays intact.
- An index on `(VenueId, Status, StartTime, EndTime)` supports the overlap check.

## Start-up and seeding

On every start the API applies pending EF Core migrations, then runs `DbSeeder` (`DatabaseInitializer.InitializeDatabaseAsync`). The seeder checks what already exists, so it never creates duplicates. A fresh database gets:

- the `Member` and `Admin` roles
- 6 categories with 22 venues
- 1 admin and 4 members, all with the password from `Seed:DefaultPassword`
- 32 reservations dated relative to the seeding day: past history, events inside the 48 h window, and future pending requests

## Azure deployment view

```mermaid
flowchart LR
  U([Browser]) -- HTTPS --> MVC
  subgraph RG["ctmaster-rg (Sweden Central)"]
    subgraph PLAN["ctmaster-plan (App Service B1, Linux)"]
      MVC[ctmaster-mvc]
      API[ctmaster-api]
    end
    ACR[(ctmasteracr<br/>Container Registry)]
    KV[(ctmaster-kv<br/>Key Vault)]
    SQL[(ctmaster-sql / ctmaster-db<br/>Azure SQL, free offer)]
    APPI[ctmaster-appi + ctmaster-logs<br/>Application Insights]
  end
  MVC -- "HTTPS + Bearer JWT" --> API
  API --> SQL
  MVC -. "pull image (managed identity)" .-> ACR
  API -. "pull image (managed identity)" .-> ACR
  API -. "Key Vault references" .-> KV
  MVC -. telemetry .-> APPI
  API -. telemetry .-> APPI
```

See [deployment.md](deployment.md) for how this is built and [design-decisions.md](design-decisions.md) for why.
