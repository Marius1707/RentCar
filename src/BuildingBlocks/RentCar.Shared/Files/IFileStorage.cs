namespace RentCar.Shared.Files;

/// <param name="Key">Opaque storage key (e.g. "contracts/signatures/2026/11/…png"); keep it to read the file back.</param>
/// <param name="Sha256">Lower-case hex SHA-256 of the content.</param>
public sealed record StoredFile(string Key, string ContentType, long Length, string Sha256);

/// <summary>
/// Binary file storage (signatures, document and damage photos). The local-disk implementation is the default;
/// an S3 / MinIO implementation replaces it with one DI registration.
/// </summary>
public interface IFileStorage
{
    /// <param name="folder">Logical folder: letters, digits, '-' and '_' separated by '/'.</param>
    Task<StoredFile> SaveAsync(string folder, string fileName, string contentType, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default);

    /// <summary>The content, or null when the key does not exist.</summary>
    Task<byte[]?> ReadAsync(string key, CancellationToken cancellationToken = default);

    Task DeleteAsync(string key, CancellationToken cancellationToken = default);
}
