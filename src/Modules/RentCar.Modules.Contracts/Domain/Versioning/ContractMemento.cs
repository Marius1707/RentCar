using RentCar.Shared.Domain;
using RentCar.Shared.Results;

namespace RentCar.Modules.Contracts.Domain.Versioning;

/// <summary>
/// MEMENTO (spec §12, reserve pattern). Immutable snapshot of one version of a contract — terms, content hash,
/// why it was replaced and when. Only the originator (<see cref="RentalContract.CreateMemento"/>) creates it; nothing
/// can change it afterwards (no setters, no mutating methods; <see cref="ContractTerms"/> is an immutable record).
/// </summary>
public sealed class ContractMemento : BaseEntity
{
    private ContractMemento()
    {
        // EF Core
    }

    internal ContractMemento(Guid contractId, int version, ContractTerms terms, string contentHash, string reason, DateTime savedAt)
    {
        ContractId = contractId;
        Version = version;
        Terms = terms;
        ContentHash = contentHash;
        Reason = reason;
        SavedAt = savedAt;
    }

    public Guid ContractId { get; private set; }

    public int Version { get; private set; }

    public ContractTerms Terms { get; private set; } = null!;

    public string ContentHash { get; private set; } = null!;

    /// <summary>Why this version was replaced (e.g. "Prelungire până la …").</summary>
    public string Reason { get; private set; } = null!;

    public DateTime SavedAt { get; private set; }
}

/// <summary>
/// CARETAKER of the Memento pattern: keeps the snapshots of a contract in order and hands them out; it never
/// looks inside them to change anything. Every earlier version stays available (spec §6: all versions are kept).
/// </summary>
public sealed class ContractHistory
{
    private readonly List<ContractMemento> _mementos;
    private readonly List<ContractMemento> _added = [];

    public ContractHistory(Guid contractId, IEnumerable<ContractMemento> saved)
    {
        ContractId = contractId;
        _mementos = saved.Where(m => m.ContractId == contractId).OrderBy(m => m.Version).ToList();
    }

    public Guid ContractId { get; }

    /// <summary>All saved versions, oldest first (the current version is on the contract itself).</summary>
    public IReadOnlyList<ContractMemento> Versions => _mementos;

    /// <summary>Snapshots saved since the history was loaded (to be persisted).</summary>
    public IReadOnlyList<ContractMemento> Added => _added;

    public Result Save(ContractMemento memento)
    {
        if (memento.ContractId != ContractId) return ContractErrors.NotFound(memento.ContractId);
        if (_mementos.Count > 0 && memento.Version <= _mementos[^1].Version) return ContractErrors.HistoryOutOfOrder(memento.Version);

        _mementos.Add(memento);
        _added.Add(memento);
        return Result.Success();
    }

    public ContractMemento? Get(int version) => _mementos.FirstOrDefault(m => m.Version == version);
}
