using System.Security.Cryptography;
using System.Text.Json;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Anpr;
using TruckMate.Application.Common;

namespace TruckMate.Application.Features.Erp.GatePass;

/// <summary>
/// Asks the ERP for the Gate Pass of a vehicle, applies the local rules (right vehicle, ready to weigh, mapped IN/OUT, not
/// already weighed) and issues the single-use verification that First Weight requires. The network call never runs under a
/// database transaction and never on the UI thread (callers await it).
/// </summary>
public sealed class GatePassLookupService
{
    private readonly IGatePassSettingsRepository _settingsRepository;
    private readonly IGatePassApiClient _apiClient;
    private readonly ISecretProtector _secretProtector;
    private readonly IGatePassVerificationStore _verificationStore;
    private readonly IWeighTransactionRepository _transactionRepository;
    private readonly IUserContext _userContext;
    private readonly IDateTimeProvider _dateTimeProvider;

    public GatePassLookupService(
        IGatePassSettingsRepository settingsRepository,
        IGatePassApiClient apiClient,
        ISecretProtector secretProtector,
        IGatePassVerificationStore verificationStore,
        IWeighTransactionRepository transactionRepository,
        IUserContext userContext,
        IDateTimeProvider dateTimeProvider)
    {
        _settingsRepository = settingsRepository;
        _apiClient = apiClient;
        _secretProtector = secretProtector;
        _verificationStore = verificationStore;
        _transactionRepository = transactionRepository;
        _userContext = userContext;
        _dateTimeProvider = dateTimeProvider;
    }

    public Task<GatePassLookupOutcome> LookupAsync(string vehicleNumber, CancellationToken cancellationToken = default) =>
        RunLookupAsync(vehicleNumber, null, cancellationToken);

    /// <summary>The operator picked one record from a "needs selection" answer.</summary>
    public async Task<GatePassLookupOutcome> ChooseAsync(
        string vehicleNumber,
        GatePassCandidate chosen,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        if (!chosen.IsUsable)
            return Blocked(chosen.BlockingReason ?? "This Gate Pass cannot be used.");

        return await RunLookupAsync(vehicleNumber, chosen, cancellationToken);
    }

    private async Task<GatePassLookupOutcome> RunLookupAsync(
        string vehicleNumber,
        GatePassCandidate? chosen,
        CancellationToken cancellationToken)
    {
        var user = _userContext.GetCurrentUser();
        if (!user.IsAuthenticated || !AccessPolicy.IsOperationalUser(user))
            return Blocked(AccessPolicy.OperationalUserMessage);

        var vehicle = vehicleNumber?.Trim().ToUpperInvariant() ?? string.Empty;
        if (vehicle.Length == 0)
            return Blocked("Enter the vehicle number first.");

        var settings = await _settingsRepository.GetReadOnlyAsync(cancellationToken);
        var mode = GatePassSettingsService.DescribeMode(settings);
        if (!mode.IsEnabled)
        {
            return new GatePassLookupOutcome
            {
                Status = GatePassLookupStatus.NotRequired,
                Message = "ERP Gate Pass verification is not enabled."
            };
        }

        if (!mode.IsConfigured || settings is null)
        {
            return new GatePassLookupOutcome
            {
                Status = GatePassLookupStatus.NotConfigured,
                Message = (mode.ConfigurationProblem ?? "The ERP connection is not configured.") +
                          " First Weight cannot be saved until a Super Admin fixes it."
            };
        }

        string apiKey;
        GatePassConfiguration configuration;
        try
        {
            apiKey = _secretProtector.Unprotect(settings.EncryptedApiKey!);
            configuration = GatePassConfiguration.FromJson(settings.ConfigJson);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return new GatePassLookupOutcome
            {
                Status = GatePassLookupStatus.NotConfigured,
                Message = "The stored ERP key or configuration cannot be read on this PC. A Super Admin must enter it again."
            };
        }

        var fetch = await FetchCandidatesAsync(settings.BaseUrl!, apiKey, configuration, vehicle, chosen?.ErpRecordNumber, cancellationToken);
        if (fetch.Failure is not null)
            return fetch.Failure;

        var candidates = await ApplyLocalRulesAsync(fetch.Candidates, cancellationToken);

        if (chosen is not null)
        {
            // The operator's choice must still be one of the answers the ERP gives now, and still usable.
            var match = candidates.FirstOrDefault(x =>
                string.Equals(x.GatePassNumber, chosen.GatePassNumber, StringComparison.Ordinal) &&
                string.Equals(x.ErpRecordNumber ?? string.Empty, chosen.ErpRecordNumber ?? string.Empty, StringComparison.Ordinal));
            if (match is null)
                return Blocked("The selected Gate Pass is no longer offered by the ERP. Search again.");

            return match.IsUsable
                ? Verified(match, vehicle, settings.Version, user.UserId)
                : Blocked(match.BlockingReason!, new[] { match });
        }

        return Decide(candidates, vehicle, settings.Version, user.UserId);
    }

