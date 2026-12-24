using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Erp;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

public sealed class SuperAdminErpIntegrationViewModel : ViewModelBase
{
    private readonly ErpConfigurationService _erpService;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;

    private int? _profileId;
    private string _profileName = "Default ERP Profile";
    private bool _isEnabled;
    private bool _isActive = true;
    private bool _hasApiKey;
    private string _plainApiKey = string.Empty;
    private bool _clearApiKey;
    private bool _hasOdooCredential;
    private string _plainOdooCredential = string.Empty;
    private bool _clearOdooCredential;
    private string _odooBaseUrl = string.Empty;
    private string _odooDatabase = string.Empty;
    private string _odooUsername = string.Empty;
    private ErpInboundProtocol _supplierInboundProtocol = ErpInboundProtocol.RestApi;
    private ErpInboundProtocol _materialInboundProtocol = ErpInboundProtocol.RestApi;
    private OdooInboundState _odooSupplier = OdooInboundState.CreateSupplier();
    private OdooInboundState _odooMaterial = OdooInboundState.CreateMaterial();
    private string _apiKeyHeaderName = "x-api-key";
    private string _contentType = "application/json";
    private int _requestTimeoutSeconds = 30;
    private int _workerPollingSeconds = 30;
    private int _processingRecoveryMinutes = 5;
    private int _maxRetryCount = 4;
    private int _retryDelay1Seconds = 60;
    private int _retryDelay2Seconds = 300;
    private int _retryDelay3Seconds = 900;
    private int _retryDelay4Seconds = 1800;
    private string _outboundDateTimeFormat = "yyyy-MM-dd HH:mm:ss";
    private string? _defaultMaterialType;
    private OptionalFieldBehavior _optionalFieldBehavior = OptionalFieldBehavior.Omit;

    private EndpointState _supplierGet = EndpointState.Create("GET");
    private EndpointState _materialGet = EndpointState.Create("GET");
    private EndpointState _transactionPost = EndpointState.Create("POST");

    private string _selectedGetPreviewEndpoint = "Supplier";
    private string _transactionPreviewId = string.Empty;
    private string _transactionPostTestPayloadJson = string.Empty;
    private string _previewText = string.Empty;
    private string _exportImportJson = string.Empty;
    private bool _isBusy;

    public SuperAdminErpIntegrationViewModel(
        ErpConfigurationService erpService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
    {
        _erpService = erpService;
        _dialogService = dialogService;
        _exceptionLogger = exceptionLogger;

        LoadCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy);
        TestSupplierGetCommand = new AsyncRelayCommand(() => TestConnectionAsync(ErpEndpointKind.SupplierGet), () => !IsBusy);
        TestMaterialGetCommand = new AsyncRelayCommand(() => TestConnectionAsync(ErpEndpointKind.MaterialGet), () => !IsBusy);
        TestOdooAuthenticationCommand = new AsyncRelayCommand(TestOdooAuthenticationAsync, () => !IsBusy);
        PreviewGetCommand = new AsyncRelayCommand(PreviewGetAsync, () => !IsBusy);
        PreviewSupplierDataCommand = new AsyncRelayCommand(() => PreviewGetAsync(ErpEndpointKind.SupplierGet), () => !IsBusy);
        PreviewMaterialDataCommand = new AsyncRelayCommand(() => PreviewGetAsync(ErpEndpointKind.MaterialGet), () => !IsBusy);
        PreviewPostPayloadCommand = new AsyncRelayCommand(PreviewPostPayloadAsync, () => !IsBusy);
        TestPostCommand = new AsyncRelayCommand(TestPostAsync, CanTestPost);
        ExportCommand = new AsyncRelayCommand(ExportAsync, () => !IsBusy);
        ImportCommand = new AsyncRelayCommand(ImportAsync, () => !IsBusy);

        foreach (var field in _erpService.GetOutboundFields())
            OutboundFields.Add(field);
    }

