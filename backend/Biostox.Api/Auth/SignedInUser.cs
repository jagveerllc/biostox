using System.Security.Claims;

namespace Biostox.Api.Auth;

internal static class SignedInUser
{
    /// <summary>The person's ID in Accounts, for an endpoint that needs sign-in. A key acts for a person too.</summary>
    public static string Sub(this ClaimsPrincipal user) => user.FindFirstValue("sub")!;
}