    private async Task<(IReadOnlyList<GatePassCandidate> Candidates, GatePassLookupOutcome? Failure)> FetchCandidatesAsync(
        string baseUrl,
        string apiKey,
        GatePassConfiguration configuration,
        string vehicle,
        string? recordSelection,
        CancellationToken cancellationToken)
    {
        var query = new List<(string, string)> { (configuration.LookupVehicleParameter, vehicle) };
        if (!string.IsNullOrWhiteSpace(recordSelection) && !string.IsNullOrWhiteSpace(configuration.RecordSelectionParameter))
            query.Add((configuration.RecordSelectionParameter, recordSelection));

        var response = await _apiClient.SendAsync(
            new GatePassHttpRequest
            {
                Method = configuration.Endpoints.Lookup.Method,
                Url = GatePassRequestBuilder.BuildUrl(baseUrl, configuration.Endpoints.Lookup, query.ToArray()),
                ApiKey = apiKey,
                TimeoutSeconds = configuration.TimeoutSeconds
            },
            cancellationToken);

        if (response.IsTransportFailure || response.StatusCode is 408 or 429 or >= 500)
            return (Array.Empty<GatePassCandidate>(), Unavailable(response));

        if (!TryParse(response.Body, out var document))
        {
            if (response.StatusCode == 404)
                return (Array.Empty<GatePassCandidate>(), NotFound(vehicle));

            return (Array.Empty<GatePassCandidate>(), response.IsSuccessStatus
                ? Blocked("The ERP answer could not be understood (it is not valid JSON).")
                : Blocked(DescribeHttpFailure(response, null)));
        }

        using (document)
        {
            var root = document.RootElement;
            var failed = !response.IsSuccessStatus || GatePassMappingEngine.BodyReportsFailure(root, configuration);
            if (failed)
            {
                var (code, message) = GatePassMappingEngine.ReadError(root, configuration);
                if (response.StatusCode == 404)
                    return (Array.Empty<GatePassCandidate>(), NotFound(vehicle, message));

                if (response.StatusCode == 409 && code is not null &&
                    configuration.Responses.BusyCodes.Contains(code, StringComparer.OrdinalIgnoreCase))
                {
                    return (Array.Empty<GatePassCandidate>(), new GatePassLookupOutcome
                    {
                        Status = GatePassLookupStatus.Unavailable,
                        Message = "The ERP is busy. Try the lookup again in a moment."
                    });
                }

                return (Array.Empty<GatePassCandidate>(), Blocked(DescribeHttpFailure(response, message)));
            }

            var candidates = GatePassMappingEngine.ReadCandidates(root, configuration, vehicle);
            return candidates.Count == 0
                ? (candidates, NotFound(vehicle))
                : (candidates, null);
        }
    }

    private async Task<IReadOnlyList<GatePassCandidate>> ApplyLocalRulesAsync(
        IReadOnlyList<GatePassCandidate> candidates,
        CancellationToken cancellationToken)
    {
        var result = new List<GatePassCandidate>(candidates.Count);
        foreach (var candidate in candidates)
        {
            if (!candidate.IsUsable)
            {
                result.Add(candidate);
                continue;
            }

            var used = await _transactionRepository.FindActiveTransactionNumberForGatePassAsync(
                candidate.GatePassNumber, candidate.ErpRecordNumber, cancellationToken);
            result.Add(used is null
                ? candidate
                : candidate.WithBlockingReason(
                    $"Gate Pass {candidate.GatePassNumber} already has weighing transaction {used}. A Gate Pass is weighed once."));
        }

        return result;
    }

