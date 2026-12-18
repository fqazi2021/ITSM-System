using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ServiceDesk.Web.Data;

/// <summary>Creates the database and fills it with demo data on first run.</summary>
public static class DbSeeder
{
    public const string DemoPassword = "Pass@123";

    public static async Task SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roleMgr = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userMgr = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        await db.Database.EnsureCreatedAsync();
        if (await db.Clients.AnyAsync()) return;

        foreach (var r in Roles.All)
            await roleMgr.CreateAsync(new IdentityRole(r));

        // ---- Clients & projects (illustrative, from the requirements) ----
        var bm = new Client { Name = "Bank Muscat", Code = "BM", Industry = "Banking", AccountManager = "Salim Al Harthy" };
        var lng = new Client { Name = "Oman LNG", Code = "OLNG", Industry = "Energy", AccountManager = "Fatma Al Balushi" };
        var alizz = new Client { Name = "Alizz Islamic Bank", Code = "ALIZZ", Industry = "Banking", AccountManager = "Salim Al Harthy" };
        bm.Projects = new[] { "Public Website", "iShare Portal", "eBriefcase", "Pre-Production Checklist", "EPPM" }
            .Select(n => new Project { Name = n }).ToList();
        lng.Projects = [new Project { Name = "SharePoint Portal" }];
        alizz.Projects = [new Project { Name = "Application Support" }];
        var today = DateTime.UtcNow.Date;
        bm.Contracts = [new SupportContract { Name = "BM Annual Support 2026", StartDate = today.AddMonths(-8), EndDate = today.AddMonths(4), AllocatedHours = 600 }];
        lng.Contracts = [new SupportContract { Name = "OLNG SharePoint Support", StartDate = today.AddMonths(-5), EndDate = today.AddMonths(7), AllocatedHours = 240 }];
        alizz.Contracts = [new SupportContract { Name = "Alizz Application Support", StartDate = today.AddMonths(-2), EndDate = today.AddMonths(10), AllocatedHours = 360 }];
        db.Clients.AddRange(bm, lng, alizz);

        // ---- SLA policies (illustrative targets) ----
        var policies = new List<SlaPolicy>
        {
            new() { Name = "P1 – Critical", Priority = TicketPriority.P1Critical, FirstResponseMinutes = 15, ResolutionMinutes = 4 * 60 },
            new() { Name = "P2 – High",     Priority = TicketPriority.P2High,     FirstResponseMinutes = 30, ResolutionMinutes = 8 * 60 },
            new() { Name = "P3 – Medium",   Priority = TicketPriority.P3Medium,   FirstResponseMinutes = 2 * 60, ResolutionMinutes = 24 * 60 },
            new() { Name = "P4 – Low",      Priority = TicketPriority.P4Low,      FirstResponseMinutes = 4 * 60, ResolutionMinutes = 72 * 60 },
        };
        db.SlaPolicies.AddRange(policies);
        await db.SaveChangesAsync();

