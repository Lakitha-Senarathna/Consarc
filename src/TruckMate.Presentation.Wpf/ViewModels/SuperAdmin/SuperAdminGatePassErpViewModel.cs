using System.Collections.ObjectModel;
using System.IO;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

/// <summary>One extracted field of the Test Mapping result.</summary>
public sealed class GatePassPreviewFieldRow
{
    public string Name { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;

    /// <summary>"Found", "Missing" or "Not mapped".</summary>
    public string Status { get; init; } = string.Empty;

    public string RequiredText { get; init; } = string.Empty;

    public static GatePassPreviewFieldRow FromField(GatePassPreviewField field) => new()
    {
        Name = field.Name,
        Path = field.Path,
        Value = field.Value ?? string.Empty,
        Status = field.Status,
        RequiredText = field.Required ? "Required" : "Optional"
    };
}

/// <summary>One candidate Gate Pass record read from the sample, with the verdict of the local checks.</summary>
public sealed class GatePassPreviewCandidateRow
{
    public string GatePassNumber { get; init; } = string.Empty;
    public string VehicleNumber { get; init; } = string.Empty;
    public string Flow { get; init; } = string.Empty;
    public string Direction { get; init; } = string.Empty;
    public string Document { get; init; } = string.Empty;
    public string Ready { get; init; } = string.Empty;
    public bool IsUsable { get; init; }
    public string Result { get; init; } = string.Empty;

    public static GatePassPreviewCandidateRow FromCandidate(GatePassCandidate candidate)
    {
        var flow = string.IsNullOrWhiteSpace(candidate.OperationCode)
            ? candidate.ErpFlow ?? string.Empty
            : $"{candidate.ErpFlow} / {candidate.OperationCode}";

        return new GatePassPreviewCandidateRow
        {
            GatePassNumber = candidate.GatePassNumber,
            VehicleNumber = candidate.VehicleNumber,
            Flow = flow,
            Direction = candidate.Direction switch
            {
                DirectionType.GR => "IN",
                DirectionType.GD => "OUT",
                DirectionType.IT => "IT (internal transfer)",
                _ => "not mapped"
            },
            Document = candidate.DocumentKind ?? "-",
            Ready = candidate.ReadyToWeigh switch { true => "Yes", false => "No", null => "Not stated" },
            IsUsable = candidate.IsUsable,
            Result = candidate.IsUsable ? "Usable" : candidate.BlockingReason ?? "Blocked"
        };
    }
}

/// <summary>
/// Super Admin screen for the ERP Gate Pass integration: connection, endpoints, GET/POST mapping, IN/OUT rules, a mapping test
/// and the sync monitor. The API key is typed into a PasswordBox and kept only in a private field until Save; it is never
/// bound, shown or logged.
/// </summary>
public sealed class SuperAdminGatePassErpViewModel : ViewModelBase
{
    public const string MessageNone = "None";
    public const string MessageError = "Error";
    public const string MessageSuccess = "Success";
    public const string MessageInfo = "Info";

    private const long MaxSampleFileBytes = 5 * 1024 * 1024;

    private readonly GatePassSettingsService _settingsService;
    private readonly DialogService _dialogService;
    private readonly IExceptionLogger _exceptionLogger;

    // The typed key lives only here (and in the PasswordBox) until a save or a connection test uses it.
    private string _typedApiKey = string.Empty;

    private bool _isBusy;
    private bool _isLoaded;
    private bool _isDirty;
    private bool _isEnabled;
    private string _baseUrl = string.Empty;
    private bool _hasApiKey;
    private bool _clearApiKey;
    private DateTime? _apiKeyExpiresOn;
    private string? _apiKeyExpiryWarning;
    private int _configVersion;
    private string _lastTestText = string.Empty;

    private string _testResultState = MessageNone;
    private string _testResultText = string.Empty;

    private string _messageKind = MessageNone;
    private string _messageText = string.Empty;

    private string _sampleJson = string.Empty;
    private string _sampleVehicleNumber = string.Empty;
    private bool _hasPreviewResult;
    private string _grossPayloadPreview = string.Empty;
    private string _tarePayloadPreview = string.Empty;
    private GatePassPostExamples _postExamples = new(string.Empty, string.Empty, string.Empty, string.Empty);

