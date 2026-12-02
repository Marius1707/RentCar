using RentCar.Modules.Fleet.Domain.Vehicles.Events;
using RentCar.Modules.Fleet.Domain.Vehicles.States;
using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Fleet.Domain.Vehicles;

/// <summary>
/// Vehicle aggregate (spec §2) and the CONTEXT of the State pattern: every status change is
/// delegated to the current <see cref="VehicleState"/>, which accepts or rejects it.
/// Times are passed in (<c>utcNow</c>) so the domain stays deterministic and testable.
/// </summary>
public sealed class Vehicle : AggregateRoot
{
    public static readonly IReadOnlyList<VehicleDocumentType> MandatoryDocuments = [VehicleDocumentType.Rca, VehicleDocumentType.Itp];

    private readonly List<VehicleDocument> _documents = [];
    private List<string> _photos = [];
    private List<string> _features = [];

    private Vehicle()
    {
        // EF Core
    }

    private Vehicle(Guid partnerId, string vin, string registrationNumber)
    {
        PartnerId = partnerId;
        Vin = vin;
        RegistrationNumber = registrationNumber;
        Status = VehicleStatus.Available;
    }

    /// <summary>Owning rental company (Partners module). Referenced by id only.</summary>
    public Guid PartnerId { get; private set; }

    /// <summary>Current branch of the owning company (Partners module). Referenced by id only.</summary>
    public Guid CurrentLocationId { get; private set; }

    public string Vin { get; private set; } = null!;

    public string RegistrationNumber { get; private set; } = null!;

    public string Make { get; private set; } = null!;

    public string Model { get; private set; } = null!;

    public int Year { get; private set; }

    /// <summary>Odometer in km. Never decreases.</summary>
    public int Mileage { get; private set; }

    public FuelType FuelType { get; private set; }

    public Transmission Transmission { get; private set; }

    public int Seats { get; private set; }

    public VehicleClass Class { get; private set; }

    public string Color { get; private set; } = null!;

    /// <summary>Photo URLs / storage keys.</summary>
    public IReadOnlyList<string> Photos => _photos;

    /// <summary>Equipment, e.g. "AirConditioning", "Navigation", "Bluetooth".</summary>
    public IReadOnlyList<string> Features => _features;

    public VehicleStatus Status { get; private set; }

    public IReadOnlyCollection<VehicleDocument> Documents => _documents.AsReadOnly();

    /// <summary>Current state object, rebuilt from the persisted <see cref="Status"/>.</summary>
    public VehicleState State => VehicleState.From(Status);

    public static Vehicle Register(
        Guid partnerId,
        Guid currentLocationId,
        string vin,
        string registrationNumber,
        string make,
        string model,
        int year,
        int mileage,
        FuelType fuelType,
        Transmission transmission,
        int seats,
        VehicleClass vehicleClass,
        string color,
        IEnumerable<string>? photos,
        IEnumerable<string>? features,
        DateTime utcNow)
    {
        var vehicle = new Vehicle(partnerId, NormalizeIdentifier(vin), NormalizeIdentifier(registrationNumber))
        {
            CurrentLocationId = currentLocationId,
            Mileage = mileage
        };

        vehicle.SetDetails(make, model, year, fuelType, transmission, seats, vehicleClass, color, photos, features);
        vehicle.Raise(new VehicleRegisteredDomainEvent(vehicle.Id, partnerId, vehicleClass, utcNow));
        vehicle.RaiseDetailsChanged(isNew: true, utcNow);

        return vehicle;
    }

    public Result UpdateDetails(
        string registrationNumber,
        string make,
        string model,
        int year,
        int mileage,
        FuelType fuelType,
        Transmission transmission,
        int seats,
        VehicleClass vehicleClass,
        string color,
        Guid currentLocationId,
        IEnumerable<string>? photos,
        IEnumerable<string>? features,
        DateTime utcNow)
    {
        var mileageResult = UpdateMileage(mileage);
        if (mileageResult.IsFailure)
        {
            return mileageResult;
        }

        RegistrationNumber = NormalizeIdentifier(registrationNumber);
        CurrentLocationId = currentLocationId;
        SetDetails(make, model, year, fuelType, transmission, seats, vehicleClass, color, photos, features);
        RaiseDetailsChanged(isNew: false, utcNow);

        return Result.Success();
    }