        // ---- Users ----
        async Task<ApplicationUser> AddUser(string email, string name, string role, int? clientId = null)
        {
            var u = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, FullName = name, ClientId = clientId };
            var res = await userMgr.CreateAsync(u, DemoPassword);
            if (!res.Succeeded) throw new InvalidOperationException(string.Join("; ", res.Errors.Select(e => e.Description)));
            await userMgr.AddToRoleAsync(u, role);
            return u;
        }

        await AddUser("admin@addsoltech.com", "System Administrator", Roles.SuperAdmin);
        var manager = await AddUser("manager@addsoltech.com", "Maryam Al Said", Roles.SupportManager);
        var eng1 = await AddUser("engineer1@addsoltech.com", "Khalid Al Rawahi", Roles.SupportEngineer);
        var eng2 = await AddUser("engineer2@addsoltech.com", "Aisha Al Lawati", Roles.SupportEngineer);
        await AddUser("management@addsoltech.com", "Executive Management", Roles.Management);

        var bmAdmin = await AddUser("admin@bankmuscat.example", "Hamad Al Kindi", Roles.ClientAdmin, bm.Id);
        var bmUser = await AddUser("user@bankmuscat.example", "Noor Al Siyabi", Roles.ClientUser, bm.Id);
        var lngAdmin = await AddUser("admin@omanlng.example", "Yousuf Al Hinai", Roles.ClientAdmin, lng.Id);
        var alizzUser = await AddUser("user@alizz.example", "Rashid Al Amri", Roles.ClientUser, alizz.Id);

        var staff = new[] { manager, eng1, eng2 };
        var requestersByClient = new Dictionary<int, ApplicationUser[]>
        {
            [bm.Id] = [bmAdmin, bmUser], [lng.Id] = [lngAdmin], [alizz.Id] = [alizzUser]
        };
        var clients = new[] { bm, lng, alizz };

        // ---- Tickets ----
        var subjects = new (string Subject, TicketType Type)[]
        {
            ("Public website homepage loads slowly", TicketType.Incident),
            ("Unable to log in to iShare portal", TicketType.Incident),
            ("Request: add new user to eBriefcase", TicketType.ServiceRequest),
            ("PDF export fails on pre-production checklist", TicketType.Incident),
            ("Change request: update banner on public website", TicketType.ChangeRequest),
            ("EPPM dashboard shows incorrect totals", TicketType.Incident),
            ("SharePoint site permissions request", TicketType.ServiceRequest),
            ("SharePoint search returns no results", TicketType.Incident),
            ("Recurring timeout on document upload", TicketType.Problem),
            ("How do I configure email notifications?", TicketType.GeneralSupport),
            ("Password reset email not received", TicketType.Incident),
            ("Request: monthly usage report", TicketType.ServiceRequest),
            ("Change request: extend session timeout", TicketType.ChangeRequest),
            ("Application error 500 after deployment", TicketType.Incident),
            ("Arabic text displays incorrectly in reports", TicketType.Incident),
        };
        var priorities = new[] { TicketPriority.P1Critical, TicketPriority.P2High, TicketPriority.P2High, TicketPriority.P3Medium,
                                 TicketPriority.P3Medium, TicketPriority.P3Medium, TicketPriority.P4Low, TicketPriority.P4Low };
        var openStates = new[] { TicketStatus.Open, TicketStatus.Assigned, TicketStatus.InProgress, TicketStatus.InProgress,
                                 TicketStatus.AwaitingClient, TicketStatus.OnHold };
        var rnd = new Random(42);
        var now = DateTime.UtcNow;
        var projects = await db.Projects.ToListAsync();

        for (var i = 0; i < 42; i++)
        {
            var client = clients[rnd.Next(clients.Length)];
            var project = projects.Where(p => p.ClientId == client.Id).OrderBy(_ => rnd.Next()).First();
            var requester = requestersByClient[client.Id][rnd.Next(requestersByClient[client.Id].Length)];
            var (subject, type) = subjects[rnd.Next(subjects.Length)];
            var priority = priorities[rnd.Next(priorities.Length)];
            var policy = policies.First(p => p.Priority == priority);
            var created = now.AddHours(-rnd.Next(2, 24 * 45));

            TicketStatus status;
            if (created < now.AddDays(-6))
                status = rnd.NextDouble() < 0.88 ? (rnd.NextDouble() < 0.7 ? TicketStatus.Closed : TicketStatus.Resolved) : TicketStatus.InProgress;
            else
                status = rnd.NextDouble() < 0.2 ? TicketStatus.Resolved : openStates[rnd.Next(openStates.Length)];

            var assignee = status == TicketStatus.Open ? null : staff[rnd.Next(staff.Length)];
            var t = new Ticket
            {
                Number = $"TKT-{1001 + i}",
                Subject = subject,
                Description = $"{subject}. Reported by {requester.FullName} ({client.Name}). Please investigate and advise.",
                Type = type, Priority = priority, Status = status,
                ClientId = client.Id, ProjectId = project.Id,
                RequesterId = requester.Id, AssigneeId = assignee?.Id,
                CreatedAt = created, UpdatedAt = created,
                FirstResponseDue = created.AddMinutes(policy.FirstResponseMinutes),
                ResolutionDue = created.AddMinutes(policy.ResolutionMinutes),
            };

            if (status != TicketStatus.Open)
                t.FirstRespondedAt = Min(now, created.AddMinutes(policy.FirstResponseMinutes * (0.3 + rnd.NextDouble() * 1.2)));
            if (t.IsClosed)
            {
                t.ResolvedAt = Min(now, created.AddMinutes(policy.ResolutionMinutes * (0.4 + rnd.NextDouble() * 0.9)));
                t.UpdatedAt = t.ResolvedAt.Value;
            }
            else if (t.FirstRespondedAt.HasValue) t.UpdatedAt = t.FirstRespondedAt.Value;

            t.Comments.Add(new TicketComment { AuthorId = requester.Id, Body = t.Description, CreatedAt = created });
            if (assignee != null && t.FirstRespondedAt.HasValue)
                t.Comments.Add(new TicketComment
                {
                    AuthorId = assignee.Id, CreatedAt = t.FirstRespondedAt.Value,
                    Body = "Thanks for reporting this. We have started looking into it and will keep you updated."
                });
            if (assignee != null && rnd.NextDouble() < 0.4)
                t.Comments.Add(new TicketComment
                {
                    AuthorId = assignee.Id, IsInternal = true, CreatedAt = t.FirstRespondedAt ?? created,
                    Body = "Internal: checked logs, looks related to last deployment. Verifying with the developer."
                });
            if (assignee != null && (t.IsClosed || rnd.NextDouble() < 0.5))
                t.TimeEntries.Add(new TimeEntry
                {
                    UserId = assignee.Id, Minutes = rnd.Next(2, 16) * 15, LoggedAt = t.UpdatedAt,
                    Note = "Investigation and fix"
                });
            db.Tickets.Add(t);
        }

        // ---- Knowledge base ----
        var kb = new (string Title, string Category, string Summary, string Body)[]
        {
            ("How to reset your portal password", "Access & Login", "Self-service password reset steps.",
             "1. Open the sign-in page and select 'Forgot password'.\n2. Enter your work email address.\n3. Follow the link in the email (valid for 30 minutes).\n4. If the email does not arrive, check your junk folder and raise a ticket."),
            ("Raising an effective support ticket", "Getting Started", "What to include so we can resolve issues faster.",
             "Include the affected system, what you expected to happen, what actually happened, any error message, and screenshots. Choose the priority honestly: P1 is for complete outages with no workaround."),
            ("Understanding SLA priorities", "Getting Started", "P1 to P4 definitions and response targets.",
             "P1 Critical: service down. P2 High: major function impaired. P3 Medium: partial impact with workaround. P4 Low: minor issue or question. Targets are defined in your support contract."),
            ("SharePoint: requesting site permissions", "SharePoint", "How to request access to a site or library.",
             "Ask the site owner or raise a Service Request with the site URL, the user and the required permission level (Read, Contribute, Edit, Full Control)."),
            ("Known issue: slow document uploads over VPN", "Known Issues", "Workaround for uploads timing out.",
             "Large uploads over VPN may time out. Workaround: upload files under 50 MB or connect directly to the corporate network. A permanent fix is planned in the next release."),
            ("Supported browsers", "Getting Started", "Browsers that are tested with our applications.",
             "Latest versions of Microsoft Edge, Google Chrome and Mozilla Firefox are supported. Internet Explorer is not supported."),
            ("Configuring email notifications", "Notifications", "Choose which ticket updates reach your inbox.",
             "Open your profile, select Notifications and choose events: ticket created, comment added, status changed, resolved."),
            ("Exporting reports to PDF and Excel", "Reporting", "Export options and tips for large reports.",
             "Use the Export menu on the report page. For reports over 10,000 rows use Excel export and apply filters first."),
        };
        var rndViews = new Random(7);
        foreach (var a in kb)
            db.KbArticles.Add(new KbArticle
            {
                Title = a.Title, Category = a.Category, Summary = a.Summary, Body = a.Body,
                Views = rndViews.Next(20, 600), UpdatedAt = now.AddDays(-rndViews.Next(1, 90))
            });

        await db.SaveChangesAsync();
    }

    static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}
