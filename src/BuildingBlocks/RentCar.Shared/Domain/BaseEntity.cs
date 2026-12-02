namespace RentCar.Shared.Domain;

/// <summary>
/// Base class for all entities. Ids are generated client-side (UUID v7, index friendly).
/// CreatedAt / UpdatedAt are stamped by <see cref="Infrastructure.ModuleDbContext"/> on save.
/// </summary>
public abstract class BaseEntity
{
    protected BaseEntity()
        : this(Guid.CreateVersion7())
    {
    }

    protected BaseEntity(Guid id)
    {
        Id = id;
    }

    public Guid Id { get; private init; }

    public DateTime CreatedAt { get; private set; }

    public DateTime? UpdatedAt { get; private set; }
}
