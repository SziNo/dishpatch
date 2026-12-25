using System.Security.Claims;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Auth;

/// <summary>The row of the person who sent the request. It is made at their first request.</summary>
internal sealed class CurrentUser(IHttpContextAccessor accessor, DishpatchDbContext database, TimeProvider time)
{
    private User? _user;

    private ClaimsPrincipal Principal =>
        accessor.HttpContext?.User ?? throw new InvalidOperationException("There is no request");

    /// <summary>The roles in use. A group this app does not know means nothing.</summary>
    public IReadOnlyList<string> RoleNames =>
        [Roles.Customer, .. new[] { Roles.Staff, Roles.Admin }.Where(Principal.IsInRole)];

    public Task<User> Get(CancellationToken cancel) => Get(Principal, cancel);

    /// <summary>For the live connection, which is not a request.</summary>
    public async Task<User> Get(ClaimsPrincipal principal, CancellationToken cancel)
    {
        if (_user is not null)
        {
            return _user;
        }

        var subject = principal.FindFirstValue("sub") ?? throw new InvalidOperationException("The token has no sub");
        _user = await Find(subject, cancel);
        if (_user is null)
        {
            // Two first requests can come at once: the unique index lets one in, both then read it.
            await database.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO dishpatch.users (id, subject, display_name, created_at)
                VALUES ({Guid.CreateVersion7()}, {subject}, {DisplayName(principal)}, {time.GetUtcNow()})
                ON CONFLICT (subject) DO NOTHING
                """,
                cancel);
            _user = await Find(subject, cancel);
        }

        return _user!;
    }

    private Task<User?> Find(string subject, CancellationToken cancel) =>
        database.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Subject == subject, cancel);

    /// <summary>Not every provider puts a name into the access token (Cognito does not).</summary>
    private static string DisplayName(ClaimsPrincipal principal)
    {
        var name = principal.FindFirstValue("name")?.Trim();
        return string.IsNullOrEmpty(name) ? "Customer" : name[..Math.Min(name.Length, 100)];
    }
}
