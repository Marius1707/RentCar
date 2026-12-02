using RentCar.Shared.Domain;

namespace RentCar.Modules.Pricing.Domain.Configuration;

/// <summary>Date interval with a price change, e.g. summer or holidays +15% (negative = off-season discount).</summary>
public sealed class Season : AggregateRoot
{
    private Season()
    {
        // EF Core
    }

    private Season(Guid partnerId) => PartnerId = partnerId;

    public Guid PartnerId { get; private set; }

    public string Name { get; private set; } = null!;

    public DateOnly StartDate { get; private set; }

    /// <summary>Inclusive.</summary>
    public DateOnly EndDate { get; private set; }

    public decimal Percent { get; private set; }

    public static Season Create(Guid partnerId, string name, DateOnly startDate, DateOnly endDate, decimal percent)
    {
        var season = new Season(partnerId);
        season.Update(name, startDate, endDate, percent);
        return season;
    }

    public void Update(string name, DateOnly startDate, DateOnly endDate, decimal percent)
    {
        Name = name.Trim();
        StartDate = startDate;
        EndDate = endDate;
        Percent = percent;
    }

    public bool Covers(DateOnly date) => StartDate <= date && date <= EndDate;
}
