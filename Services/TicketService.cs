using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Web.Data;

namespace ServiceDesk.Web.Services;

public record UserRow(string Id, string FullName, string Email, string Role, int? ClientId, string? ClientName, bool IsActive);

public class TicketInput
{
    public int ClientId { get; set; }
    public int ProjectId { get; set; }
    public string? RequesterId { get; set; }
    public string? AssigneeId { get; set; }
    public TicketType Type { get; set; } = TicketType.Incident;
    public TicketPriority Priority { get; set; } = TicketPriority.P3Medium;
    public string Subject { get; set; } = "";
    public string Description { get; set; } = "";
}

public class TicketService(IDbContextFactory<AppDbContext> factory, UserManager<ApplicationUser> userMgr)
{
    /// <summary>Tickets visible to the user. Clients only see their organisation; client users only their own.</summary>
    internal static IQueryable<Ticket> Scoped(AppDbContext db, UserScope s)
    {
        var q = db.Tickets.AsNoTracking()
            .Include(t => t.Client).Include(t => t.Project)
            .Include(t => t.Requester).Include(t => t.Assignee)
            .AsQueryable();
        if (!s.IsInternal)
        {
            q = q.Where(t => t.ClientId == s.ClientId);
            if (!s.IsClientAdmin) q = q.Where(t => t.RequesterId == s.UserId);
        }
        return q;
    }

    public async Task<List<Ticket>> ListAsync(UserScope s, TicketView view, string? search)
    {
        await using var db = await factory.CreateDbContextAsync();
        var q = Scoped(db, s);
        var now = DateTime.UtcNow;

        switch (view)
        {
            case TicketView.Mine:
                q = s.IsInternal ? q.Where(t => t.AssigneeId == s.UserId) : q.Where(t => t.RequesterId == s.UserId);
                break;
            case TicketView.Open:
                q = q.Where(t => t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed);
                break;
            case TicketView.Breached:
                q = q.Where(t => t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed && t.ResolutionDue < now);
                break;
            case TicketView.Resolved:
                q = q.Where(t => t.Status == TicketStatus.Resolved || t.Status == TicketStatus.Closed);
                break;
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            q = q.Where(t => t.Subject.Contains(term) || t.Number.Contains(term) || t.Client!.Name.Contains(term));
        }
        return await q.OrderByDescending(t => t.CreatedAt).ToListAsync();
    }

    public async Task<Ticket?> GetAsync(int id, UserScope s)
    {
        await using var db = await factory.CreateDbContextAsync();
        var t = await Scoped(db, s)
            .Include(x => x.Comments.OrderBy(c => c.CreatedAt)).ThenInclude(c => c.Author)
            .Include(x => x.TimeEntries.OrderBy(e => e.LoggedAt)).ThenInclude(e => e.User)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id);

