# ServiceDesk by AddSolTech

Lightweight IT Service Management platform (support portal + client portal) built from the
ServiceDesk chat export. **ASP.NET Core .NET 10 · Blazor Web App (Interactive Server) ·
Microsoft Fluent UI Blazor · EF Core · ASP.NET Core Identity.**

## Run

Requires the .NET 10 SDK.

```powershell
cd "E:\Oman -SilverTech\ITSM Project\ServiceDesk.Web"
dotnet run
```

Open http://localhost:5080. The SQLite database (`servicedesk.db`) is created and seeded on first run.
Delete the file to reset the demo data.

## Demo accounts (password `Pass@123`)

| Email | Role |
|---|---|
| admin@addsoltech.com | Super Administrator |
| manager@addsoltech.com | Support Manager |
| engineer1@addsoltech.com | Support Engineer |
| management@addsoltech.com | Management (read-only) |
| admin@bankmuscat.example | Client Administrator (sees all Bank Muscat tickets) |
| user@bankmuscat.example | Client User (sees own tickets only) |

## Screens (matching the 11 mockups)

Login · Support Dashboard · Ticket List · Ticket Detail · Create Ticket · Clients · Client Profile ·
SLA Policies · Reports & Analytics · Knowledge Base · Client Portal Dashboard.

## What is implemented

- Roles: Super Admin, Support Manager, Support Engineer, Client Admin, Client User, Management (read-only).
- Ticket lifecycle: Open → Assigned → In Progress → Awaiting Client / On Hold → Resolved → Closed (client reply reopens).
- Ticket types: Incident, Service Request, Change Request, Problem, General Support.
- SLA targets per priority (editable), due dates computed at creation, breach/at-risk indicators, compliance %.
- Internal notes (hidden from clients), automatic audit entries for status / priority / assignee changes.
- Time logging per ticket, contract hours consumed vs allocated.
- Client → Project hierarchy; clients only see their own organisation's tickets.

## Not yet implemented (roadmap from the chat)

Email-to-ticket and outbound email, SignalR notifications, Hangfire jobs, attachments (S3), Microsoft Entra ID sign-in,
business-hours/holiday SLA calendars, AI features, Arabic/RTL, EF Core migrations (uses `EnsureCreated` for now),
user/client/project admin screens and knowledge article authoring.

## Switching database

`Program.cs` uses SQLite for zero-setup. For SQL Server replace the package
`Microsoft.EntityFrameworkCore.Sqlite` with `Microsoft.EntityFrameworkCore.SqlServer`, change `UseSqlite` to `UseSqlServer`
and the connection string in `appsettings.json`.

## Notes

- Logout is a simple GET endpoint (`/account/logout`); switch to a POST with an antiforgery token before going to production.
- Built without compiling in the authoring environment: if a Fluent UI Blazor package update changes an API, the fix is local to the affected `.razor` page.
