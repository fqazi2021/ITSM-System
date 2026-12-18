using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Web.Data;

namespace ServiceDesk.Web.Services;

public record DashboardData(
    int Open, int InProgress, int Breached, int ResolvedThisMonth, int Total, int AwaitingClient,
    Dictionary<TicketStatus, int> ByStatus, double SlaCompliance,
    List<Ticket> Recent, List<Ticket> Urgent, List<Ticket> Upcoming);

public record Bar(string Label, double Value);
public record PriorityStat(TicketPriority Priority, int Total, int Resolved, double AvgResolutionHours, double Compliance);
public record ContractStat(string Client, double Allocated, double Used);
public record ReportData(
    List<Bar> Monthly, List<PriorityStat> ByPriority, List<Bar> ByClient, List<Bar> Workload,
    List<ContractStat> Contracts, double AvgFirstResponseMinutes, double Compliance, int Total);

public record ClientSummary(Client Client, int Projects, int OpenTickets, double AllocatedHours, double UsedHours,
    DateTime? ContractEnd, double SlaCompliance);

public record ClientProfileData(Client Client, SupportContract? Contract, double UsedHours, int OpenTickets,
    double SlaCompliance, List<Ticket> RecentTickets, List<Bar> Trend);

public class InsightService(IDbContextFactory<AppDbContext> factory)
{
    public static double Compliance(IEnumerable<Ticket> tickets)
    {
        var closed = tickets.Where(t => t.IsClosed).ToList();
        if (closed.Count == 0) return 100;
        var met = closed.Count(t => !t.IsBreached(DateTime.UtcNow));
        return Math.Round(met * 100.0 / closed.Count, 1);
    }

    // ---------- Dashboard (internal and client portal) ----------
    public async Task<DashboardData> GetDashboardAsync(UserScope s)
    {
        await using var db = await factory.CreateDbContextAsync();
        var all = await TicketService.Scoped(db, s).ToListAsync();
        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var open = all.Where(t => !t.IsClosed).ToList();

        return new DashboardData(
            Open: open.Count,
            InProgress: all.Count(t => t.Status == TicketStatus.InProgress),
            Breached: open.Count(t => t.ResolutionDue < now),
            ResolvedThisMonth: all.Count(t => t.IsClosed && (t.ResolvedAt ?? t.UpdatedAt) >= monthStart),
            Total: all.Count,
            AwaitingClient: all.Count(t => t.Status == TicketStatus.AwaitingClient),
            ByStatus: Enum.GetValues<TicketStatus>().ToDictionary(st => st, st => all.Count(t => t.Status == st)),
            SlaCompliance: Compliance(all),
            Recent: all.OrderByDescending(t => t.CreatedAt).Take(6).ToList(),
            Urgent: open.Where(t => t.Priority <= TicketPriority.P2High).OrderBy(t => t.ResolutionDue).Take(5).ToList(),
            Upcoming: open.Where(t => t.ResolutionDue >= now).OrderBy(t => t.ResolutionDue).Take(5).ToList());
    }

    // ---------- Reports ----------
    public async Task<ReportData> GetReportsAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        var s = new UserScope("", "", Roles.SuperAdmin, null);
        var all = await TicketService.Scoped(db, s).ToListAsync();
        var contracts = await db.Contracts.AsNoTracking().Include(c => c.Client).ToListAsync();
        var minutesByTicket = await db.TimeEntries.AsNoTracking()
            .GroupBy(e => e.TicketId).Select(g => new { g.Key, Minutes = g.Sum(x => x.Minutes) })
            .ToDictionaryAsync(x => x.Key, x => x.Minutes);
        var now = DateTime.UtcNow;

        var monthly = Enumerable.Range(0, 6).Select(i => now.AddMonths(i - 5))
            .Select(m => new Bar(m.ToString("MMM", CultureInfo.InvariantCulture),
                all.Count(t => t.CreatedAt.Year == m.Year && t.CreatedAt.Month == m.Month))).ToList();

        var byPriority = Enum.GetValues<TicketPriority>().Select(p =>
        {
            var items = all.Where(t => t.Priority == p).ToList();
            var done = items.Where(t => t.IsClosed && t.ResolvedAt.HasValue).ToList();
            var avg = done.Count == 0 ? 0 : done.Average(t => (t.ResolvedAt!.Value - t.CreatedAt).TotalHours);
            return new PriorityStat(p, items.Count, done.Count, Math.Round(avg, 1), Compliance(items));
        }).ToList();

        var byClient = all.GroupBy(t => t.Client!.Name).Select(g => new Bar(g.Key, g.Count()))
            .OrderByDescending(b => b.Value).ToList();
        var workload = all.Where(t => !t.IsClosed && t.Assignee != null).GroupBy(t => t.Assignee!.FullName)
            .Select(g => new Bar(g.Key, g.Count())).OrderByDescending(b => b.Value).ToList();

