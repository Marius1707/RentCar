namespace RentCar.Shared.Auth;

/// <summary>
/// The user making the current request. Resolved from DI (scoped); every module uses it for
/// authorization and multi-tenant filtering instead of reading claims itself.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    Guid? UserId { get; }

    UserRole? Role { get; }

    /// <summary>The rental company of an Operator or Mechanic; null for Clients and Admins.</summary>
    Guid? PartnerId { get; }
}

public static class CurrentUserExtensions
{
    public static bool IsAdmin(this ICurrentUser user) => user.Role == UserRole.Admin;

    public static bool IsInRole(this ICurrentUser user, params UserRole[] roles) =>
        user.Role is { } role && roles.Contains(role);

    /// <summary>
    /// Multi-tenant rule: Admin sees every company; Operator and Mechanic only their own company.
    /// </summary>
    public static bool CanAccessPartner(this ICurrentUser user, Guid partnerId) =>
        user.IsAdmin() ||
        (user.IsInRole(UserRole.Operator, UserRole.Mechanic) && user.PartnerId == partnerId);
}