    public SuperAdminGatePassErpViewModel(
        GatePassSettingsService settingsService,
        DialogService dialogService,
        IExceptionLogger exceptionLogger)
    {
        _settingsService = settingsService;
        _dialogService = dialogService;
        _exceptionLogger = exceptionLogger;

        Editor = new GatePassConfigEditorModel();
        Editor.Edited += OnEditorEdited;
        RefreshPostExamples();

        LoadCommand = new AsyncRelayCommand(LoadFromCommandAsync, () => !IsBusy);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy && IsLoaded);
        TestConnectionCommand = new AsyncRelayCommand(TestConnectionAsync, () => !IsBusy && IsLoaded);
        RunMappingTestCommand = new AsyncRelayCommand(RunMappingTestAsync, () => !IsBusy);
        AddRuleCommand = new RelayCommand(() => Editor.AddRule());
        RemoveRuleCommand = new RelayCommand<GatePassFlowRuleRow>(row => Editor.RemoveRule(row));
        ResetMappingCommand = new RelayCommand(ResetMapping, () => !IsBusy);
        ClearSampleCommand = new RelayCommand(ClearSample);
    }

    public GatePassConfigEditorModel Editor { get; }

    public ObservableCollection<GatePassPreviewFieldRow> PreviewFields { get; } = new();
    public ObservableCollection<GatePassPreviewCandidateRow> PreviewCandidates { get; } = new();
    public ObservableCollection<string> PreviewProblems { get; } = new();

    public AsyncRelayCommand LoadCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public AsyncRelayCommand TestConnectionCommand { get; }
    public AsyncRelayCommand RunMappingTestCommand { get; }
    public RelayCommand AddRuleCommand { get; }
    public RelayCommand<GatePassFlowRuleRow> RemoveRuleCommand { get; }
    public RelayCommand ResetMappingCommand { get; }
    public RelayCommand ClearSampleCommand { get; }

    /// <summary>Raised after a save, reload or discard so the PasswordBox can be emptied.</summary>
    public event Action? TypedApiKeyCleared;

