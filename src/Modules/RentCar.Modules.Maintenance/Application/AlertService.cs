using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentCar.Modules.Maintenance.Application.Mediation;
using RentCar.Modules.Maintenance.Domain;
using RentCar.Shared.Results;
using RentCar.Shared.Time;

namespace RentCar.Modules.Maintenance.Application;

public sealed record AlertRunResult(int ServiceAlerts, int DocumentAlerts, int VehiclesBlocked, int VehiclesReleased, IReadOnlyList<string> Messages);

/// <summary>
/// The daily job (spec §8, §9): services due soon / overdue, and RCA / CASCO / ITP / vignette expiring in 30 / 7 / 1 days
/// or expired, become alerts — each level once. An alert publishes <see cref="MaintenanceAlertIntegrationEvent"/>
/// (outbox); the Notifications observers decide who is told (admins, the company, its mechanics). A vehicle with
/// expired RCA or ITP is taken out of service through the mediator (bookings reassigned); it comes back as soon as the
/// document is renewed (<see cref="VehicleDocumentAddedHandler"/>), or at the next run.
/// </summary>
public sealed class AlertService(
    IMaintenanceRepository repository,
    PlanService plans,
    IMaintenanceMediator mediator,
    IFleetDirectory fleet,
    IClock clock,
    IOptions<MaintenanceOptions> options,
    ILogger<AlertService> logger)
{
    public async Task<Result<AlertRunResult>> RunAsync(CancellationToken cancellationToken = default)
    {
        var today = clock.Today;
        var messages = new List<string>();
        var serviceAlerts = 0;
        var documentAlerts = 0;
        var vehicles = (await fleet.ListAllVehiclesAsync(cancellationToken)).ToDictionary(v => v.VehicleId);

        // 1. Planned services due soon / overdue
        foreach (var vehicle in vehicles.Values)
        {
            foreach (var due in (await plans.ComputeDuesAsync(vehicle, cancellationToken)).Where(d => d.Status != DueStatus.Ok))
            {
                var key = $"{due.TaskCode}:{due.DueAtKm}:{due.DueOn:yyyy-MM-dd}";
                var text = $"{Describe(vehicle)}: {due.TaskName} {(due.Status == DueStatus.Overdue ? "DEPĂȘITĂ" : "scadentă în curând")} " +
                           $"({Remaining(due)}, declanșat de {due.TriggeredBy}).";
                var data = new Dictionary<string, string>
                {
                    ["Vehicle"] = $"{vehicle.Make} {vehicle.Model}",
                    ["RegistrationNumber"] = vehicle.RegistrationNumber,
                    ["Mileage"] = vehicle.Mileage.ToString(CultureInfo.InvariantCulture),
                    ["Task"] = due.TaskName,
                    ["Status"] = due.Status.ToString(),
                    ["KmLeft"] = due.KmLeft?.ToString(CultureInfo.InvariantCulture) ?? "-",
                    ["DaysLeft"] = due.DaysLeft?.ToString(CultureInfo.InvariantCulture) ?? "-",
                    ["DueOn"] = due.DueOn?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? "-",
                    ["DueAtKm"] = due.DueAtKm?.ToString(CultureInfo.InvariantCulture) ?? "-",
                    ["TriggeredBy"] = due.TriggeredBy ?? "-"
                };
                if (await RaiseOnceAsync(AlertKind.ServiceDue, vehicle.PartnerId, vehicle.VehicleId, key, due.Status.ToString(), text,
                        isCritical: due.Status == DueStatus.Overdue, data, cancellationToken))
                {
                    serviceAlerts++;
                    messages.Add(text);
                }
            }
        }

        // 2. Documents expiring in 30 / 7 / 1 days or expired
        var horizon = options.Value.DocumentAlertDays.DefaultIfEmpty(30).Max();
        var expiring = await fleet.ListDocumentsExpiringAsync(today.AddDays(horizon), cancellationToken);
        foreach (var doc in expiring)
        {
            var daysLeft = doc.ExpiresOn.DayNumber - today.DayNumber;
            var level = daysLeft < 0 ? "expired" : options.Value.DocumentAlertDays.Where(d => daysLeft <= d).DefaultIfEmpty(horizon).Min().ToString(CultureInfo.InvariantCulture);
            var text = daysLeft < 0
                ? $"{doc.RegistrationNumber}: {doc.Type} {doc.Number} a EXPIRAT la {doc.ExpiresOn:dd.MM.yyyy}{(doc.IsMandatory ? " — vehiculul nu mai poate fi închiriat" : string.Empty)}."
                : $"{doc.RegistrationNumber}: {doc.Type} {doc.Number} expiră la {doc.ExpiresOn:dd.MM.yyyy} (în {daysLeft} zile).";
            var data = new Dictionary<string, string>
            {
                ["RegistrationNumber"] = doc.RegistrationNumber,
                ["DocumentType"] = doc.Type,
                ["DocumentNumber"] = doc.Number,
                ["ExpiresOn"] = doc.ExpiresOn.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
                ["DaysLeft"] = Math.Max(daysLeft, 0).ToString(CultureInfo.InvariantCulture),
                ["Expired"] = daysLeft < 0 ? "true" : "false",
                ["Mandatory"] = doc.IsMandatory ? "true" : "false"
            };
            if (await RaiseOnceAsync(AlertKind.DocumentExpiry, doc.PartnerId, doc.VehicleId, $"{doc.Type}:{doc.ExpiresOn:yyyy-MM-dd}", level, text,
                    isCritical: daysLeft <= 1, data, cancellationToken))
            {
                documentAlerts++;
                messages.Add(text);
            }
        }

        // 3. Expired RCA / ITP → out of service (once per vehicle) ...
        var openHolds = await repository.ListOpenHoldsAsync(null, cancellationToken);
        var blocked = 0;
        foreach (var group in expiring.Where(d => d.IsMandatory && d.ExpiresOn < today).GroupBy(d => d.VehicleId))
        {
            if (openHolds.Any(h => h.VehicleId == group.Key && h.Reason == HoldReason.ExpiredDocuments)) continue;

            var outcome = await mediator.VehicleEnteringServiceAsync(new ServiceEntry(
                group.Key, group.First().PartnerId, HoldReason.ExpiredDocuments, null,
                $"Documente expirate: {string.Join(", ", group.Select(d => d.Type))}", clock.UtcNow, clock.UtcNow.AddDays(options.Value.ExpiredDocumentsHoldDays)),
                cancellationToken);
            blocked++;
            messages.Add($"{group.First().RegistrationNumber}: indisponibil până la reînnoire; {outcome.Bookings.Count(b => b.Moved)}/{outcome.Bookings.Count} rezervări reasignate.");
        }

        // ... and back when renewed.
        var released = 0;
        foreach (var hold in openHolds.Where(h => h.Reason == HoldReason.ExpiredDocuments))
        {
            if ((await fleet.GetInvalidMandatoryDocumentsAsync(hold.VehicleId, today, today, cancellationToken)).Count > 0) continue;

            await mediator.VehicleLeavingServiceAsync(new ServiceExit(hold.VehicleId, HoldReason.ExpiredDocuments, null, "Documente reînnoite"), cancellationToken);
            released++;
            messages.Add($"{(vehicles.TryGetValue(hold.VehicleId, out var v) ? v.RegistrationNumber : hold.VehicleId.ToString())}: documente reînnoite, vehiculul revine.");
        }

        var saved = await repository.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure) return saved.Error;

        logger.LogInformation("Maintenance alerts: {Service} service, {Documents} document alert(s); {Blocked} blocked, {Released} released",
            serviceAlerts, documentAlerts, blocked, released);
        return new AlertRunResult(serviceAlerts, documentAlerts, blocked, released, messages);
    }

    /// <summary>Records the alert once per level; recording it publishes the event (outbox, same transaction).</summary>
    private async Task<bool> RaiseOnceAsync(AlertKind kind, Guid partnerId, Guid vehicleId, string key, string level, string text, bool isCritical,
        IReadOnlyDictionary<string, string> data, CancellationToken cancellationToken)
    {
        if (await repository.AlertSentAsync(kind, vehicleId, key, level, cancellationToken)) return false;

        repository.Add(new MaintenanceAlert(kind, partnerId, vehicleId, key, level, text, isCritical, data, clock.UtcNow));
        return true;
    }

    private static string Describe(FleetVehicleInfo v) => $"{v.Make} {v.Model} ({v.RegistrationNumber}, {v.Mileage} km)";

    private static string Remaining(ServiceDue due)
    {
        var parts = new List<string>();
        if (due.KmLeft is { } km) parts.Add(km <= 0 ? $"depășit cu {-km} km" : $"{km} km rămași");
        if (due.DaysLeft is { } days) parts.Add(days <= 0 ? $"depășit cu {-days} zile" : $"{days} zile rămase");
        return string.Join(", ", parts);
    }
}