    public Array OptionalFieldBehaviors => Enum.GetValues(typeof(OptionalFieldBehavior));
    public IReadOnlyList<ErpInboundProtocolOption> InboundProtocols { get; } =
    [
        new(ErpInboundProtocol.RestApi, "REST API"),
        new(ErpInboundProtocol.OdooWebJsonRpc, "Odoo Web JSON-RPC")
    ];
    public ObservableCollection<ErpOutboundFieldDefinitionDto> OutboundFields { get; } = new();
    public string[] GetPreviewEndpoints { get; } = ["Supplier", "Material"];

    public int? ProfileId
    {
        get => _profileId;
        set => SetProperty(ref _profileId, value);
    }

    public string ProfileName
    {
        get => _profileName;
        set => SetProperty(ref _profileName, value);
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public bool HasApiKey
    {
        get => _hasApiKey;
        set
        {
            if (SetProperty(ref _hasApiKey, value))
                OnPropertyChanged(nameof(ApiKeyStatusText));
        }
    }

    public string PlainApiKey
    {
        get => _plainApiKey;
        set => SetProperty(ref _plainApiKey, value);
    }

    public bool ClearApiKey
    {
        get => _clearApiKey;
        set => SetProperty(ref _clearApiKey, value);
    }

    public bool HasOdooCredential
    {
        get => _hasOdooCredential;
        set
        {
            if (SetProperty(ref _hasOdooCredential, value))
                OnPropertyChanged(nameof(OdooCredentialStatusText));
        }
    }

    public string PlainOdooCredential
    {
        get => _plainOdooCredential;
        set => SetProperty(ref _plainOdooCredential, value);
    }

    public bool ClearOdooCredential
    {
        get => _clearOdooCredential;
        set => SetProperty(ref _clearOdooCredential, value);
    }

    public string OdooBaseUrl
    {
        get => _odooBaseUrl;
        set => SetProperty(ref _odooBaseUrl, value);
    }

    public string OdooDatabase
    {
        get => _odooDatabase;
        set => SetProperty(ref _odooDatabase, value);
    }

    public string OdooUsername
    {
        get => _odooUsername;
        set => SetProperty(ref _odooUsername, value);
    }

    public ErpInboundProtocol SupplierInboundProtocol
    {
        get => _supplierInboundProtocol;
        set
        {
            if (SetProperty(ref _supplierInboundProtocol, value))
            {
                OnPropertyChanged(nameof(IsSupplierRest));
                OnPropertyChanged(nameof(IsSupplierOdoo));
            }
        }
    }

    public ErpInboundProtocol MaterialInboundProtocol
    {
        get => _materialInboundProtocol;
        set
        {
            if (SetProperty(ref _materialInboundProtocol, value))
            {
                OnPropertyChanged(nameof(IsMaterialRest));
                OnPropertyChanged(nameof(IsMaterialOdoo));
            }
        }
    }

    public OdooInboundState OdooSupplier
    {
        get => _odooSupplier;
        set => SetProperty(ref _odooSupplier, value);
    }

    public OdooInboundState OdooMaterial
    {
        get => _odooMaterial;
        set => SetProperty(ref _odooMaterial, value);
    }

    public string ApiKeyHeaderName
    {
        get => _apiKeyHeaderName;
        set => SetProperty(ref _apiKeyHeaderName, value);
    }

    public string ContentType
    {
        get => _contentType;
        set => SetProperty(ref _contentType, value);
    }

    public int RequestTimeoutSeconds
    {
        get => _requestTimeoutSeconds;
        set => SetProperty(ref _requestTimeoutSeconds, value);
    }

    public int WorkerPollingSeconds
    {
        get => _workerPollingSeconds;
        set => SetProperty(ref _workerPollingSeconds, value);
    }

    public int ProcessingRecoveryMinutes
    {
        get => _processingRecoveryMinutes;
        set => SetProperty(ref _processingRecoveryMinutes, value);
    }

    public int MaxRetryCount
    {
        get => _maxRetryCount;
        set => SetProperty(ref _maxRetryCount, value);
    }

    public int RetryDelay1Seconds
    {
        get => _retryDelay1Seconds;
        set => SetProperty(ref _retryDelay1Seconds, value);
    }

    public int RetryDelay2Seconds
    {
        get => _retryDelay2Seconds;
        set => SetProperty(ref _retryDelay2Seconds, value);
    }

    public int RetryDelay3Seconds
    {
        get => _retryDelay3Seconds;
        set => SetProperty(ref _retryDelay3Seconds, value);
    }

    public int RetryDelay4Seconds
    {
        get => _retryDelay4Seconds;
        set => SetProperty(ref _retryDelay4Seconds, value);
    }

    public string OutboundDateTimeFormat
    {
        get => _outboundDateTimeFormat;
        set => SetProperty(ref _outboundDateTimeFormat, value);
    }

    public string? DefaultMaterialType
    {
        get => _defaultMaterialType;
        set => SetProperty(ref _defaultMaterialType, value);
    }

    public OptionalFieldBehavior OptionalFieldBehavior
    {
        get => _optionalFieldBehavior;
        set => SetProperty(ref _optionalFieldBehavior, value);
    }

    public EndpointState SupplierGet
    {
        get => _supplierGet;
        set => SetProperty(ref _supplierGet, value);
    }

    public EndpointState MaterialGet
    {
        get => _materialGet;
        set => SetProperty(ref _materialGet, value);
    }

    public EndpointState TransactionPost
    {
        get => _transactionPost;
        set => SetProperty(ref _transactionPost, value);
    }

    public string SelectedGetPreviewEndpoint
    {
        get => _selectedGetPreviewEndpoint;
        set => SetProperty(ref _selectedGetPreviewEndpoint, value);
    }

    public string TransactionPreviewId
    {
        get => _transactionPreviewId;
        set => SetProperty(ref _transactionPreviewId, value);
    }

    public string PreviewText
    {
        get => _previewText;
        set => SetProperty(ref _previewText, value);
    }

    public string TransactionPostTestPayloadJson
    {
        get => _transactionPostTestPayloadJson;
        set
        {
            if (SetProperty(ref _transactionPostTestPayloadJson, value))
                TestPostCommand.RaiseCanExecuteChanged();
        }
    }

    public string ExportImportJson
    {
        get => _exportImportJson;
        set => SetProperty(ref _exportImportJson, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                LoadCommand.RaiseCanExecuteChanged();
                SaveCommand.RaiseCanExecuteChanged();
                TestSupplierGetCommand.RaiseCanExecuteChanged();
                TestMaterialGetCommand.RaiseCanExecuteChanged();
                TestOdooAuthenticationCommand.RaiseCanExecuteChanged();
                PreviewGetCommand.RaiseCanExecuteChanged();
                PreviewSupplierDataCommand.RaiseCanExecuteChanged();
                PreviewMaterialDataCommand.RaiseCanExecuteChanged();
                PreviewPostPayloadCommand.RaiseCanExecuteChanged();
                TestPostCommand.RaiseCanExecuteChanged();
                ExportCommand.RaiseCanExecuteChanged();
                ImportCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ApiKeyStatusText => HasApiKey ? "Outbound REST API Key: Configured" : "Outbound REST API Key: Not configured";
    public string OdooCredentialStatusText => HasOdooCredential ? "Odoo Inbound Credential: Configured" : "Odoo Inbound Credential: Not configured";
    public bool IsSupplierRest => SupplierInboundProtocol == ErpInboundProtocol.RestApi;
    public bool IsSupplierOdoo => SupplierInboundProtocol == ErpInboundProtocol.OdooWebJsonRpc;
    public bool IsMaterialRest => MaterialInboundProtocol == ErpInboundProtocol.RestApi;
    public bool IsMaterialOdoo => MaterialInboundProtocol == ErpInboundProtocol.OdooWebJsonRpc;

    public AsyncRelayCommand LoadCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public AsyncRelayCommand TestSupplierGetCommand { get; }
    public AsyncRelayCommand TestMaterialGetCommand { get; }
    public AsyncRelayCommand TestOdooAuthenticationCommand { get; }
    public AsyncRelayCommand PreviewGetCommand { get; }
    public AsyncRelayCommand PreviewSupplierDataCommand { get; }
    public AsyncRelayCommand PreviewMaterialDataCommand { get; }
    public AsyncRelayCommand PreviewPostPayloadCommand { get; }
    public AsyncRelayCommand TestPostCommand { get; }
    public AsyncRelayCommand ExportCommand { get; }
    public AsyncRelayCommand ImportCommand { get; }

    public async Task LoadAsync()
    {
        await ExecuteViewActionAsync(async () =>
        {
            var result = await _erpService.GetActiveProfileAsync(DisposalToken);
            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "ERP configuration could not be loaded.");
                return;
            }

            Apply(result.Value);
            TransactionPostTestPayloadJson = string.Empty;
            PreviewText = string.Empty;
        }, "ERP configuration load failed", "SuperAdminErpIntegrationViewModel.LoadAsync");
    }

    public void SetApiKey(string apiKey)
    {
        PlainApiKey = apiKey;
    }

    public void SetOdooCredential(string credential)
    {
        PlainOdooCredential = credential;
    }

    private async Task SaveAsync()
    {
        await ExecuteViewActionAsync(async () =>
        {
            var odooCredentialWasReplaced = !string.IsNullOrWhiteSpace(PlainOdooCredential);
            var result = await _erpService.SaveAsync(BuildSaveRequest(), DisposalToken);
            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "ERP configuration could not be saved.");
                return;
            }

            PlainApiKey = string.Empty;
            PlainOdooCredential = string.Empty;
            ClearApiKey = false;
            ClearOdooCredential = false;
            Apply(result.Value);
            _dialogService.ShowInfo(odooCredentialWasReplaced
                ? "ERP integration settings saved successfully. Odoo credential saved."
                : "ERP integration settings saved successfully.");
        }, "ERP configuration save failed", "SuperAdminErpIntegrationViewModel.SaveAsync");
    }

    private async Task TestConnectionAsync(ErpEndpointKind endpointKind)
    {
        await ExecuteViewActionAsync(async () =>
        {
            var result = await _erpService.TestConnectionAsync(new ErpConnectionTestRequest
            {
                EndpointKind = endpointKind
            }, DisposalToken);

            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "Connection test failed.");
                return;
            }

            PreviewText = FormatHttpResult(result.Value);
        }, "ERP connection test failed", "SuperAdminErpIntegrationViewModel.TestConnectionAsync");
    }

    private Task TestOdooAuthenticationAsync()
    {
        var endpointKind = IsSupplierOdoo ? ErpEndpointKind.SupplierGet : ErpEndpointKind.MaterialGet;
        if (!IsSupplierOdoo && !IsMaterialOdoo)
        {
            _dialogService.ShowWarning("Select Odoo Web JSON-RPC for Supplier or Material before testing authentication.");
            return Task.CompletedTask;
        }

        return TestConnectionAsync(endpointKind);
    }

    private async Task PreviewGetAsync()
    {
        var endpointKind = string.Equals(SelectedGetPreviewEndpoint, "Material", StringComparison.OrdinalIgnoreCase)
            ? ErpEndpointKind.MaterialGet
            : ErpEndpointKind.SupplierGet;
        await PreviewGetAsync(endpointKind);
    }

    private async Task PreviewGetAsync(ErpEndpointKind endpointKind)
    {
        await ExecuteViewActionAsync(async () =>
        {
            var result = await _erpService.PreviewGetAsync(new ErpGetPreviewRequest
            {
                EndpointKind = endpointKind,
                MaxRows = 10
            }, DisposalToken);

            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "GET preview failed.");
                return;
            }

            var builder = new StringBuilder();
            builder.AppendLine(FormatHttpResult(result.Value.Http));
            builder.AppendLine();
            builder.AppendLine(JsonSerializer.Serialize(result.Value.Rows, new JsonSerializerOptions { WriteIndented = true }));
            PreviewText = builder.ToString();
        }, "ERP GET preview failed", "SuperAdminErpIntegrationViewModel.PreviewGetAsync");
    }

    private async Task PreviewPostPayloadAsync()
    {
        await ExecuteViewActionAsync(async () =>
        {
            var result = await _erpService.PreviewPostPayloadAsync(new ErpPostPreviewRequest
            {
                WeighTransactionId = ParseTransactionId()
            }, DisposalToken);

            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "POST payload preview failed.");
                return;
            }

            TransactionPostTestPayloadJson = result.Value.JsonPayload;
            PreviewText = result.Value.Issues.Count == 0
                ? "Preview payload generated from the current Transaction POST mapping."
                : string.Join(Environment.NewLine, result.Value.Issues.Select(x => x.Message));
        }, "ERP POST payload preview failed", "SuperAdminErpIntegrationViewModel.PreviewPostPayloadAsync");
    }

    private async Task TestPostAsync()
    {
        if (!_dialogService.Confirm("Send a test POST to the configured ERP endpoint now?", "Confirm ERP Test POST"))
            return;

        await ExecuteViewActionAsync(async () =>
        {
            var result = await _erpService.TestPostAsync(new ErpTestPostRequest
            {
                PayloadJson = TransactionPostTestPayloadJson,
                IsExplicitlyConfirmed = true
            }, DisposalToken);

            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "Test POST failed.");
                return;
            }

            PreviewText = FormatHttpResult(result.Value);
        }, "ERP test POST failed", "SuperAdminErpIntegrationViewModel.TestPostAsync");
    }

    private async Task ExportAsync()
    {
        await ExecuteViewActionAsync(async () =>
        {
            var result = await _erpService.ExportActiveProfileAsync(DisposalToken);
            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "ERP configuration export failed.");
                return;
            }

            ExportImportJson = result.Value;
        }, "ERP configuration export failed", "SuperAdminErpIntegrationViewModel.ExportAsync");
    }

    private async Task ImportAsync()
    {
        if (!_dialogService.Confirm("Importing will replace the active non-secret ERP configuration. Continue?", "Confirm ERP Import"))
            return;

        await ExecuteViewActionAsync(async () =>
        {
            var result = await _erpService.ImportAsync(ExportImportJson, DisposalToken);
            if (!result.IsSuccess || result.Value is null)
            {
                _dialogService.ShowError(result.Error ?? "ERP configuration import failed.");
                return;
            }

            Apply(result.Value);
            _dialogService.ShowInfo("ERP integration settings imported successfully. Secrets were not imported.");
        }, "ERP configuration import failed", "SuperAdminErpIntegrationViewModel.ImportAsync");
    }

    private SaveErpProfileRequest BuildSaveRequest()
    {
        return new SaveErpProfileRequest
        {
            Id = ProfileId,
            Name = ProfileName,
            IsEnabled = IsEnabled,
            IsActive = IsActive,
            ApiKeyHeaderName = ApiKeyHeaderName,
            PlainApiKey = PlainApiKey,
            ClearApiKey = ClearApiKey,
            PlainOdooCredential = PlainOdooCredential,
            ClearOdooCredential = ClearOdooCredential,
            OdooBaseUrl = OdooBaseUrl,
            OdooDatabase = OdooDatabase,
            OdooUsername = OdooUsername,
            ContentType = ContentType,
            RequestTimeoutSeconds = RequestTimeoutSeconds,
            WorkerPollingSeconds = WorkerPollingSeconds,
            ProcessingRecoveryMinutes = ProcessingRecoveryMinutes,
            MaxRetryCount = MaxRetryCount,
            RetryDelay1Seconds = RetryDelay1Seconds,
            RetryDelay2Seconds = RetryDelay2Seconds,
            RetryDelay3Seconds = RetryDelay3Seconds,
            RetryDelay4Seconds = RetryDelay4Seconds,
            OptionalFieldBehavior = OptionalFieldBehavior,
            OutboundDateTimeFormat = OutboundDateTimeFormat,
            DefaultMaterialType = DefaultMaterialType,
            SupplierInboundProtocol = SupplierInboundProtocol,
            MaterialInboundProtocol = MaterialInboundProtocol,
            OdooSupplier = OdooSupplier.ToDto(),
            OdooMaterial = OdooMaterial.ToDto(),
            SupplierGet = SupplierGet.ToDto(),
            MaterialGet = MaterialGet.ToDto(),
            TransactionPost = TransactionPost.ToDto()
        };
    }

    private void Apply(ErpProfileDto profile)
    {
        PlainApiKey = string.Empty;
        PlainOdooCredential = string.Empty;
        ClearApiKey = false;
        ClearOdooCredential = false;
        ProfileId = profile.Id == 0 ? null : profile.Id;
        ProfileName = profile.Name;
        IsEnabled = profile.IsEnabled;
        IsActive = profile.IsActive;
        HasApiKey = profile.HasApiKey;
        HasOdooCredential = profile.HasOdooCredential;
        OdooBaseUrl = profile.OdooBaseUrl;
        OdooDatabase = profile.OdooDatabase;
        OdooUsername = profile.OdooUsername;
        ApiKeyHeaderName = profile.ApiKeyHeaderName;
        ContentType = profile.ContentType;
        RequestTimeoutSeconds = profile.RequestTimeoutSeconds;
        WorkerPollingSeconds = profile.WorkerPollingSeconds;
        ProcessingRecoveryMinutes = profile.ProcessingRecoveryMinutes;
        MaxRetryCount = profile.MaxRetryCount;
        RetryDelay1Seconds = profile.RetryDelay1Seconds;
        RetryDelay2Seconds = profile.RetryDelay2Seconds;
        RetryDelay3Seconds = profile.RetryDelay3Seconds;
        RetryDelay4Seconds = profile.RetryDelay4Seconds;
        OptionalFieldBehavior = profile.OptionalFieldBehavior;
        OutboundDateTimeFormat = profile.OutboundDateTimeFormat;
        DefaultMaterialType = profile.DefaultMaterialType;
        SupplierInboundProtocol = profile.SupplierInboundProtocol;
        MaterialInboundProtocol = profile.MaterialInboundProtocol;
        OdooSupplier = OdooInboundState.FromDto(profile.OdooSupplier);
        OdooMaterial = OdooInboundState.FromDto(profile.OdooMaterial);
        SupplierGet = EndpointState.FromDto(profile.SupplierGet);
        MaterialGet = EndpointState.FromDto(profile.MaterialGet);
        TransactionPost = EndpointState.FromDto(profile.TransactionPost);
    }

    private long? ParseTransactionId()
    {
        if (string.IsNullOrWhiteSpace(TransactionPreviewId))
            return null;

        return long.TryParse(TransactionPreviewId.Trim(), out var id) && id > 0
            ? id
            : null;
    }

    private bool CanTestPost()
    {
        return !IsBusy && !string.IsNullOrWhiteSpace(TransactionPostTestPayloadJson);
    }

    private async Task ExecuteViewActionAsync(Func<Task> action, string title, string source)
    {
        try
        {
            IsBusy = true;
            await action();
        }
        catch (Exception ex)
        {
            await LogSafelyAsync(_exceptionLogger, ex, title, source, cancellationToken: DisposalToken);
            _dialogService.ShowError("ERP action failed. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string FormatHttpResult(ErpHttpResultDto result)
    {
        var builder = new StringBuilder();
        builder.AppendLine("REQUEST SENT:");
        builder.AppendLine($"Method: {result.Method}");
        builder.AppendLine($"URL: {result.Url}");

        if (result.RequestHeaders.Count > 0)
        {
            builder.AppendLine("Headers:");
            foreach (var (name, value) in result.RequestHeaders.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                builder.AppendLine($"  {name}: {value}");
        }

        builder.AppendLine("Body:");
        builder.AppendLine(string.IsNullOrWhiteSpace(result.RequestBody) ? "<none>" : result.RequestBody);
        builder.AppendLine();
        builder.AppendLine("RESPONSE:");
        builder.AppendLine($"Success: {result.IsSuccess}");
        builder.AppendLine($"HTTP Status: {result.StatusCode?.ToString() ?? "No response"}");
        builder.AppendLine($"Elapsed: {result.Elapsed.TotalMilliseconds:0} ms");

        if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            builder.AppendLine($"Error: {result.ErrorMessage}");

        if (!string.IsNullOrWhiteSpace(result.ResponseBodyPreview))
        {
            builder.AppendLine();
            builder.AppendLine(result.ResponseBodyPreview);
        }

        return builder.ToString();
    }
}

public sealed class EndpointState : ViewModelBase
{
    private bool _isEnabled;
    private string _endpointUrl = string.Empty;
    private string _httpMethod = string.Empty;
    private string _headersJson = "{}";
    private string _queryParametersJson = "{}";
    private string _mappingJson = "{}";

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }

    public string EndpointUrl
    {
        get => _endpointUrl;
        set => SetProperty(ref _endpointUrl, value);
    }

    public string HttpMethod
    {
        get => _httpMethod;
        set => SetProperty(ref _httpMethod, value);
    }

    public string HeadersJson
    {
        get => _headersJson;
        set => SetProperty(ref _headersJson, value);
    }

    public string QueryParametersJson
    {
        get => _queryParametersJson;
        set => SetProperty(ref _queryParametersJson, value);
    }

    public string MappingJson
    {
        get => _mappingJson;
        set => SetProperty(ref _mappingJson, value);
    }

    public static EndpointState Create(string httpMethod)
    {
        return new EndpointState
        {
            IsEnabled = true,
            HttpMethod = httpMethod,
            HeadersJson = "{}",
            QueryParametersJson = "{}",
            MappingJson = "{}"
        };
    }

    public static EndpointState FromDto(ErpEndpointConfigurationDto dto)
    {
        return new EndpointState
        {
            IsEnabled = dto.IsEnabled,
            EndpointUrl = dto.EndpointUrl,
            HttpMethod = dto.HttpMethod,
            HeadersJson = dto.HeadersJson,
            QueryParametersJson = dto.QueryParametersJson,
            MappingJson = dto.MappingJson
        };
    }

    public ErpEndpointConfigurationDto ToDto()
    {
        return new ErpEndpointConfigurationDto
        {
            IsEnabled = IsEnabled,
            EndpointUrl = EndpointUrl,
            HttpMethod = HttpMethod,
            HeadersJson = HeadersJson,
            QueryParametersJson = QueryParametersJson,
            MappingJson = MappingJson
        };
    }
}

public sealed class OdooInboundState : ViewModelBase
{
    private string _model = string.Empty;
    private string _domainJson = "[]";
    private string _externalIdField = "id";
    private string _codeField = string.Empty;
    private string _nameField = "name";
    private string _activeField = "active";
    private bool _includeInactive = true;

    public string Model { get => _model; set => SetProperty(ref _model, value); }
    public string DomainJson { get => _domainJson; set => SetProperty(ref _domainJson, value); }
    public string ExternalIdField { get => _externalIdField; set => SetProperty(ref _externalIdField, value); }
    public string CodeField { get => _codeField; set => SetProperty(ref _codeField, value); }
    public string NameField { get => _nameField; set => SetProperty(ref _nameField, value); }
    public string ActiveField { get => _activeField; set => SetProperty(ref _activeField, value); }
    public bool IncludeInactive { get => _includeInactive; set => SetProperty(ref _includeInactive, value); }

    public static OdooInboundState CreateSupplier() => new()
    {
        Model = "res.partner",
        DomainJson = "[[\"supplier_rank\",\">\",0]]",
        ExternalIdField = "id",
        CodeField = "x_studio_reference",
        NameField = "name",
        ActiveField = "active",
        IncludeInactive = true
    };

    public static OdooInboundState CreateMaterial() => new()
    {
        Model = "product.product",
        DomainJson = "[]",
        ExternalIdField = "id",
        CodeField = "default_code",
        NameField = "name",
        ActiveField = "active",
        IncludeInactive = true
    };

    public static OdooInboundState FromDto(OdooInboundConfigurationDto dto) => new()
    {
        Model = dto.Model,
        DomainJson = dto.DomainJson,
        ExternalIdField = dto.ExternalIdField,
        CodeField = dto.CodeField,
        NameField = dto.NameField,
        ActiveField = dto.ActiveField,
        IncludeInactive = dto.IncludeInactive
    };

    public OdooInboundConfigurationDto ToDto() => new()
    {
        Model = Model,
        DomainJson = DomainJson,
        ExternalIdField = ExternalIdField,
        CodeField = CodeField,
        NameField = NameField,
        ActiveField = ActiveField,
        IncludeInactive = IncludeInactive
    };
}

public sealed record ErpInboundProtocolOption(ErpInboundProtocol Value, string DisplayName);