        if (t != null && !s.IsInternal)
        {
            t.Comments = t.Comments.Where(c => !c.IsInternal).ToList();
            t.TimeEntries = [];
        }
        return t;
    }

    // ---------- Lookups ----------
    public async Task<List<Client>> GetClientsAsync(UserScope s)
    {
        await using var db = await factory.CreateDbContextAsync();
        var q = db.Clients.AsNoTracking().Where(c => c.IsActive);
        if (!s.IsInternal) q = q.Where(c => c.Id == s.ClientId);
        return await q.OrderBy(c => c.Name).ToListAsync();
    }

    /// <summary>All active clients — for assigning users to an organisation.</summary>
    public async Task<List<Client>> GetAllClientsAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Clients.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Name).ToListAsync();
    }

    public async Task<List<Project>> GetProjectsAsync(int clientId)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Projects.AsNoTracking().Where(p => p.ClientId == clientId).OrderBy(p => p.Name).ToListAsync();
    }

    public async Task<List<ApplicationUser>> GetClientUsersAsync(int clientId)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Users.AsNoTracking().Where(u => u.ClientId == clientId).OrderBy(u => u.FullName).ToListAsync();
    }

    /// <summary>Support staff who can be assigned tickets.</summary>
    public async Task<List<ApplicationUser>> GetStaffAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        var staffRoles = Roles.StaffList;
        var q = from u in db.Users
                join ur in db.UserRoles on u.Id equals ur.UserId
                join r in db.Roles on ur.RoleId equals r.Id
                where staffRoles.Contains(r.Name!)
                select u;
        return await q.AsNoTracking().Distinct().OrderBy(u => u.FullName).ToListAsync();
    }

    public async Task<List<SlaPolicy>> GetPoliciesAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.SlaPolicies.AsNoTracking().OrderBy(p => p.Priority).ToListAsync();
    }

    // ---------- User management (Super Admin only) ----------
    public async Task<List<UserRow>> GetUsersAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        var users = await db.Users.AsNoTracking().Include(u => u.Client).OrderBy(u => u.FullName).ToListAsync();

        var rows = new List<UserRow>();
        foreach (var u in users)
        {
            var role = (await userMgr.GetRolesAsync(u)).FirstOrDefault() ?? "";
            rows.Add(new UserRow(
                u.Id, u.FullName ?? "", u.Email ?? "", role, u.ClientId, u.Client?.Name, u.IsActive));
        }
        return rows;
    }

    public async Task<string> CreateUserAsync(string email, string fullName, string role, int? clientId, string password)
    {
        if (await userMgr.FindByEmailAsync(email) is not null)
            throw new InvalidOperationException("A user with this email already exists.");

        var u = new ApplicationUser
        {
            UserName = email, Email = email, EmailConfirmed = true,
            FullName = fullName ?? "", ClientId = clientId, IsActive = true
        };
        var res = await userMgr.CreateAsync(u, password);
        if (!res.Succeeded) throw new InvalidOperationException(string.Join("; ", res.Errors.Select(e => e.Description)));
        res = await userMgr.AddToRoleAsync(u, role);
        if (!res.Succeeded) throw new InvalidOperationException(string.Join("; ", res.Errors.Select(e => e.Description)));
        return u.Id;
    }

    public async Task UpdateUserAsync(string id, string fullName, string role, int? clientId, bool isActive)
    {
        await using var db = await factory.CreateDbContextAsync();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id)
                ?? throw new InvalidOperationException("User not found.");
        var roles = await userMgr.GetRolesAsync(u);
        if (roles.Contains(Roles.SuperAdmin) && role != Roles.SuperAdmin)
        {
            var superAdmins = await userMgr.GetUsersInRoleAsync(Roles.SuperAdmin);
            if (superAdmins.Count == 1)
                throw new InvalidOperationException("There must be at least one Super Admin.");
        }

        u.FullName = fullName ?? "";
        u.ClientId = clientId;
        u.IsActive = isActive;
        await db.SaveChangesAsync();

        var currentRoles = await userMgr.GetRolesAsync(u);
        foreach (var r in currentRoles.Except([role]))
            await userMgr.RemoveFromRoleAsync(u, r);
        if (!currentRoles.Contains(role))
            await userMgr.AddToRoleAsync(u, role);
    }

    public async Task DeleteUserAsync(string id)
    {
        await using var db = await factory.CreateDbContextAsync();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id)
                ?? throw new InvalidOperationException("User not found.");
        var roles = await userMgr.GetRolesAsync(u);
        if (roles.Contains(Roles.SuperAdmin))
        {
            var superAdmins = await userMgr.GetUsersInRoleAsync(Roles.SuperAdmin);
            if (superAdmins.Count == 1)
                throw new InvalidOperationException("There must be at least one Super Admin.");
        }
        await userMgr.DeleteAsync(u);
    }

    // ---------- Commands ----------
    public async Task<int> CreateAsync(UserScope s, TicketInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Subject)) throw new InvalidOperationException("Subject is required.");
        if (string.IsNullOrWhiteSpace(input.Description)) throw new InvalidOperationException("Description is required.");

        await using var db = await factory.CreateDbContextAsync();
        var clientId = s.IsInternal ? input.ClientId : s.ClientId ?? throw new InvalidOperationException("No client.");
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == input.ProjectId && p.ClientId == clientId)
                      ?? throw new InvalidOperationException("Please choose a project for this client.");
        var policy = await db.SlaPolicies.FirstOrDefaultAsync(p => p.Priority == input.Priority)
                     ?? throw new InvalidOperationException("No SLA policy for this priority.");

        var now = DateTime.UtcNow;
        var requesterId = s.IsInternal && !string.IsNullOrEmpty(input.RequesterId) ? input.RequesterId : s.UserId;
        var ticket = new Ticket
        {
            Number = "TMP-" + Guid.NewGuid().ToString("N")[..8],
            Subject = input.Subject.Trim(), Description = input.Description.Trim(),
            Type = input.Type, Priority = input.Priority,
            ClientId = clientId, ProjectId = project.Id, RequesterId = requesterId,
            AssigneeId = s.IsInternal && !string.IsNullOrEmpty(input.AssigneeId) ? input.AssigneeId : null,
            CreatedAt = now, UpdatedAt = now,
            FirstResponseDue = now.AddMinutes(policy.FirstResponseMinutes),
            ResolutionDue = now.AddMinutes(policy.ResolutionMinutes),
        };
        ticket.Status = ticket.AssigneeId == null ? TicketStatus.Open : TicketStatus.Assigned;
        ticket.Comments.Add(new TicketComment { AuthorId = requesterId, Body = ticket.Description, CreatedAt = now });

        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();
        ticket.Number = $"TKT-{1000 + ticket.Id}";
        await db.SaveChangesAsync();
        return ticket.Id;
    }

    public async Task AddCommentAsync(int ticketId, UserScope s, string body, bool isInternal)
    {
        if (string.IsNullOrWhiteSpace(body)) return;
        await using var db = await factory.CreateDbContextAsync();
        var ticket = await Scoped(db, s).FirstOrDefaultAsync(t => t.Id == ticketId)
                     ?? throw new InvalidOperationException("Ticket not found.");
        // Scoped() is AsNoTracking – load a tracked copy to update.
        var tracked = await db.Tickets.FirstAsync(t => t.Id == ticket.Id);
        var now = DateTime.UtcNow;

        db.Comments.Add(new TicketComment
        {
            TicketId = tracked.Id, AuthorId = s.UserId, Body = body.Trim(),
            IsInternal = isInternal && s.IsInternal, CreatedAt = now
        });

        if (s.CanWorkTickets && !isInternal && tracked.FirstRespondedAt == null)
            tracked.FirstRespondedAt = now;
        if (!s.IsInternal && tracked.Status == TicketStatus.AwaitingClient)
            tracked.Status = TicketStatus.InProgress;
        if (!s.IsInternal && tracked.IsClosed)
        {
            tracked.Status = TicketStatus.Open; // reopen on client reply
            tracked.ResolvedAt = null;
        }
        tracked.UpdatedAt = now;
        await db.SaveChangesAsync();
    }

    public async Task UpdateAsync(int ticketId, UserScope s, TicketStatus status, TicketPriority priority, string? assigneeId)
    {
        if (!s.CanWorkTickets) throw new UnauthorizedAccessException();
        await using var db = await factory.CreateDbContextAsync();
        var t = await db.Tickets.Include(x => x.Assignee).FirstOrDefaultAsync(x => x.Id == ticketId)
                ?? throw new InvalidOperationException("Ticket not found.");
        var now = DateTime.UtcNow;
        var changes = new List<string>();

        if (assigneeId != t.AssigneeId)
        {
            var name = assigneeId == null ? "Unassigned" : (await db.Users.FindAsync(assigneeId))?.FullName ?? "Unknown";
            changes.Add($"Assignee → {name}");
            t.AssigneeId = assigneeId;
            if (assigneeId != null && status == TicketStatus.Open && t.Status == TicketStatus.Open)
                status = TicketStatus.Assigned;
        }
        if (priority != t.Priority)
        {
            var policy = await db.SlaPolicies.FirstOrDefaultAsync(p => p.Priority == priority);
            changes.Add($"Priority {t.Priority.Label()} → {priority.Label()}");
            t.Priority = priority;
            if (policy != null)
            {
                t.FirstResponseDue = t.CreatedAt.AddMinutes(policy.FirstResponseMinutes);
                t.ResolutionDue = t.CreatedAt.AddMinutes(policy.ResolutionMinutes);
            }
        }
        if (status != t.Status)
        {
            changes.Add($"Status {t.Status.Label()} → {status.Label()}");
            t.Status = status;
            t.ResolvedAt = status is TicketStatus.Resolved or TicketStatus.Closed ? (t.ResolvedAt ?? now) : null;
            if (t.FirstRespondedAt == null && status != TicketStatus.Open) t.FirstRespondedAt = now;
        }

        if (changes.Count == 0) return;
        t.UpdatedAt = now;
        db.Comments.Add(new TicketComment
        {
            TicketId = t.Id, AuthorId = s.UserId, IsSystem = true, IsInternal = false, CreatedAt = now,
            Body = $"{s.FullName} changed: " + string.Join("; ", changes)
        });
        await db.SaveChangesAsync();
    }

    public async Task LogTimeAsync(int ticketId, UserScope s, int minutes, string note)
    {
        if (!s.CanWorkTickets) throw new UnauthorizedAccessException();
        if (minutes <= 0) throw new InvalidOperationException("Minutes must be greater than zero.");
        await using var db = await factory.CreateDbContextAsync();
        db.TimeEntries.Add(new TimeEntry
        {
            TicketId = ticketId, UserId = s.UserId, Minutes = minutes,
            Note = note?.Trim() ?? "", LoggedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }
}