    public Result UpdateMileage(int mileage)
    {
        if (mileage < Mileage)
        {
            return VehicleErrors.MileageDecreased(Mileage, mileage);
        }

        Mileage = mileage;
        return Result.Success();
    }

    // ---- State transitions: the vehicle only delegates, the state decides. ----

    /// <param name="localToday">The platform's local date (IClock): RCA / ITP validity is a calendar rule, not a UTC one.</param>
    public Result Reserve(DateTime utcNow, DateOnly localToday, string? reason = null) =>
        Transition(VehicleTransition.Reserve, state => state.Reserve(this, localToday), utcNow, reason);

    public Result CancelReservation(DateTime utcNow, string? reason = null) =>
        Transition(VehicleTransition.CancelReservation, state => state.CancelReservation(this), utcNow, reason);

    public Result StartRental(DateTime utcNow, string? reason = null) =>
        Transition(VehicleTransition.StartRental, state => state.StartRental(this), utcNow, reason);

    public Result Return(DateTime utcNow, string? reason = null) =>
        Transition(VehicleTransition.Return, state => state.Return(this), utcNow, reason);

    public Result CompleteInspection(DateTime utcNow, string? reason = null) =>
        Transition(VehicleTransition.CompleteInspection, state => state.CompleteInspection(this), utcNow, reason);

    public Result SendToService(DateTime utcNow, string? reason = null) =>
        Transition(VehicleTransition.SendToService, state => state.SendToService(this), utcNow, reason);

    public Result CompleteService(DateTime utcNow, string? reason = null) =>
        Transition(VehicleTransition.CompleteService, state => state.CompleteService(this), utcNow, reason);

    public Result ReportDamage(DateTime utcNow, string? reason = null) =>
        Transition(VehicleTransition.ReportDamage, state => state.ReportDamage(this), utcNow, reason);

    public Result Decommission(DateTime utcNow, string? reason = null) =>
        Transition(VehicleTransition.Decommission, state => state.Decommission(this), utcNow, reason);

    /// <summary>Applies a transition chosen at runtime (e.g. from the API). <paramref name="localToday"/>: the local date for the RCA / ITP check (defaults to the UTC date).</summary>
    public Result Apply(VehicleTransition transition, DateTime utcNow, string? reason = null, DateOnly? localToday = null) => transition switch
    {
        VehicleTransition.Reserve => Reserve(utcNow, localToday ?? DateOnly.FromDateTime(utcNow), reason),
        VehicleTransition.CancelReservation => CancelReservation(utcNow, reason),
        VehicleTransition.StartRental => StartRental(utcNow, reason),
        VehicleTransition.Return => Return(utcNow, reason),
        VehicleTransition.CompleteInspection => CompleteInspection(utcNow, reason),
        VehicleTransition.SendToService => SendToService(utcNow, reason),
        VehicleTransition.CompleteService => CompleteService(utcNow, reason),
        VehicleTransition.ReportDamage => ReportDamage(utcNow, reason),
        VehicleTransition.Decommission => Decommission(utcNow, reason),
        _ => throw new ArgumentOutOfRangeException(nameof(transition), transition, "Unknown transition.")
    };

    // ---- Documents ----

    public Result<VehicleDocument> AddDocument(
        VehicleDocumentType type,
        string number,
        DateOnly validFrom,
        DateOnly expiresOn,
        DateTime utcNow)
    {
        if (expiresOn <= validFrom)
        {
            return VehicleErrors.InvalidDocumentPeriod;
        }

        var document = new VehicleDocument(Id, type, number.Trim(), validFrom, expiresOn);
        _documents.Add(document);
        Raise(new VehicleDocumentAddedDomainEvent(Id, document.Id, type, expiresOn, utcNow));
        // Maintenance releases at once a car held for this expired document (outbox).
        Raise(new VehicleDocumentAddedIntegrationEvent(Id, PartnerId, type.ToString().ToUpperInvariant(), validFrom, expiresOn, utcNow));

        return document;
    }

