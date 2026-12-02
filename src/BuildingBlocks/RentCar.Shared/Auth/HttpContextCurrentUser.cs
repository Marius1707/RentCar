using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace RentCar.Shared.Auth;

/// <summary>Reads the current user from the validated access token claims of the HTTP request.</summary>
internal sealed class HttpContextCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId => ReadGuid(RentCarClaimTypes.UserId);

    public UserRole? Role =>
        IsAuthenticated && Enum.TryParse<UserRole>(Principal!.FindFirstValue(RentCarClaimTypes.Role), out var role)
            ? role
            : null;

    public Guid? PartnerId => ReadGuid(RentCarClaimTypes.PartnerId);

    private Guid? ReadGuid(string claimType) =>
        IsAuthenticated && Guid.TryParse(Principal!.FindFirstValue(claimType), out var value) ? value : null;
}
