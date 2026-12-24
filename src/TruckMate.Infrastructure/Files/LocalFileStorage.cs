using System.IO;
using TruckMate.Application.Abstractions.Files;

namespace TruckMate.Infrastructure.Files;

public sealed class LocalFileStorage : IFileStorage
{
    public async Task SaveFileAsync(string path, byte[] content, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("File path is required.", nameof(path));

        ArgumentNullException.ThrowIfNull(content);

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllBytesAsync(path, content, cancellationToken);
    }

    public async Task SaveFileAtomicallyAsync(string path, byte[] content, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("File path is required.", nameof(path));

        ArgumentNullException.ThrowIfNull(content);

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(tempPath, content, cancellationToken);

        try
        {
            if (File.Exists(path))
                File.Delete(path);

            File.Move(tempPath, path);
        }
        catch
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);

            throw;
        }
    }

    public Task MoveFileAsync(
        string sourcePath,
        string destinationPath,
        bool overwrite = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("Source file path is required.", nameof(sourcePath));

        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("Destination file path is required.", nameof(destinationPath));

        cancellationToken.ThrowIfCancellationRequested();

        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.Move(sourcePath, destinationPath, overwrite);
        return Task.CompletedTask;
    }

    public Task DeleteIfExistsAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Task.CompletedTask;

        cancellationToken.ThrowIfCancellationRequested();

        if (File.Exists(path))
            File.Delete(path);

        return Task.CompletedTask;
    }

    public async Task<byte[]> ReadFileAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("File path is required.", nameof(path));

        if (!File.Exists(path))
            throw new FileNotFoundException("File not found.", path);

        return await File.ReadAllBytesAsync(path, cancellationToken);
    }

    public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Task.FromResult(false);

        return Task.FromResult(File.Exists(path));
    }
}


//using TruckMate.Application.Abstractions.Files;

//namespace TruckMate.Infrastructure.Files;

//public sealed class LocalFileStorage : IFileStorage
//{
//    public async Task SaveFileAsync(string path, byte[] content, CancellationToken cancellationToken = default)
//    {
//        if (string.IsNullOrWhiteSpace(path))
//            throw new ArgumentException("File path is required.", nameof(path));

//        ArgumentNullException.ThrowIfNull(content);

//        var directory = Path.GetDirectoryName(path);
//        if (!string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
//        {
//            Directory.CreateDirectory(directory);
//        }

//        await File.WriteAllBytesAsync(path, content, cancellationToken);
//    }
//}