    private GatePassLookupOutcome Decide(
        IReadOnlyList<GatePassCandidate> candidates,
        string vehicle,
        int configVersion,
        int userId)
    {
        var usable = candidates.Where(x => x.IsUsable).ToList();
        if (usable.Count == 0)
            return Blocked(candidates[0].BlockingReason ?? "No usable Gate Pass.", candidates);

        if (usable.Count == 1)
            return Verified(usable[0], vehicle, configVersion, userId, candidates);

        return new GatePassLookupOutcome
        {
            Status = GatePassLookupStatus.NeedsSelection,
            Message = $"The ERP has {usable.Count} Gate Pass records for {vehicle}. Choose the correct one.",
            Candidates = candidates
        };
    }

    private GatePassLookupOutcome Verified(
        GatePassCandidate candidate,
        string vehicle,
        int configVersion,
        int userId,
        IReadOnlyList<GatePassCandidate>? all = null)
    {
        var verification = new GatePassVerification
        {
            Id = Guid.NewGuid(),
            VehicleNumber = vehicle,
            GatePassNumber = candidate.GatePassNumber,
            DocumentKind = candidate.DocumentKind!,
            Direction = candidate.Direction!.Value,
            ErpFlow = candidate.ErpFlow,
            OperationCode = candidate.OperationCode,
            TransferNumber = candidate.TransferNumber,
            ErpRecordNumber = candidate.ErpRecordNumber,
            DriverName = candidate.DriverName,
            SupplierName = candidate.SupplierName,
            Material = candidate.Material,
            ConfigVersion = configVersion,
            VerifiedByUserId = userId,
            VerifiedAt = _dateTimeProvider.Now
        };
        _verificationStore.Register(verification);

        var warnings = candidate.Warnings.Count > 0 ? " " + string.Join(" ", candidate.Warnings) : string.Empty;
        return new GatePassLookupOutcome
        {
            Status = GatePassLookupStatus.Verified,
            Message = $"Gate Pass {candidate.GatePassNumber} verified for {vehicle}.{warnings}",
            Candidates = all ?? new[] { candidate },
            Verification = verification
        };
    }

    private static GatePassLookupOutcome Blocked(string message, IReadOnlyList<GatePassCandidate>? candidates = null) => new()
    {
        Status = GatePassLookupStatus.Blocked,
        Message = message,
        Candidates = candidates ?? Array.Empty<GatePassCandidate>()
    };

    private static GatePassLookupOutcome NotFound(string vehicle, string? erpMessage = null) => new()
    {
        Status = GatePassLookupStatus.NotFound,
        Message = $"No active Gate Pass was found for vehicle {vehicle}." +
                  (string.IsNullOrWhiteSpace(erpMessage) ? string.Empty : $" ERP: {erpMessage}") +
                  " First Weight cannot be saved without one."
    };

    private static GatePassLookupOutcome Unavailable(GatePassHttpResponse response) => new()
    {
        Status = GatePassLookupStatus.Unavailable,
        Message = response.IsTransportFailure
            ? "The ERP cannot be reached right now, so the Gate Pass cannot be verified. First Weight cannot be saved. Check the network and search again."
            : $"The ERP is not available (HTTP {response.StatusCode}). Search again in a moment; First Weight cannot be saved until the Gate Pass is verified."
    };

    private static string DescribeHttpFailure(GatePassHttpResponse response, string? erpMessage)
    {
        var prefix = response.StatusCode switch
        {
            401 or 403 => "The ERP rejected the API key; ask a Super Admin to check it.",
            _ => $"The ERP did not accept the lookup (HTTP {response.StatusCode})."
        };

        return string.IsNullOrWhiteSpace(erpMessage) ? prefix : $"{prefix} ERP: {erpMessage}";
    }

    private static bool TryParse(string? body, out JsonDocument document)
    {
        document = default!;
        if (string.IsNullOrWhiteSpace(body))
            return false;

        try
        {
            document = JsonDocument.Parse(body);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
