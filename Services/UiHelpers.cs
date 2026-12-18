using System.Globalization;
using ServiceDesk.Web.Data;

namespace ServiceDesk.Web.Services;

public static class UiHelpers
{
    public static string Date(DateTime utc) => utc.ToLocalTime().ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture);
    public static string DateOnly(DateTime utc) => utc.ToLocalTime().ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    public static string Span(TimeSpan d) =>
        d.TotalDays >= 1 ? $"{(int)d.TotalDays}d {d.Hours}h"
        : d.TotalHours >= 1 ? $"{(int)d.TotalHours}h {d.Minutes}m"
        : $"{Math.Max(0, (int)d.TotalMinutes)}m";

    public static string Minutes(int minutes) =>
        minutes % (24 * 60) == 0 && minutes >= 24 * 60 ? $"{minutes / (24 * 60)} days"
        : minutes % 60 == 0 ? $"{minutes / 60} hours"
        : $"{minutes} minutes";

    public static string SlaText(Ticket t)
    {
        var now = DateTime.UtcNow;
        if (t.IsClosed) return t.IsBreached(now) ? "Breached" : "Met";
        var left = t.ResolutionDue - now;
        return left < TimeSpan.Zero ? $"Breached {Span(-left)} ago" : $"{Span(left)} left";
    }

    public static string SlaClass(Ticket t)
    {
        var now = DateTime.UtcNow;
        if (t.IsClosed) return t.IsBreached(now) ? "sla-bad" : "sla-ok";
        var left = t.ResolutionDue - now;
        return left < TimeSpan.Zero ? "sla-bad" : left < TimeSpan.FromHours(2) ? "sla-warn" : "sla-ok";
    }

    public static int Pct(double value, double max) =>
        max <= 0 ? 0 : (int)Math.Clamp(Math.Round(value * 100 / max), 0, 100);

    public static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? "?" : string.Concat(parts.Take(2).Select(p => char.ToUpper(p[0])));
    }
}