    /// <summary>
    /// Returns the first mandatory document type (RCA, ITP) without a document valid on
    /// <paramref name="today"/> — missing, expired or not yet in force — or null if both are valid.
    /// </summary>
    public VehicleDocumentType? FirstMissingMandatoryDocument(DateOnly today) => InvalidMandatoryDocumentsDuring(today, today).Cast<VehicleDocumentType?>().FirstOrDefault();

    /// <summary>Mandatory documents (RCA, ITP) not valid on every day of [from, to] — a renewal may continue an expiring one.</summary>
    public IReadOnlyList<VehicleDocumentType> InvalidMandatoryDocumentsDuring(DateOnly from, DateOnly to) =>
        MandatoryDocuments
            .Where(type =>
            {
                for (var day = from; day <= to; day = day.AddDays(1))
                {
                    if (!_documents.Any(d => d.Type == type && d.IsValidOn(day)))
                    {
                        return true;
                    }
                }

                return false;
            })
            .ToList();

    private Result Transition(
        VehicleTransition transition,
        Func<VehicleState, Result<VehicleState>> apply,
        DateTime utcNow,
        string? reason)
    {
        var current = State;
        var next = apply(current);
        if (next.IsFailure)
        {
            return next;
        }

        Status = next.Value.Status;
        Raise(new VehicleStatusChangedDomainEvent(Id, PartnerId, current.Status, Status, transition, reason, utcNow));
        // Reporting (status history, vehicles in service): through the outbox.
        Raise(new VehicleStatusChangedIntegrationEvent(Id, PartnerId, current.Status.ToString(), Status.ToString(), reason, utcNow));

        return Result.Success();
    }

    /// <summary>Reporting: the vehicle's class, location and labels (through the outbox).</summary>
    private void RaiseDetailsChanged(bool isNew, DateTime utcNow) =>
        Raise(new VehicleDetailsChangedIntegrationEvent(Id, PartnerId, CurrentLocationId, Class, RegistrationNumber, Make, Model, isNew, utcNow));

    private void SetDetails(
        string make,
        string model,
        int year,
        FuelType fuelType,
        Transmission transmission,
        int seats,
        VehicleClass vehicleClass,
        string color,
        IEnumerable<string>? photos,
        IEnumerable<string>? features)
    {
        Make = make.Trim();
        Model = model.Trim();
        Year = year;
        FuelType = fuelType;
        Transmission = transmission;
        Seats = seats;
        Class = vehicleClass;
        Color = color.Trim();
        _photos = photos?.Select(p => p.Trim()).Where(p => p.Length > 0).Distinct().ToList() ?? [];
        _features = features?.Select(f => f.Trim()).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? [];
    }

    /// <summary>Adds an uploaded photo (its public URL); at most <paramref name="max"/> photos per vehicle.</summary>
    public Result AddPhoto(string url, int max, DateTime utcNow)
    {
        if (_photos.Count >= max) return VehicleErrors.TooManyPhotos(max);
        if (_photos.Contains(url)) return Result.Success();
        _photos.Add(url);
        RaiseDetailsChanged(isNew: false, utcNow);
        return Result.Success();
    }

    /// <summary>Removes a photo by URL; false when the vehicle did not have it.</summary>
    public bool RemovePhoto(string url, DateTime utcNow)
    {
        if (!_photos.Remove(url)) return false;
        RaiseDetailsChanged(isNew: false, utcNow);
        return true;
    }

    public static string NormalizeIdentifier(string value) => value.Trim().Replace(" ", string.Empty).ToUpperInvariant();
}