        var contractStats = contracts.Select(c => new ContractStat(c.Client!.Name, c.AllocatedHours,
            Math.Round(all.Where(t => t.ClientId == c.ClientId).Sum(t => minutesByTicket.GetValueOrDefault(t.Id)) / 60.0, 1))).ToList();

        var responded = all.Where(t => t.FirstRespondedAt.HasValue).ToList();
        var avgFirst = responded.Count == 0 ? 0 : responded.Average(t => (t.FirstRespondedAt!.Value - t.CreatedAt).TotalMinutes);

        return new ReportData(monthly, byPriority, byClient, workload, contractStats,
            Math.Round(avgFirst, 0), Compliance(all), all.Count);
    }

    // ---------- Clients ----------
    public async Task<List<ClientSummary>> GetClientSummariesAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        var clients = await db.Clients.AsNoTracking().Include(c => c.Projects).Include(c => c.Contracts).OrderBy(c => c.Name).ToListAsync();
        var tickets = await db.Tickets.AsNoTracking().ToListAsync();
        var minutes = await db.TimeEntries.AsNoTracking().Join(db.Tickets, e => e.TicketId, t => t.Id,
            (e, t) => new { t.ClientId, e.Minutes }).ToListAsync();

        return clients.Select(c =>
        {
            var ct = tickets.Where(t => t.ClientId == c.Id).ToList();
            var contract = c.Contracts.OrderByDescending(x => x.EndDate).FirstOrDefault();
            return new ClientSummary(c, c.Projects.Count, ct.Count(t => !t.IsClosed),
                c.Contracts.Sum(x => x.AllocatedHours),
                Math.Round(minutes.Where(m => m.ClientId == c.Id).Sum(m => m.Minutes) / 60.0, 1),
                contract?.EndDate, Compliance(ct));
        }).ToList();
    }

    public async Task<ClientProfileData?> GetClientProfileAsync(int id)
    {
        await using var db = await factory.CreateDbContextAsync();
        var client = await db.Clients.AsNoTracking().Include(c => c.Projects).Include(c => c.Contracts).Include(c => c.Users)
            .FirstOrDefaultAsync(c => c.Id == id);
        if (client is null) return null;

        var tickets = await db.Tickets.AsNoTracking().Include(t => t.Project).Include(t => t.Assignee)
            .Where(t => t.ClientId == id).OrderByDescending(t => t.CreatedAt).ToListAsync();
        var used = await db.TimeEntries.Where(e => db.Tickets.Any(t => t.Id == e.TicketId && t.ClientId == id))
            .SumAsync(e => (int?)e.Minutes) ?? 0;
        var now = DateTime.UtcNow;
        var trend = Enumerable.Range(0, 6).Select(i => now.AddMonths(i - 5))
            .Select(m => new Bar(m.ToString("MMM", CultureInfo.InvariantCulture),
                tickets.Count(t => t.CreatedAt.Year == m.Year && t.CreatedAt.Month == m.Month))).ToList();

        return new ClientProfileData(client, client.Contracts.OrderByDescending(c => c.EndDate).FirstOrDefault(),
            Math.Round(used / 60.0, 1), tickets.Count(t => !t.IsClosed), Compliance(tickets),
            tickets.Take(6).ToList(), trend);
    }

    // ---------- SLA policies ----------
    public async Task SavePolicyAsync(int id, int firstResponseMinutes, int resolutionMinutes)
    {
        if (firstResponseMinutes <= 0 || resolutionMinutes <= 0 || firstResponseMinutes > resolutionMinutes)
            throw new InvalidOperationException("Targets must be positive and first response must not exceed resolution.");
        await using var db = await factory.CreateDbContextAsync();
        var p = await db.SlaPolicies.FindAsync(id) ?? throw new InvalidOperationException("Policy not found.");
        p.FirstResponseMinutes = firstResponseMinutes;
        p.ResolutionMinutes = resolutionMinutes;
        await db.SaveChangesAsync();
    }

    // ---------- Knowledge base ----------
    public async Task<List<KbArticle>> GetArticlesAsync(string? search, string? category)
    {
        await using var db = await factory.CreateDbContextAsync();
        var q = db.KbArticles.AsNoTracking().Where(a => a.IsPublished);
        if (!string.IsNullOrWhiteSpace(category)) q = q.Where(a => a.Category == category);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            q = q.Where(a => a.Title.Contains(term) || a.Summary.Contains(term) || a.Body.Contains(term));
        }
        return await q.OrderByDescending(a => a.Views).ToListAsync();
    }

    public async Task<List<string>> GetCategoriesAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.KbArticles.AsNoTracking().Where(a => a.IsPublished).Select(a => a.Category).Distinct().OrderBy(c => c).ToListAsync();
    }

    public async Task RegisterViewAsync(int articleId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var a = await db.KbArticles.FindAsync(articleId);
        if (a is null) return;
        a.Views++;
        await db.SaveChangesAsync();
    }
}
