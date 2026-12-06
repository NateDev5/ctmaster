# CTMaster MVC frontend

.NET 10. Run `dotnet build CTMaster.sln` from repository root, then `dotnet run --project src/CTMaster.Web` and open http://localhost:5160. Start the API separately on port 5156 (SQL Server configuration and migrations are owned by backend). Override `Api__BaseUrl` for Docker/Azure. No secrets are stored here.

## Integration contract
Aligned with the API controllers in the December 6 repository snapshot. Login uses the API token response roles and expiration. Venue management uses api/venues (includeInactive=true for admins); availability search uses freeFrom/freeTo; the date filter searches a full UTC day. Calendar uses api/admin/reservations/calendar. Cancellation uses the API CanCancel flag. All times are UTC. Production requires HTTPS and persistent data protection keys.

## Local verification checklist
Build solution; sign in as seeded member and admin; check invalid login; search by name/category/date; request future slot; verify overlap rejection; verify cancellation before/inside 48h; verify member cannot access admin pages; create/edit/deactivate venue; approve/reject request; navigate calendar months; verify expired token redirects to login; verify API errors and anti-forgery protection. Dates are displayed and entered in UTC to match the backend. No compilation or live API tests were possible in generation environment (no .NET SDK).
