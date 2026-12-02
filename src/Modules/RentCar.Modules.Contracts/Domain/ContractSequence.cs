using RentCar.Shared.Domain;

namespace RentCar.Modules.Contracts.Domain;

/// <summary>Contract numbering per company and (local) year: CTR-2026-000001, CTR-2026-000002, …</summary>
public sealed class ContractSequence : AggregateRoot
{
    public const string Prefix = "CTR";

    private ContractSequence()
    {
        // EF Core
    }

    public ContractSequence(Guid partnerId, int year)
    {
        PartnerId = partnerId;
        Year = year;
    }

    public Guid PartnerId { get; private set; }

    public int Year { get; private set; }

    public int LastNumber { get; private set; }

    public (string Number, int Sequence) Next()
    {
        LastNumber++;
        return (Format(Year, LastNumber), LastNumber);
    }

    public static string Format(int year, int sequence) => $"{Prefix}-{year}-{sequence:000000}";
}
