namespace TruckMate.Application.Abstractions.Files;

public interface IFileStorage
{
    Task SaveFileAsync(string path, byte[] content, CancellationToken cancellationToken = default);
    Task SaveFileAtomicallyAsync(string path, byte[] content, CancellationToken cancellationToken = default);
    Task MoveFileAsync(string sourcePath, string destinationPath, bool overwrite = false, CancellationToken cancellationToken = default);
    Task DeleteIfExistsAsync(string path, CancellationToken cancellationToken = default);
    Task<byte[]> ReadFileAsync(string path, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default);
}


//public interface IFileStorage
//{
//    Task SaveFileAsync(string path, byte[] content, CancellationToken cancellationToken = default);
//}
