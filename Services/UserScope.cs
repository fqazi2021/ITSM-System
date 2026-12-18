using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Web.Data;

namespace ServiceDesk.Web.Services;

/// <summary>Who is the signed-in user and what are they allowed to see.</summary>
public record UserScope(string UserId, string FullName, string Role, int? ClientId)
{
    public bool IsInternal => Roles.InternalList.Contains(Role);
    public bool CanWorkTickets => Roles.StaffList.Contains(Role);
    public bool CanManage => Role is Roles.SuperAdmin or Roles.SupportManager;
    public bool IsClientAdmin => Role == Roles.ClientAdmin;
}

public class CurrentUserService(AuthenticationStateProvider auth, IDbContextFactory<AppDbContext> factory)
{
    private UserScope? _cached;

    public async Task<UserScope> GetAsync()
    {
        if (_cached is not null) return _cached;

        var state = await auth.GetAuthenticationStateAsync();
        var principal = state.User;
        var id = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                 ?? throw new InvalidOperationException("Not signed in.");

        await using var db = await factory.CreateDbContextAsync();
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == id);
        var role = Roles.All.FirstOrDefault(principal.IsInRole) ?? "";
        return _cached = new UserScope(user.Id, user.FullName, role, user.ClientId);
    }
}
