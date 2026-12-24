namespace TruckMate.Presentation.Wpf.Common;

public interface IAsyncInitializable
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
}
