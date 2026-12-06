# Deliverable 1: Project Proposal & Plan

**Course:** 420-U54-LA · **Due:** Tuesday, November 17, 2026 (end of class) · **Weight:** 5 pts (of 100 → 16% project)
**Project:** CTMaster, campus event space ticketing

---

## 1. Team

| Name | Student # | Role (Frontend / Backend / DevOps & Docs) |
|------|-----------|------------------------------------------|
| Alexandra Wintle | 1731754 | Frontend: MVC views, forms, calendar |
| Maxime Bergeron | 2433090 | Backend: API controllers, JWT |
| Andre Lamontagne | 2431521 | Backend: EF Core, seeding, booking rules |
| Nathan Bessette | 2430884 | DevOps & Docs: Docker, Azure, report |

*Why this role split?* This split is based on our different interests and preferences. The back end gets two people because it holds the rules we are tested on. Every pull request needs a review from someone in another role, so we all know the whole system for the defense.

## 2. Domain & scope

**Chosen Domain (one):** ☐ Classroom & equipment · ☐ Health/clinic appointments · ☒ Event ticketing

**System description:** CTMaster lets student clubs and staff reserve campus venues for events, like the Main Auditorium or Gymnasium B. Members search venues by name, category or free date, request a time slot, and follow it in My Reservations. They can cancel up to 48 hours before the event, since staff plan setup after that. Admins from Student Life manage venues, approve or reject requests, and see a month calendar. A request that overlaps an approved reservation for the same venue is refused. Seed data: 22 venues in six categories (Auditoriums, Gyms, Conference Halls, Studios, Outdoor Spaces, Lounges), one admin, four members and about 30 reservations.

## 3. Architecture sketch

```mermaid
flowchart LR
  U([Browser]) -- cookie --> MVC
  subgraph MVC["CTMaster.Web (MVC, Docker)"]
    CK[Login cookie]
    AC[API client + Bearer handler]
  end
  subgraph API["CTMaster.Api (WebAPI, Docker)"]
    AUTH[POST /api/auth/token<br/>ASP.NET Identity]
    RC[Controllers, JWT + roles]
    BS[BookingService<br/>CONFLICT DETECTION]
  end
  DB[(SQL Server → Azure SQL)]
  AC -- "① credentials" --> AUTH
  AUTH -- "② JWT" --> AC
  AC -- "③ REST + Bearer JWT" --> RC
  RC --> BS --> DB
```

The MVC app and the API run in separate containers, so only the API touches the database (TR-2), including the ASP.NET Identity tables for users and roles. The MVC project has no DbContext. At login, MVC sends the user's credentials to `/api/auth/token` and gets back a 60-minute JWT with the user's role. It stores the token in the encrypted login cookie, and a `DelegatingHandler` adds it as a Bearer header to every API call. The API returns 401 or 403 for bad tokens, and MVC sends the user back to login on a 401. The conflict check lives in the API's `BookingService` and runs both when a reservation is created and when it is approved.

## 4. Four-week plan

| Week | Dates | Milestone | Who leads |
|------|-------|-----------|-----------|
| 12 | Nov 17–21 | Scaffold, models, migrations, seeding, Identity + JWT, 2 API endpoints | Andre, Maxime |
| 13 | Nov 23–25 | Member flow including **conflict prevention** and 48 h cancellation | Alexandra, Maxime |
| 14 | Nov 28–Dec 2 | Admin flow, 15+ xUnit tests, Docker, Azure live | Nathan, everyone on tests |
| 15 | Dec 5–9 | Freeze, report, demo, presentation | Nathan, everyone presents |

We are keeping the official dates.

## 5. Azure deployment plan

### Part A: Azure resources

| What do you need? | Azure service | Planned Azure resource name |
|---|---|---|
| **1. Host for the MVC application** | App Service (Web App) | `ctmaster-mvc` |
| **2. Host for the WebAPI** | App Service (Web App) | `ctmaster-api` |
| **3. Cloud database** | Azure SQL Database | `ctmaster-sql` / `ctmaster-db` |
| **4. Application monitoring** | Application Insights | `ctmaster-appi` |
| **5. Secure storage for secrets** | Key Vault | `ctmaster-kv` |
| **6. Docker image storage** | Container Registry | `ctmasteracr` (no hyphens allowed) |

### Part B: Deployment plan

Both apps will run as containers on Azure App Service, pulled from `ctmasteracr`. Only the API reads and writes booking data in Azure SQL; MVC connects only for Identity, and the SQL firewall allows just Azure services and our IPs. Connection strings and the JWT key go in `ctmaster-kv`, and we use `dotnet user-secrets` locally, so nothing secret is committed. Nathan owns the deployment, with Andre running the migrations. Our target is a test deploy on November 28 and the full system live by December 2.

## 6. Risks

| Risk | Likelihood | Mitigation |
|------|-----------|------------|
| The JWT login between MVC and the API takes longer than expected and blocks everything else. | Medium | Build it first: log in, get a token, call one protected endpoint. |
| Something breaks only on Azure, like a container that won't start. | High | Do a test deploy early, well before the freeze, and check App Insights logs first. |
| Four people editing the same migrations causes conflicts. | Medium | Only Andre creates migrations, and branches stay small. |

## 7. AI disclosure (required)

We plan to use Claude Code and ChatGPT during the project.

---

## Instructor checklist (fill after submission)

| Team | Skin | Roles OK | Sketch OK | Plan OK | Risks OK | AI disc. | Score /5 |
| ---- | ---- | -------- | --------- | -------- | -------- | -------- | -------- |
|      |      | ☐        | ☐         | ☐       | ☐        | ☐        |          |
