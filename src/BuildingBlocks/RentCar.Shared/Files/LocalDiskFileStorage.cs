using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace RentCar.Shared.Files;

/// <summary>Bound from <c>FileStorage</c>.</summary>
public sealed class FileStorageOptions
{
    public const string SectionName = "FileStorage";

    /// <summary>Root folder; a relative path is resolved against the application's content root.</summary>
    public string RootPath { get; set; } = "App_Data/files";
}

/// <summary>
/// <see cref="IFileStorage"/> on the local disk: {root}/{folder}/{yyyy}/{MM}/{guid}-{name}. Keys cannot leave the root
/// (path traversal is rejected). Not shared between application instances — use S3 / MinIO for that.
/// </summary>
internal sealed partial class LocalDiskFileStorage : IFileStorage
{
    private readonly string _root;
    private readonly TimeProvider _timeProvider;

    public LocalDiskFileStorage(IOptions<FileStorageOptions> options, IHostEnvironment environment, TimeProvider timeProvider)
        : this(Path.IsPathRooted(options.Value.RootPath) ? options.Value.RootPath : Path.Combine(environment.ContentRootPath, options.Value.RootPath), timeProvider)
    {
    }

    internal LocalDiskFileStorage(string root, TimeProvider timeProvider)
    {
        _root = Path.GetFullPath(root);
        _timeProvider = timeProvider;
    }

    public async Task<StoredFile> SaveAsync(string folder, string fileName, string contentType, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default)
    {
        if (!FolderPattern().IsMatch(folder))
        {
            throw new ArgumentException("Invalid storage folder.", nameof(folder));
        }

        var now = _timeProvider.GetUtcNow();
        var safeName = UnsafeChars().Replace(Path.GetFileName(fileName), "_");
        var key = $"{folder}/{now:yyyy}/{now:MM}/{Guid.CreateVersion7():N}-{safeName}";
        var path = Resolve(key);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, content.ToArray(), cancellationToken);

        return new StoredFile(key, contentType, content.Length, Convert.ToHexStringLower(SHA256.HashData(content.Span)));
    }

    public async Task<byte[]?> ReadAsync(string key, CancellationToken cancellationToken = default)
    {
        var path = Resolve(key);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, cancellationToken) : null;
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        var path = Resolve(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string Resolve(string key)
    {
        var path = Path.GetFullPath(Path.Combine(_root, key));
        if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The key points outside the storage root.", nameof(key));
        }

        return path;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_-]+(/[A-Za-z0-9_-]+)*$")]
    private static partial Regex FolderPattern();

    [GeneratedRegex(@"[^A-Za-z0-9._-]")]
    private static partial Regex UnsafeChars();
}
