public interface IMachineIdentifierProvider
{
    Task<string> GetMachineUuidAsync();
}