    // ---------------------------------------------------------------- state

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
                RaiseCommandStates();
        }
    }

    public bool IsLoaded
    {
        get => _isLoaded;
        private set
        {
            if (SetProperty(ref _isLoaded, value))
                RaiseCommandStates();
        }
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (SetProperty(ref _isDirty, value))
                OnPropertyChanged(nameof(DirtyText));
        }
    }

    public string DirtyText => IsDirty ? "Unsaved changes" : string.Empty;

    // ---------------------------------------------------------------- connection

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetDirty(SetProperty(ref _isEnabled, value));
    }

    public string BaseUrl
    {
        get => _baseUrl;
        set => SetDirty(SetProperty(ref _baseUrl, value ?? string.Empty));
    }

    public bool HasApiKey
    {
        get => _hasApiKey;
        private set
        {
            if (SetProperty(ref _hasApiKey, value))
                RaiseApiKeyState();
        }
    }

    public bool ClearApiKey
    {
        get => _clearApiKey;
        set
        {
            if (SetProperty(ref _clearApiKey, value))
            {
                RaiseApiKeyState();
                SetDirty(true);
            }
        }
    }

    public bool HasTypedApiKey => _typedApiKey.Length > 0;
    public bool CanClearApiKey => HasApiKey && !HasTypedApiKey;

    public string ApiKeyStatusText
    {
        get
        {
            if (HasTypedApiKey)
                return "A new key has been typed. It replaces the stored key when you save.";
            if (HasApiKey && ClearApiKey)
                return "A key is stored. It will be removed when you save.";
            return HasApiKey ? "A key is stored" : "No key";
        }
    }

    public DateTime? ApiKeyExpiresOn
    {
        get => _apiKeyExpiresOn;
        set
        {
            if (!SetProperty(ref _apiKeyExpiresOn, value))
                return;

            ApiKeyExpiryWarning = _settingsService.DescribeExpiry(value);
            SetDirty(true);
        }
    }

    public string? ApiKeyExpiryWarning
    {
        get => _apiKeyExpiryWarning;
        private set
        {
            if (SetProperty(ref _apiKeyExpiryWarning, value))
                OnPropertyChanged(nameof(HasApiKeyExpiryWarning));
        }
    }

    public bool HasApiKeyExpiryWarning => !string.IsNullOrWhiteSpace(ApiKeyExpiryWarning);

    public int ConfigVersion
    {
        get => _configVersion;
        private set
        {
            if (SetProperty(ref _configVersion, value))
                OnPropertyChanged(nameof(ConfigVersionText));
        }
    }

    public string ConfigVersionText => ConfigVersion > 0
        ? $"Configuration version {ConfigVersion}"
        : "Configuration not saved yet";

    public string LastTestText
    {
        get => _lastTestText;
        private set => SetProperty(ref _lastTestText, value);
    }

    /// <summary>"Success", "Failure" or "None": colours the connection test result.</summary>
    public string TestResultState
    {
        get => _testResultState;
        private set => SetProperty(ref _testResultState, value);
    }

    public string TestResultText
    {
        get => _testResultText;
        private set => SetProperty(ref _testResultText, value);
    }

    // ---------------------------------------------------------------- message area (save errors, status)

    public string MessageKind
    {
        get => _messageKind;
        private set
        {
            if (SetProperty(ref _messageKind, value))
                OnPropertyChanged(nameof(HasMessage));
        }
    }

    public string MessageText
    {
        get => _messageText;
        private set => SetProperty(ref _messageText, value);
    }

    public bool HasMessage => MessageKind != MessageNone;

    // ---------------------------------------------------------------- test mapping

    public string SampleJson
    {
        get => _sampleJson;
        set => SetProperty(ref _sampleJson, value ?? string.Empty);
    }

    public string SampleVehicleNumber
    {
        get => _sampleVehicleNumber;
        set => SetProperty(ref _sampleVehicleNumber, value ?? string.Empty);
    }

    public bool HasPreviewResult
    {
        get => _hasPreviewResult;
        private set => SetProperty(ref _hasPreviewResult, value);
    }

    public string GrossPayloadPreview
    {
        get => _grossPayloadPreview;
        private set => SetProperty(ref _grossPayloadPreview, value);
    }

    public string TarePayloadPreview
    {
        get => _tarePayloadPreview;
        private set => SetProperty(ref _tarePayloadPreview, value);
    }

    // ---------------------------------------------------------------- live POST examples

    public string CollectionGrossExample => _postExamples.CollectionGross;
    public string CollectionTareExample => _postExamples.CollectionTare;
    public string DispatchGrossExample => _postExamples.DispatchGross;
    public string DispatchTareExample => _postExamples.DispatchTare;

    // ---------------------------------------------------------------- API key entry (PasswordBox)

    public void SetApiKey(string? apiKey)
    {
        var value = apiKey ?? string.Empty;
        if (string.Equals(_typedApiKey, value, StringComparison.Ordinal))
            return;

        _typedApiKey = value;
        if (value.Length > 0 && ClearApiKey)
            ClearApiKey = false;

        RaiseApiKeyState();
        SetDirty(true);
    }

    private void DiscardTypedApiKey()
    {
        var had = _typedApiKey.Length > 0;
        _typedApiKey = string.Empty;
        RaiseApiKeyState();
        if (had)
            TypedApiKeyCleared?.Invoke();
    }

    private void RaiseApiKeyState()
    {
        OnPropertyChanged(nameof(HasTypedApiKey));
        OnPropertyChanged(nameof(CanClearApiKey));
        OnPropertyChanged(nameof(ApiKeyStatusText));
    }

    // ---------------------------------------------------------------- load

    public Task LoadAsync(CancellationToken cancellationToken = default) =>
        RunAsync(async token =>
        {
            ClearMessage();
            await ReloadAsync(token, announce: false);
        }, cancellationToken, "ERP Gate Pass settings load failed", "SuperAdminGatePassErpViewModel.LoadAsync");

    private async Task LoadFromCommandAsync(CancellationToken cancellationToken)
    {
        if (IsDirty && !_dialogService.Confirm("Discard your unsaved changes and reload the saved configuration?", "ERP Integration"))
            return;

        await LoadAsync(cancellationToken);
    }

    /// <summary>Reads the saved configuration and replaces everything on screen with it.</summary>
    private async Task<bool> ReloadAsync(CancellationToken cancellationToken, bool announce)
    {
        var result = await _settingsService.GetForEditAsync(cancellationToken);
        if (!result.IsSuccess || result.Value is null)
        {
            IsLoaded = false;
            ShowMessage(MessageError, "The ERP configuration could not be loaded. " + (result.Error ?? "Unknown error."));
            return false;
        }

        Apply(result.Value);
        if (announce)
            ShowMessage(MessageInfo, "The saved configuration was reloaded.");

        return true;
    }

    private void Apply(GatePassSettingsDto dto)
    {
        DiscardTypedApiKey();

        IsEnabled = dto.IsEnabled;
        BaseUrl = dto.BaseUrl ?? string.Empty;
        HasApiKey = dto.HasApiKey;
        ClearApiKey = false;
        ApiKeyExpiresOn = dto.ApiKeyExpiresOn;
        ApiKeyExpiryWarning = dto.ApiKeyExpiryWarning;
        ConfigVersion = dto.Version;
        LastTestText = DescribeLastTest(dto);

        Editor.Load(dto.Configuration);
        RefreshPostExamples();

        IsLoaded = true;
        IsDirty = false;
    }

    private static string DescribeLastTest(GatePassSettingsDto dto)
    {
        if (dto.LastTestAtUtc is null || dto.LastTestSucceeded is null)
            return "The connection has not been tested yet.";

        var when = DateTime.SpecifyKind(dto.LastTestAtUtc.Value, DateTimeKind.Utc).ToLocalTime();
        var outcome = dto.LastTestSucceeded.Value ? "Succeeded" : "Failed";
        var message = string.IsNullOrWhiteSpace(dto.LastTestMessage) ? string.Empty : " - " + dto.LastTestMessage;
        return $"Last test: {outcome} on {when:yyyy-MM-dd HH:mm}{message}";
    }

    // ---------------------------------------------------------------- save

    private Task SaveAsync(CancellationToken cancellationToken) =>
        RunAsync(async token =>
        {
            ClearMessage();

            var request = BuildSaveRequest();
            var result = await _settingsService.SaveAsync(request, token);
            if (!result.IsSuccess)
            {
                // Validation errors come back joined by line breaks: show them all, keep the screen as it is.
                ShowMessage(MessageError, "The configuration was not saved." + Environment.NewLine + (result.Error ?? "Unknown error."));
                return;
            }

            // Re-read what was stored: this clears the typed key and shows the new version number.
            var reload = await _settingsService.GetForEditAsync(token);
            if (reload.IsSuccess && reload.Value is not null)
            {
                Apply(reload.Value);
                ShowMessage(MessageSuccess, $"Saved (configuration version {reload.Value.Version})");
            }
            else
            {
                DiscardTypedApiKey();
                ClearApiKey = false;
                IsDirty = false;
                ShowMessage(MessageInfo, "Saved. The saved configuration could not be re-read: " + (reload.Error ?? "Unknown error."));
            }
        }, cancellationToken, "ERP Gate Pass settings save failed", "SuperAdminGatePassErpViewModel.SaveAsync");

    /// <summary>The request a save would send (the typed key travels only inside this request object).</summary>
    public GatePassSettingsSaveRequest BuildSaveRequest() => new()
    {
        IsEnabled = IsEnabled,
        BaseUrl = string.IsNullOrWhiteSpace(BaseUrl) ? null : BaseUrl.Trim(),
        NewApiKey = HasTypedApiKey ? _typedApiKey : null,
        ClearApiKey = ClearApiKey && !HasTypedApiKey,
        ApiKeyExpiresOn = ApiKeyExpiresOn?.Date,
        Configuration = Editor.ToConfiguration()
    };

    // ---------------------------------------------------------------- connection test

    private Task TestConnectionAsync(CancellationToken cancellationToken) =>
        RunAsync(async token =>
        {
            TestResultState = MessageNone;
            TestResultText = string.Empty;

            var result = await _settingsService.TestConnectionAsync(
                string.IsNullOrWhiteSpace(BaseUrl) ? null : BaseUrl.Trim(),
                HasTypedApiKey ? _typedApiKey : null,
                Editor.ToConfiguration(),
                token);

            if (!result.IsSuccess || result.Value is null)
            {
                TestResultState = "Failure";
                TestResultText = "Failed - " + (result.Error ?? "The connection test could not be run.");
                return;
            }

            var test = result.Value;
            TestResultState = test.Succeeded ? "Success" : "Failure";
            TestResultText = $"{(test.Succeeded ? "Succeeded" : "Failed")} - {test.Message} ({test.ElapsedMilliseconds} ms)";
            LastTestText = $"Last test: {(test.Succeeded ? "Succeeded" : "Failed")} just now - {test.Message}";
        }, cancellationToken, "ERP Gate Pass connection test failed", "SuperAdminGatePassErpViewModel.TestConnectionAsync");

    // ---------------------------------------------------------------- test mapping

    private Task RunMappingTestAsync(CancellationToken cancellationToken) =>
        RunAsync(async token =>
        {
            PreviewFields.Clear();
            PreviewCandidates.Clear();
            PreviewProblems.Clear();
            GrossPayloadPreview = string.Empty;
            TarePayloadPreview = string.Empty;
            HasPreviewResult = false;

            // The configuration ON SCREEN (unsaved edits included). The pure engine runs off the UI thread so a large pasted
            // sample cannot freeze the window.
            var configuration = Editor.ToConfiguration();
            var sample = SampleJson;
            var vehicle = string.IsNullOrWhiteSpace(SampleVehicleNumber) ? null : SampleVehicleNumber.Trim();
            var result = await Task.Run(() => _settingsService.Preview(configuration, sample, vehicle), token);

            HasPreviewResult = true;
            if (!result.IsSuccess || result.Value is null)
            {
                PreviewProblems.Add(result.Error ?? "The mapping could not be tested.");
                return;
            }

            var preview = result.Value;
            foreach (var field in preview.Fields)
                PreviewFields.Add(GatePassPreviewFieldRow.FromField(field));
            foreach (var candidate in preview.Candidates)
                PreviewCandidates.Add(GatePassPreviewCandidateRow.FromCandidate(candidate));
            foreach (var problem in preview.Problems)
                PreviewProblems.Add(problem);

            GrossPayloadPreview = preview.GrossPayload ?? "(not available: fix the problems listed)";
            TarePayloadPreview = preview.TarePayload ?? "(not available: fix the problems listed)";
        }, cancellationToken, "ERP Gate Pass mapping test failed", "SuperAdminGatePassErpViewModel.RunMappingTestAsync");

    /// <summary>Reads a sample GET response from a .json file the user picked.</summary>
    public Task LoadSampleFromFileAsync(string path, CancellationToken cancellationToken = default) =>
        RunAsync(async token =>
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                ShowMessage(MessageError, "The sample file was not found.");
                return;
            }

            if (info.Length > MaxSampleFileBytes)
            {
                ShowMessage(MessageError, "The sample file is larger than 5 MB. Use a smaller example response.");
                return;
            }

            SampleJson = await File.ReadAllTextAsync(path, token);
            ClearMessage();
        }, cancellationToken, "ERP Gate Pass sample load failed", "SuperAdminGatePassErpViewModel.LoadSampleFromFileAsync");

    private void ClearSample()
    {
        SampleJson = string.Empty;
        PreviewFields.Clear();
        PreviewCandidates.Clear();
        PreviewProblems.Clear();
        GrossPayloadPreview = string.Empty;
        TarePayloadPreview = string.Empty;
        HasPreviewResult = false;
    }

    // ---------------------------------------------------------------- reset

    private void ResetMapping()
    {
        if (!_dialogService.Confirm(
                "Put the endpoints, field mappings and IN/OUT rules back to the built-in defaults? Nothing is saved until you press Save.",
                "ERP Integration"))
            return;

        Editor.ResetMappingToDefaults();
        RefreshPostExamples();
        ShowMessage(MessageInfo, "The mapping was reset to the defaults. Review it and press Save to keep it.");
    }

    // ---------------------------------------------------------------- helpers

    private void OnEditorEdited()
    {
        SetDirty(true);
        RefreshPostExamples();
    }

    private void RefreshPostExamples()
    {
        _postExamples = Editor.BuildPostExamples();
        OnPropertyChanged(nameof(CollectionGrossExample));
        OnPropertyChanged(nameof(CollectionTareExample));
        OnPropertyChanged(nameof(DispatchGrossExample));
        OnPropertyChanged(nameof(DispatchTareExample));
    }

    private void SetDirty(bool changed)
    {
        if (changed && IsLoaded)
            IsDirty = true;
    }

    private void ShowMessage(string kind, string text)
    {
        MessageText = text;
        MessageKind = kind;
    }

    private void ClearMessage()
    {
        MessageKind = MessageNone;
        MessageText = string.Empty;
    }

    private void RaiseCommandStates()
    {
        LoadCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        TestConnectionCommand.RaiseCanExecuteChanged();
        RunMappingTestCommand.RaiseCanExecuteChanged();
        ResetMappingCommand.RaiseCanExecuteChanged();
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, CancellationToken commandToken, string title, string source)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(commandToken, DisposalToken);
        IsBusy = true;
        try
        {
            await action(linked.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            // Never include request objects here: the typed API key must not reach a log.
            await LogSafelyAsync(_exceptionLogger, ex, title, source, cancellationToken: CancellationToken.None);
            ShowMessage(MessageError, "The action failed. The error was logged.");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