public sealed record WorkOrderCostLine(Guid WorkOrderId, string Number, WorkOrderKind Kind, string Title, DateTime ClosedAt, decimal PartsCost, decimal LaborCost, decimal TotalCost);

/// <param name="CostToRevenuePercent">Maintenance cost / collected revenue × 100; null without revenue.</param>
/// <param name="ConsiderSelling">The share is above <c>Maintenance:CostToRevenueWarningPercent</c>.</param>
public sealed record VehicleCostReport(
    Guid VehicleId,
    DateTime FromUtc,
    DateTime ToUtc,
    IReadOnlyList<WorkOrderCostLine> WorkOrders,
    IReadOnlyDictionary<WorkOrderKind, decimal> CostByKind,
    decimal MaintenanceCost,
    decimal Revenue,
    int CompletedBookings,
    decimal? CostToRevenuePercent,
    bool ConsiderSelling,
    string Currency);

/// <summary>Cost history of a vehicle and the "maintenance cost / revenue" indicator (revenue from Payments, through Shared).</summary>
public sealed class CostService(
    IMaintenanceRepository repository,
    IBookingDirectory bookings,
    IRevenueDirectory revenue,
    IClock clock,
    IOptions<MaintenanceOptions> options)
{
    public async Task<VehicleCostReport> GetAsync(Guid vehicleId, DateTime? fromUtc, DateTime? toUtc, CancellationToken cancellationToken = default)
    {
        var to = toUtc ?? clock.UtcNow;
        var from = fromUtc ?? to.AddYears(-1);

        var orders = await repository.ListClosedWorkOrdersAsync(vehicleId, from, to, cancellationToken);
        var rentals = await bookings.ListCompletedBookingsOfVehicleAsync(vehicleId, from, to, cancellationToken);
        var income = await revenue.GetCollectedRevenueAsync(rentals.Select(b => b.BookingId).ToList(), cancellationToken);

        var cost = orders.Sum(o => o.TotalCost);
        decimal? ratio = income > 0 ? Math.Round(cost / income * 100m, 1, MidpointRounding.AwayFromZero) : null;

        return new VehicleCostReport(
            vehicleId, from, to,
            orders.OrderByDescending(o => o.ClosedAt).Select(o => new WorkOrderCostLine(o.Id, o.Number, o.Kind, o.Title, o.ClosedAt!.Value, o.PartsCost, o.LaborCost, o.TotalCost)).ToList(),
            orders.GroupBy(o => o.Kind).ToDictionary(g => g.Key, g => g.Sum(o => o.TotalCost)),
            cost, income, rentals.Count, ratio,
            ratio >= options.Value.CostToRevenueWarningPercent || (income == 0 && cost > 0),
            options.Value.Currency);
    }
}

/// <summary>External workshops of a company.</summary>
public sealed class WorkshopService(IMaintenanceRepository repository)
{
    public async Task<Result<Workshop>> SaveAsync(Guid partnerId, Guid? workshopId, WorkshopRequest request, CancellationToken cancellationToken = default)
    {
        Workshop? workshop;
        if (workshopId is { } id)
        {
            workshop = await repository.GetWorkshopAsync(id, cancellationToken);
            if (workshop is null || workshop.PartnerId != partnerId) return MaintenanceErrors.WorkshopNotFound(id);
        }
        else
        {
            workshop = Workshop.Create(partnerId);
            repository.Add(workshop);
        }

        workshop.Update(request.Name, request.ContactPerson, request.Phone, request.Email, request.Address, request.HourlyRate, request.Specialties, request.IsActive);
        var saved = await repository.SaveChangesAsync(cancellationToken);
        return saved.IsFailure ? saved.Error : workshop;
    }
}
