using RentCar.Modules.Inspections.Domain;
using RentCar.Modules.Inspections.Domain.Tree;
using RentCar.Shared.Results;

namespace RentCar.Modules.Inspections.Application;

/// <summary>Bound from <c>Inspections</c>.</summary>
public sealed class InspectionsOptions
{
    public const string SectionName = "Inspections";

    /// <summary>A new damage at least this severe (1–5) takes the vehicle out of service (Fleet: Damaged).</summary>
    public int SevereDamageSeverity { get; set; } = 4;

    public int MaxPhotoKb { get; set; } = 2048;

    public int MaxPhotosPerDamage { get; set; } = 6;
}

public sealed record InspectionFilter(Guid? PartnerId = null, Guid? BookingId = null, Guid? VehicleId = null, InspectionKind? Kind = null, InspectionStatus? Status = null, Guid? CustomerId = null,
    Guid? InspectorId = null)
{
    /// <summary>The filter's conditions (shared by the EF repository and the in-memory one of the tests).</summary>
    public IQueryable<Inspection> Apply(IQueryable<Inspection> query)
    {
        if (PartnerId is { } partnerId) query = query.Where(i => i.PartnerId == partnerId);
        if (BookingId is { } bookingId) query = query.Where(i => i.BookingId == bookingId);
        if (VehicleId is { } vehicleId) query = query.Where(i => i.VehicleId == vehicleId);
        if (Kind is { } kind) query = query.Where(i => i.Kind == kind);
        if (Status is { } status) query = query.Where(i => i.Status == status);
        if (CustomerId is { } customerId) query = query.Where(i => i.CustomerId == customerId);
        if (InspectorId is { } inspectorId) query = query.Where(i => i.InspectorId == inspectorId);
        return query;
    }
}

public sealed record DamageCaseFilter(Guid? PartnerId = null, Guid? BookingId = null, DamageCaseStatus? Status = null);

public interface IInspectionsRepository
{
    Task<Inspection?> GetAsync(Guid inspectionId, CancellationToken cancellationToken = default);

    /// <summary>The booking's inspection of this kind (at most one per kind).</summary>
    Task<Inspection?> GetForBookingAsync(Guid bookingId, InspectionKind kind, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Inspection>> ListAsync(InspectionFilter filter, CancellationToken cancellationToken = default);

    void Add(Inspection inspection);

    Task<DamageCase?> GetCaseAsync(Guid caseId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DamageCase>> ListCasesAsync(DamageCaseFilter filter, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DamageCase>> ListCasesForInspectionAsync(Guid inspectionId, CancellationToken cancellationToken = default);

    void Add(DamageCase damageCase);

    Task<DamageRateCard?> GetRateCardAsync(Guid partnerId, CancellationToken cancellationToken = default);

    void Add(DamageRateCard rateCard);

    /// <summary>Commits. Unique-key and concurrency violations come back as Conflict failures.</summary>
    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Inspection report → PDF.</summary>
public interface IInspectionPdfRenderer
{
    byte[] Render(InspectionPdfModel model);
}

/// <param name="Report">Tree data collected by <see cref="InspectionReportVisitor"/>.</param>
/// <param name="ConfirmationImage">The client's drawn signature, when it confirmed that way.</param>
public sealed record InspectionPdfModel(
    Inspection Inspection,
    InspectionReportModel Report,
    IReadOnlyList<DamageCase> Cases,
    string CompanyName,
    string VehicleDescription,
    byte[]? ConfirmationImage,
    TimeZoneInfo TimeZone);

/// <summary>The company's rate card, or the default one.</summary>
public sealed class DamageRateCardProvider(IInspectionsRepository repository)
{
    public async Task<(DamageRateCard Card, bool IsDefault)> GetAsync(Guid partnerId, CancellationToken cancellationToken = default) =>
        await repository.GetRateCardAsync(partnerId, cancellationToken) is { } own ? (own, false) : (DamageRateCard.CreateDefault(partnerId), true);
}

internal static class ImageDecoding
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];

    /// <summary>Base64 (optionally a data URL) → bytes of a PNG or JPEG photo, with its content type.</summary>
    public static Result<(byte[] Bytes, string ContentType, string Extension)> DecodePhoto(string base64, int maxKb)
    {
        var payload = base64.Trim();
        var comma = payload.IndexOf(',');
        if (payload.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0)
        {
            payload = payload[(comma + 1)..];
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(payload);
        }
        catch (FormatException)
        {
            return InspectionErrors.InvalidPhoto("The photo is not valid base64.");
        }

        if (bytes.Length > maxKb * 1024) return InspectionErrors.InvalidPhoto($"The photo is larger than {maxKb} KB.");
        if (bytes.AsSpan().StartsWith(Png)) return (bytes, "image/png", "png");
        if (bytes.AsSpan().StartsWith(Jpeg)) return (bytes, "image/jpeg", "jpg");
        return InspectionErrors.InvalidPhoto("Only JPEG and PNG photos are accepted.");
    }
}
