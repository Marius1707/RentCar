namespace RentCar.Shared.Auth;

/// <summary>Platform roles (spec §1).</summary>
public enum UserRole
{
    Client,
    Operator,
    Mechanic,
    Admin
}

/// <summary>Role names as constants, for <c>[Authorize(Roles = ...)]</c>.</summary>
public static class Roles
{
    public const string Client = nameof(UserRole.Client);
    public const string Operator = nameof(UserRole.Operator);
    public const string Mechanic = nameof(UserRole.Mechanic);
    public const string Admin = nameof(UserRole.Admin);

    public const string Staff = Admin + "," + Operator + "," + Mechanic;
    public const string AdminOrOperator = Admin + "," + Operator;
}

/// <summary>Claim types written into the access token and read by <see cref="ICurrentUser"/>.</summary>
public static class RentCarClaimTypes
{
    public const string UserId = "sub";
    public const string Email = "email";
    public const string Role = "role";
    public const string PartnerId = "partner_id";
}
