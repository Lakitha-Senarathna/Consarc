namespace TruckMate.Application.Abstractions.Anpr;

/// <summary>
/// The ANPR settings file cannot be written under a secure access policy (for example the configured Windows security group
/// cannot be resolved). The message is friendly and safe to show. Nothing was written and no access was widened.
/// </summary>
public sealed class AnprSettingsAccessException : Exception
{
    public AnprSettingsAccessException(string message) : base(message)
    {
    }
}
