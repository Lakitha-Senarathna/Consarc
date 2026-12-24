using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using System.Text.Json;

namespace TruckMate.Infrastructure.Persistence;

public sealed class TruckMateDbContextFactory : IDesignTimeDbContextFactory<TruckMateDbContext>
{
    public TruckMateDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<TruckMateDbContext>();

        var connectionString = ResolveConnectionString();

        optionsBuilder.UseSqlServer(connectionString, sql =>
        {
            sql.MigrationsAssembly(typeof(TruckMateDbContext).Assembly.FullName);
            sql.EnableRetryOnFailure(5);
        });

        return new TruckMateDbContext(optionsBuilder.Options);
    }

    private static string ResolveConnectionString()
    {
        var environmentValue = Environment.GetEnvironmentVariable("TRUCKMATE_CONNECTION_STRING");
        if (!string.IsNullOrWhiteSpace(environmentValue))
            return environmentValue.Trim();

        var workingDirectory = Directory.GetCurrentDirectory();
        var candidates = new[]
        {
            Path.Combine(workingDirectory, "appsettings.json"),
            Path.Combine(workingDirectory, "src", "TruckMate.Presentation.Wpf", "appsettings.json"),
            Path.GetFullPath(Path.Combine(
                workingDirectory,
                "..",
                "TruckMate.Presentation.Wpf",
                "appsettings.json"))
        };

        foreach (var path in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path))
                continue;

            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);

            if (document.RootElement.TryGetProperty("ConnectionStrings", out var connectionStrings) &&
                connectionStrings.TryGetProperty("DefaultConnection", out var defaultConnection))
            {
                var value = defaultConnection.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                    return value;
            }
        }

        throw new InvalidOperationException(
            "TruckMate design-time connection string was not found. Set TRUCKMATE_CONNECTION_STRING " +
            "or run EF tooling from the repository/src directory containing Presentation appsettings.json.");
    }
}
