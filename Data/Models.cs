using System.ComponentModel.DataAnnotations.Schema;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;

namespace ServiceDesk.Web.Data;

public enum TicketStatus { Open, Assigned, InProgress, AwaitingClient, OnHold, Resolved, Closed }
public enum TicketPriority { P1Critical = 1, P2High = 2, P3Medium = 3, P4Low = 4 }
public enum TicketType { Incident, ServiceRequest, ChangeRequest, Problem, GeneralSupport }
public enum TicketView { All, Mine, Open, Breached, Resolved }

public static class Roles
{
    public const string SuperAdmin = "SuperAdmin";
    public const string SupportManager = "SupportManager";
    public const string SupportEngineer = "SupportEngineer";
    public const string Management = "Management";
    public const string ClientAdmin = "ClientAdmin";
    public const string ClientUser = "ClientUser";

    /// <summary>Internal AddSolTech users (can see the Support Portal).</summary>
    public const string Internal = "SuperAdmin,SupportManager,SupportEngineer,Management";
    /// <summary>Internal users who can work on tickets (Management is read-only).</summary>
    public const string Staff = "SuperAdmin,SupportManager,SupportEngineer";
    /// <summary>Managers who can change configuration such as SLA policies.</summary>
    public const string Managers = "SuperAdmin,SupportManager";
    /// <summary>Client Portal users.</summary>
    public const string Client = "ClientAdmin,ClientUser";

    public static readonly string[] All =
        [SuperAdmin, SupportManager, SupportEngineer, Management, ClientAdmin, ClientUser];
    public static readonly string[] InternalList = [SuperAdmin, SupportManager, SupportEngineer, Management];
    public static readonly string[] StaffList = [SuperAdmin, SupportManager, SupportEngineer];
}

public static class EnumExtensions
{
    /// <summary>"InProgress" -> "In Progress", "P1Critical" -> "P1 Critical".</summary>
    public static string Label(this Enum value) =>
        Regex.Replace(value.ToString(), "(?<=[a-z0-9])(?=[A-Z])", " ");
}

public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public int? ClientId { get; set; }
    public Client? Client { get; set; }
}

public class Client
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public string Industry { get; set; } = "";
    public string AccountManager { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public List<Project> Projects { get; set; } = [];
    public List<SupportContract> Contracts { get; set; } = [];
    public List<ApplicationUser> Users { get; set; } = [];
}

public class Project
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int ClientId { get; set; }
    public Client? Client { get; set; }
}

public class SupportContract
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public Client? Client { get; set; }
    public string Name { get; set; } = "";
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public double AllocatedHours { get; set; }
}

public class SlaPolicy
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public TicketPriority Priority { get; set; }
    public int FirstResponseMinutes { get; set; }
    public int ResolutionMinutes { get; set; }
}

public class Ticket
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Description { get; set; } = "";
    public TicketType Type { get; set; }
    public TicketPriority Priority { get; set; } = TicketPriority.P3Medium;
    public TicketStatus Status { get; set; } = TicketStatus.Open;

    public int ClientId { get; set; }
    public Client? Client { get; set; }
    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    public string RequesterId { get; set; } = "";
    public ApplicationUser? Requester { get; set; }
    public string? AssigneeId { get; set; }
    public ApplicationUser? Assignee { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime FirstResponseDue { get; set; }
    public DateTime ResolutionDue { get; set; }
    public DateTime? FirstRespondedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }

    public List<TicketComment> Comments { get; set; } = [];
    public List<TimeEntry> TimeEntries { get; set; } = [];

    [NotMapped] public bool IsClosed => Status is TicketStatus.Resolved or TicketStatus.Closed;

    public bool IsBreached(DateTime nowUtc) =>
        IsClosed ? (ResolvedAt ?? UpdatedAt) > ResolutionDue : nowUtc > ResolutionDue;
}

public class TicketComment
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public string AuthorId { get; set; } = "";
    public ApplicationUser? Author { get; set; }
    public string Body { get; set; } = "";
    public bool IsInternal { get; set; }
    /// <summary>System generated audit entries (status changes, assignment...).</summary>
    public bool IsSystem { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class TimeEntry
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public string UserId { get; set; } = "";
    public ApplicationUser? User { get; set; }
    public int Minutes { get; set; }
    public string Note { get; set; } = "";
    public DateTime LoggedAt { get; set; }
}

public class KbArticle
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Category { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Body { get; set; } = "";
    public int Views { get; set; }
    public bool IsPublished { get; set; } = true;
    public DateTime UpdatedAt { get; set; }
}
