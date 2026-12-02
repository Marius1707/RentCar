using RentCar.Shared.Results;

namespace RentCar.Modules.Partners.Domain.Partners;

public static class PartnerErrors
{
    public static Error NotFound(Guid id) =>
        Error.NotFound("Partners.Partner.NotFound", $"Partner '{id}' was not found.");

    public static Error LocationNotFound(Guid id) =>
        Error.NotFound("Partners.Location.NotFound", $"Location '{id}' was not found.");

    public static Error DuplicateIdno(string idno) =>
        Error.Conflict("Partners.Partner.DuplicateIdno", $"A partner with IDNO '{idno}' already exists.");

    public static Error AlreadySuspended =>
        Error.Conflict("Partners.Partner.AlreadySuspended", "The partner is already suspended.");

    public static Error AlreadyActive =>
        Error.Conflict("Partners.Partner.AlreadyActive", "The partner is already active.");

    public static Error PartnerSuspended =>
        Error.Conflict("Partners.Partner.Suspended", "The partner is suspended; locations cannot be added.");

    public static Error HasVehicles(int count) =>
        Error.Conflict("Partners.Partner.HasVehicles", $"The partner still has {count} vehicle(s) in the fleet.");

    public static Error LocationHasVehicles(int count) =>
        Error.Conflict("Partners.Location.HasVehicles", $"The location still has {count} vehicle(s) assigned.");

    public static Error Forbidden =>
        Error.Forbidden("Partners.Forbidden", "You are not allowed to perform this operation.");
}
