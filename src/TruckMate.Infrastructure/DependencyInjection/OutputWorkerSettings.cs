using Microsoft.Extensions.Configuration;

namespace TruckMate.Infrastructure.DependencyInjection;

/// <summary>
/// Deployment switch for the ticket-print and PDF-generation background workers.
/// Those jobs are claimed with a plain read-then-update (no atomic claim), so when several stations share one database
/// exactly ONE designated station may run them: <c>Workers:OutputJobsEnabled = true</c> there and <c>false</c> on every
/// other station. The setting controls BOTH workers together. When the key is absent the single-PC behaviour is kept
/// (workers on). The ERP outbox worker has its own RowVersion claim and is not affected.
/// </summary>
public static class OutputWorkerSettings
{
    public const string ConfigurationKey = "Workers:OutputJobsEnabled";

    public static bool IsEnabled(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return !string.Equals(configuration[ConfigurationKey], "false", StringComparison.OrdinalIgnoreCase);
    }

    public static string Describe(IConfiguration configuration) =>
        IsEnabled(configuration)
            ? "OutputJobsEnabled=true: this station RUNS the ticket-print and PDF workers (designated output station)."
            : "OutputJobsEnabled=false: this station does NOT run the ticket-print and PDF workers (jobs are processed by the designated output station).";
}
