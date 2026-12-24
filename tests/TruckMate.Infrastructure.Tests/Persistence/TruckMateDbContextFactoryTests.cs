using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using TruckMate.Infrastructure.Persistence;

namespace TruckMate.Infrastructure.Tests.Persistence;

public sealed class TruckMateDbContextFactoryTests
{
    private static readonly object EnvironmentLock = new();

    [Fact]
    public void CreateDbContext_UsesExplicitEnvironmentConnectionString()
    {
        lock (EnvironmentLock)
        {
            const string variable = "TRUCKMATE_CONNECTION_STRING";
            const string expected =
                "Server=(localdb)\\MSSQLLocalDB;Database=TruckMate_QA_DesignTime;Trusted_Connection=True;TrustServerCertificate=True";
            var original = Environment.GetEnvironmentVariable(variable);

            try
            {
                Environment.SetEnvironmentVariable(variable, expected);

                using var context = new TruckMateDbContextFactory().CreateDbContext([]);

                context.Database.GetConnectionString().Should().Be(expected);
                context.Database.GetConnectionString().Should().NotContain("RIOCOCODb");
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable, original);
            }
        }
    }
}
