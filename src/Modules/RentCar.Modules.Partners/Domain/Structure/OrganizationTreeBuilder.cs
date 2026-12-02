using RentCar.Modules.Partners.Domain.Partners;
using RentCar.Shared.Contracts;

namespace RentCar.Modules.Partners.Domain.Structure;

/// <summary>Builds the Company → Locations → Vehicles tree.</summary>
public static class OrganizationTreeBuilder
{
    public static readonly Guid UnassignedLocationId = Guid.Empty;

    /// <param name="partner">The company with its locations.</param>
    /// <param name="vehicles">Vehicles of the company, as exposed by Fleet.</param>
    public static PartnerNode Build(Partner partner, IEnumerable<FleetVehicleInfo> vehicles)
    {
        var root = new PartnerNode(partner.Id, partner.Name);

        var locationNodes = partner.Locations
            .OrderBy(l => l.Name)
            .ToDictionary(l => l.Id, l => new LocationNode(l.Id, $"{l.Name} ({l.City})"));

        foreach (var node in locationNodes.Values)
        {
            root.Add(node);
        }

        LocationNode? unassigned = null;
        foreach (var vehicle in vehicles.Where(v => v.PartnerId == partner.Id).OrderBy(v => v.RegistrationNumber))
        {
            var leaf = new VehicleNode(
                vehicle.VehicleId,
                $"{vehicle.Make} {vehicle.Model} {vehicle.RegistrationNumber}",
                vehicle.Seats,
                vehicle.IsAvailable);

            if (locationNodes.TryGetValue(vehicle.LocationId, out var locationNode))
            {
                locationNode.Add(leaf);
            }
            else
            {
                // A vehicle pointing to a location that no longer exists is still counted.
                if (unassigned is null)
                {
                    unassigned = new LocationNode(UnassignedLocationId, "Unassigned");
                    root.Add(unassigned);
                }

                unassigned.Add(leaf);
            }
        }

        return root;
    }
}
