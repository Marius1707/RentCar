using RentCar.Shared.Hashing;

namespace RentCar.Modules.Contracts.Domain;

/// <summary>
/// SHA-256 of the signed content of a contract version or an addendum, over the canonical JSON of the document
/// (<see cref="CanonicalJson"/>, shared with the other modules that sign documents).
/// </summary>
public static class ContractContentHasher
{
    public static string HashContract(string number, int version, ContractTerms terms) =>
        CanonicalJson.Hash(new { Document = "RentalContract", Number = number, Version = version, Terms = terms });

    public static string HashAddendum(string number, AddendumKind kind, int fromVersion, int toVersion, IReadOnlyList<ContractDifference> changes, ContractTerms newTerms) =>
        CanonicalJson.Hash(new { Document = "Addendum", Number = number, Kind = kind, FromVersion = fromVersion, ToVersion = toVersion, Changes = changes, Terms = newTerms });
}
