using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

/// <summary>
/// Base of every editable node of the Gate Pass editor: any property change counts as an edit (so the screen can show
/// "unsaved changes"). Display-only changes are raised with <see cref="RaiseWithoutEdit"/>.
/// </summary>
public abstract class GatePassEditableNode : ViewModelBase
{
    public event Action? Edited;

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        Edited?.Invoke();
    }

    protected void RaiseWithoutEdit(string propertyName) => base.OnPropertyChanged(propertyName);

    protected void RaiseEdited() => Edited?.Invoke();
}

/// <summary>One editable ERP endpoint: a path below the Base URL and an HTTP method.</summary>
public sealed class GatePassEndpointRow : GatePassEditableNode
{
    private string _path = string.Empty;
    private string _method = "GET";

    public GatePassEndpointRow(string label, IReadOnlyList<string> allowedMethods)
    {
        Label = label;
        AllowedMethods = allowedMethods;
    }

    public string Label { get; }
    public IReadOnlyList<string> AllowedMethods { get; }

    public string Path
    {
        get => _path;
        set => SetProperty(ref _path, value ?? string.Empty);
    }

    public string Method
    {
        get => _method;
        set => SetProperty(ref _method, value ?? string.Empty);
    }
}

/// <summary>One canonical field of the GET response mapping and the JSON path that reads it.</summary>
public sealed class GatePassFieldRow : GatePassEditableNode
{
    private string _path = string.Empty;
    private bool _isRequired;

    public GatePassFieldRow(string key, string label, bool isRequired, string hint)
    {
        Key = key;
        Label = label;
        _isRequired = isRequired;
        Hint = hint;
    }

    public string Key { get; }
    public string Label { get; }
    public string Hint { get; }

    public string Path
    {
        get => _path;
        set => SetProperty(ref _path, value ?? string.Empty);
    }

    public bool IsRequired => _isRequired;
    public string RequirementText => _isRequired ? "Required" : "Optional";

    internal void SetRequired(bool required)
    {
        if (_isRequired == required)
            return;

        _isRequired = required;
        RaiseWithoutEdit(nameof(IsRequired));
        RaiseWithoutEdit(nameof(RequirementText));
    }
}

/// <summary>One row of the IN/OUT mapping: ERP flow (and optional operation code) to document kind and direction.</summary>
public sealed class GatePassFlowRuleRow : GatePassEditableNode
{
    private string _flow = string.Empty;
    private string _operationCode = string.Empty;
    private string _document = GatePassDocumentKind.Collection;
    private string _direction = "IN";

    public string Flow
    {
        get => _flow;
        set => SetProperty(ref _flow, value ?? string.Empty);
    }

    public string OperationCode
    {
        get => _operationCode;
        set => SetProperty(ref _operationCode, value ?? string.Empty);
    }

    public string Document
    {
        get => _document;
        set => SetProperty(ref _document, value ?? string.Empty);
    }

    public string Direction
    {
        get => _direction;
        set => SetProperty(ref _direction, value ?? string.Empty);
    }
}

/// <summary>The property names a Collection or a Dispatch weight is posted with.</summary>
public sealed class GatePassPostMappingEditor : GatePassEditableNode
{
    private string _grossGatePassField = string.Empty;
    private string _grossWeightField = string.Empty;
    private string _grossRecordField = string.Empty;
    private string _grossTimestampField = string.Empty;
    private string _tareRecordField = string.Empty;
    private string _tareWeightField = string.Empty;
    private string _tareGatePassField = string.Empty;
    private string _tareTimestampField = string.Empty;
    private string _recordNumberResponsePath = string.Empty;

    public GatePassPostMappingEditor(string title, string documentKind)
    {
        Title = title;
        DocumentKind = documentKind;
    }

    public string Title { get; }
    public string DocumentKind { get; }

    public string GrossGatePassField { get => _grossGatePassField; set => SetProperty(ref _grossGatePassField, value ?? string.Empty); }
    public string GrossWeightField { get => _grossWeightField; set => SetProperty(ref _grossWeightField, value ?? string.Empty); }
    public string GrossRecordField { get => _grossRecordField; set => SetProperty(ref _grossRecordField, value ?? string.Empty); }
    public string GrossTimestampField { get => _grossTimestampField; set => SetProperty(ref _grossTimestampField, value ?? string.Empty); }
    public string TareRecordField { get => _tareRecordField; set => SetProperty(ref _tareRecordField, value ?? string.Empty); }
    public string TareWeightField { get => _tareWeightField; set => SetProperty(ref _tareWeightField, value ?? string.Empty); }
    public string TareGatePassField { get => _tareGatePassField; set => SetProperty(ref _tareGatePassField, value ?? string.Empty); }
    public string TareTimestampField { get => _tareTimestampField; set => SetProperty(ref _tareTimestampField, value ?? string.Empty); }
    public string RecordNumberResponsePath { get => _recordNumberResponsePath; set => SetProperty(ref _recordNumberResponsePath, value ?? string.Empty); }

    public void Load(GatePassPostMapping mapping)
    {
        GrossGatePassField = mapping.GrossGatePassField;
        GrossWeightField = mapping.GrossWeightField;
        GrossRecordField = mapping.GrossRecordField;
        GrossTimestampField = mapping.GrossTimestampField;
        TareRecordField = mapping.TareRecordField;
        TareWeightField = mapping.TareWeightField;
        TareGatePassField = mapping.TareGatePassField;
        TareTimestampField = mapping.TareTimestampField;
        RecordNumberResponsePath = mapping.RecordNumberResponsePath;
    }

    public GatePassPostMapping ToMapping() => new()
    {
        GrossGatePassField = GrossGatePassField.Trim(),
        GrossWeightField = GrossWeightField.Trim(),
        GrossRecordField = GrossRecordField.Trim(),
        GrossTimestampField = GrossTimestampField.Trim(),
        TareRecordField = TareRecordField.Trim(),
        TareWeightField = TareWeightField.Trim(),
        TareGatePassField = TareGatePassField.Trim(),
        TareTimestampField = TareTimestampField.Trim(),
        RecordNumberResponsePath = RecordNumberResponsePath.Trim()
    };
}

/// <summary>Example request bodies built from the mapping on screen (or the reason one cannot be built).</summary>
public sealed record GatePassPostExamples(string CollectionGross, string CollectionTare, string DispatchGross, string DispatchTare);

/// <summary>
/// The editable, UI-friendly copy of a <see cref="GatePassConfiguration"/>. It never touches the configuration it was loaded
/// from: <see cref="Load"/> copies it, <see cref="ToConfiguration"/> builds a new one. Parts the screen does not edit (schema
/// version, retry policy, response conventions) are carried over unchanged. Pure: no services, no dispatcher.
/// </summary>
public sealed class GatePassConfigEditorModel : GatePassEditableNode
{
    public static IReadOnlyList<string> Documents { get; } = new[] { GatePassDocumentKind.Collection, GatePassDocumentKind.Dispatch };
    public static IReadOnlyList<string> Directions { get; } = new[] { "IN", "OUT", "IT" };

    private static readonly IReadOnlyList<string> GetOnly = new[] { "GET" };
    private static readonly IReadOnlyList<string> WeightMethods = new[] { "POST", "PUT" };

    private GatePassConfiguration _baseline = GatePassConfiguration.Default();
    private bool _loading;

    private int _timeoutSeconds = 20;
    private string _lookupVehicleParameter = string.Empty;
    private string _recordSelectionParameter = string.Empty;
    private string _dispatchRecordsGatePassParameter = string.Empty;
    private string _rootPath = string.Empty;
    private string _recordsPath = string.Empty;
    private string _recordItemNumberPath = "weighbridge_no";
    private string _recordItemStatePath = "state";
    private string _selectableRecordStatesText = "draft";
    private string _allowedStatesText = string.Empty;

    private readonly GatePassEndpointRow _ping = new("Ping", GetOnly);
    private readonly GatePassEndpointRow _lookup = new("Gate Pass Lookup", GetOnly);
    private readonly GatePassEndpointRow _collectionGross = new("Collection Gross", WeightMethods);
    private readonly GatePassEndpointRow _collectionTare = new("Collection Tare", WeightMethods);
    private readonly GatePassEndpointRow _dispatchGross = new("Dispatch Gross", WeightMethods);
    private readonly GatePassEndpointRow _dispatchTare = new("Dispatch Tare", WeightMethods);
    private readonly GatePassEndpointRow _dispatchRecords = new("Dispatch Records", GetOnly);

    public GatePassConfigEditorModel()
    {
        Endpoints = new[] { _ping, _lookup, _collectionGross, _collectionTare, _dispatchGross, _dispatchTare, _dispatchRecords };

        GetFields = new[]
        {
            new GatePassFieldRow("VehicleNumber", "Vehicle Number", true, "Plate on the Gate Pass; it must match the vehicle being weighed."),
            new GatePassFieldRow("GatePassNumber", "Gate Pass Number", true, "The ERP Gate Pass reference, sent back with the gross weight."),
            new GatePassFieldRow("DriverName", "Driver Name", false, "Shown to the operator."),
            new GatePassFieldRow("SupplierName", "Supplier / Customer", false, "Partner name shown to the operator."),
            new GatePassFieldRow("Material", "Material", false, "Material or product category."),
            new GatePassFieldRow("ErpFlow", "ERP Flow", true, "Flow value; with the IN/OUT mapping it chooses the endpoints and the direction."),
            new GatePassFieldRow("OperationCode", "Operation Code", false, "Optional sub-type of the flow (a rule with an operation code wins)."),
            new GatePassFieldRow("TransferNumber", "Transfer Number", false, "Internal transfer reference."),
            new GatePassFieldRow("ErpRecordNumber", "ERP Record Number", false, "ERP weighbridge record chosen at lookup (Dispatch)."),
            new GatePassFieldRow("ReadyToWeigh", "Ready To Weigh", false, "true / false. Required as soon as a Dispatch flow exists."),
            new GatePassFieldRow("NextWeight", "Next Weight", false, "Anything other than 'gross' blocks a new weighing."),
            new GatePassFieldRow("Warnings", "Warnings", false, "Texts explaining why a Gate Pass is not ready."),
            new GatePassFieldRow("State", "State", false, "Compared with the allowed states below (blank = not used).")
        };

        Collection = new GatePassPostMappingEditor("Collection", GatePassDocumentKind.Collection);
        Dispatch = new GatePassPostMappingEditor("Dispatch", GatePassDocumentKind.Dispatch);

        foreach (var node in Endpoints.Cast<GatePassEditableNode>().Concat(GetFields).Append(Collection).Append(Dispatch))
            node.Edited += OnChildEdited;

        FlowRules.CollectionChanged += OnFlowRulesChanged;
        Load(GatePassConfiguration.Default());
    }

    public IReadOnlyList<GatePassEndpointRow> Endpoints { get; }
    public IReadOnlyList<GatePassFieldRow> GetFields { get; }
    public GatePassPostMappingEditor Collection { get; }
    public GatePassPostMappingEditor Dispatch { get; }
    public ObservableCollection<GatePassFlowRuleRow> FlowRules { get; } = new();

    public int TimeoutSeconds { get => _timeoutSeconds; set => SetProperty(ref _timeoutSeconds, value); }
    public string LookupVehicleParameter { get => _lookupVehicleParameter; set => SetProperty(ref _lookupVehicleParameter, value ?? string.Empty); }
    public string RecordSelectionParameter { get => _recordSelectionParameter; set => SetProperty(ref _recordSelectionParameter, value ?? string.Empty); }
    public string DispatchRecordsGatePassParameter { get => _dispatchRecordsGatePassParameter; set => SetProperty(ref _dispatchRecordsGatePassParameter, value ?? string.Empty); }
    public string RootPath { get => _rootPath; set => SetProperty(ref _rootPath, value ?? string.Empty); }
    public string RecordsPath { get => _recordsPath; set => SetProperty(ref _recordsPath, value ?? string.Empty); }
    public string RecordItemNumberPath { get => _recordItemNumberPath; set => SetProperty(ref _recordItemNumberPath, value ?? string.Empty); }
    public string RecordItemStatePath { get => _recordItemStatePath; set => SetProperty(ref _recordItemStatePath, value ?? string.Empty); }

    /// <summary>Record states that can take a first weight, comma separated (dispatch records listed with select_record).</summary>
    public string SelectableRecordStatesText { get => _selectableRecordStatesText; set => SetProperty(ref _selectableRecordStatesText, value ?? string.Empty); }

    /// <summary>States that make a Gate Pass usable, comma separated. Blank means every state is accepted.</summary>
    public string AllowedStatesText { get => _allowedStatesText; set => SetProperty(ref _allowedStatesText, value ?? string.Empty); }

    public bool HasDispatchRule =>
        FlowRules.Any(x => string.Equals(x.Document, GatePassDocumentKind.Dispatch, StringComparison.Ordinal));

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        if (_loading)
            RaiseWithoutEdit(propertyName ?? string.Empty);
        else
            base.OnPropertyChanged(propertyName);
    }

    // ---------------------------------------------------------------- load / build

    /// <summary>Copies <paramref name="source"/> into the editor. The source object is never kept or changed.</summary>
    public void Load(GatePassConfiguration source)
    {
        ArgumentNullException.ThrowIfNull(source);

        _loading = true;
        try
        {
            _baseline = source.Clone();
            var c = _baseline;

            TimeoutSeconds = c.TimeoutSeconds;
            Fill(_ping, c.Endpoints.Ping);
            Fill(_lookup, c.Endpoints.Lookup);
            Fill(_collectionGross, c.Endpoints.CollectionGross);
            Fill(_collectionTare, c.Endpoints.CollectionTare);
            Fill(_dispatchGross, c.Endpoints.DispatchGross);
            Fill(_dispatchTare, c.Endpoints.DispatchTare);
            Fill(_dispatchRecords, c.Endpoints.DispatchRecords);

            LookupVehicleParameter = c.LookupVehicleParameter;
            RecordSelectionParameter = c.RecordSelectionParameter;
            DispatchRecordsGatePassParameter = c.DispatchRecordsGatePassParameter;

            var get = c.Get;
            SetPath("VehicleNumber", get.VehicleNumber);
            SetPath("GatePassNumber", get.GatePassNumber);
            SetPath("DriverName", get.DriverName);
            SetPath("SupplierName", get.SupplierName);
            SetPath("Material", get.Material);
            SetPath("ErpFlow", get.ErpFlow);
            SetPath("OperationCode", get.OperationCode);
            SetPath("TransferNumber", get.TransferNumber);
            SetPath("ErpRecordNumber", get.ErpRecordNumber);
            SetPath("ReadyToWeigh", get.ReadyToWeigh);
            SetPath("NextWeight", get.NextWeight);
            SetPath("Warnings", get.Warnings);
            SetPath("State", get.State);
            RootPath = get.RootPath;
            RecordsPath = get.RecordsPath;
            RecordItemNumberPath = get.RecordItemNumberPath;
            RecordItemStatePath = get.RecordItemStatePath;
            SelectableRecordStatesText = string.Join(", ", get.SelectableRecordStates);
            AllowedStatesText = string.Join(", ", get.AllowedStates);

            Collection.Load(c.Collection);
            Dispatch.Load(c.Dispatch);

            foreach (var row in FlowRules)
                Detach(row);
            FlowRules.Clear();
            foreach (var rule in c.FlowRules)
                AddRow(new GatePassFlowRuleRow
                {
                    Flow = rule.Flow,
                    OperationCode = rule.OperationCode,
                    Document = rule.Document,
                    Direction = rule.Direction
                });

            RefreshRequirements();
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Builds a NEW configuration from what is on screen (values trimmed; nothing is validated here).</summary>
    public GatePassConfiguration ToConfiguration()
    {
        var config = _baseline.Clone();

        config.TimeoutSeconds = TimeoutSeconds;
        config.Endpoints = new GatePassEndpointSet
        {
            Ping = ToEndpoint(_ping),
            Lookup = ToEndpoint(_lookup),
            CollectionGross = ToEndpoint(_collectionGross),
            CollectionTare = ToEndpoint(_collectionTare),
            DispatchGross = ToEndpoint(_dispatchGross),
            DispatchTare = ToEndpoint(_dispatchTare),
            DispatchRecords = ToEndpoint(_dispatchRecords)
        };

        config.LookupVehicleParameter = LookupVehicleParameter.Trim();
        config.RecordSelectionParameter = RecordSelectionParameter.Trim();
        config.DispatchRecordsGatePassParameter = DispatchRecordsGatePassParameter.Trim();

        config.Get = new GatePassGetMapping
        {
            VehicleNumber = PathOf("VehicleNumber"),
            GatePassNumber = PathOf("GatePassNumber"),
            DriverName = PathOf("DriverName"),
            SupplierName = PathOf("SupplierName"),
            Material = PathOf("Material"),
            ErpFlow = PathOf("ErpFlow"),
            OperationCode = PathOf("OperationCode"),
            TransferNumber = PathOf("TransferNumber"),
            ErpRecordNumber = PathOf("ErpRecordNumber"),
            ReadyToWeigh = PathOf("ReadyToWeigh"),
            NextWeight = PathOf("NextWeight"),
            Warnings = PathOf("Warnings"),
            State = PathOf("State"),
            RootPath = RootPath.Trim(),
            RecordsPath = RecordsPath.Trim(),
            RecordItemNumberPath = RecordItemNumberPath.Trim(),
            RecordItemStatePath = RecordItemStatePath.Trim(),
            SelectableRecordStates = ParseAllowedStates(SelectableRecordStatesText),
            AllowedStates = ParseAllowedStates(AllowedStatesText)
        };

        config.Collection = Collection.ToMapping();
        config.Dispatch = Dispatch.ToMapping();

        config.FlowRules = FlowRules
            .Select(x => new GatePassFlowRule(
                x.Flow.Trim(),
                x.OperationCode.Trim(),
                x.Document.Trim(),
                x.Direction.Trim().ToUpperInvariant()))
            .ToList();

        return config;
    }

    public static List<string> ParseAllowedStates(string? text) =>
        (text ?? string.Empty)
            .Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    // ---------------------------------------------------------------- flow rules

    public GatePassFlowRuleRow AddRule()
    {
        var row = new GatePassFlowRuleRow();
        FlowRules.Add(row);
        return row;
    }

    public bool RemoveRule(GatePassFlowRuleRow? row) => row is not null && FlowRules.Remove(row);

    /// <summary>
    /// Puts the endpoints, field maps and IN/OUT rules back to the built-in defaults. The connection timeout, retry policy and
    /// response conventions that are not part of the mapping are kept.
    /// </summary>
    public void ResetMappingToDefaults()
    {
        var defaults = GatePassConfiguration.Default();
        defaults.TimeoutSeconds = TimeoutSeconds;
        defaults.Retry = _baseline.Retry;
        defaults.Responses = _baseline.Responses;
        defaults.SchemaVersion = _baseline.SchemaVersion;

        Load(defaults);
        RaiseEdited();
    }

    // ---------------------------------------------------------------- live examples

    /// <summary>
    /// Gross and tare bodies for the mapping on screen, made with the same engine that builds the real requests and sample
    /// values. A mapping that cannot produce a body yields an "invalid: ..." text, never an exception.
    /// </summary>
    public GatePassPostExamples BuildPostExamples(DateTime? nowLocal = null)
    {
        var now = nowLocal ?? DateTime.Now;
        GatePassConfiguration config;
        IReadOnlyList<string> errors;
        try
        {
            config = ToConfiguration();
            errors = GatePassConfigurationValidator.Validate(config);
        }
        catch (Exception ex)
        {
            var text = "invalid: " + ex.Message;
            return new GatePassPostExamples(text, text, text, text);
        }

        return new GatePassPostExamples(
            Example(config, errors, GatePassDocumentKind.Collection, gross: true, now),
            Example(config, errors, GatePassDocumentKind.Collection, gross: false, now),
            Example(config, errors, GatePassDocumentKind.Dispatch, gross: true, now),
            Example(config, errors, GatePassDocumentKind.Dispatch, gross: false, now));
    }

    private static string Example(
        GatePassConfiguration config,
        IReadOnlyList<string> errors,
        string documentKind,
        bool gross,
        DateTime now)
    {
        var side = gross ? "gross" : "tare";
        var problem = errors.FirstOrDefault(x =>
            x.StartsWith($"{documentKind} POST: {side}", StringComparison.Ordinal) ||
            x.StartsWith($"{documentKind} {side} payload", StringComparison.Ordinal));

        if (problem is not null)
            return "invalid: " + problem;

        try
        {
            return gross
                ? GatePassMappingEngine.BuildGrossPayload(config, documentKind, "GP/2026/00123", 9000.5m, "REC/2026/00045", now)
                : GatePassMappingEngine.BuildTarePayload(config, documentKind, "REC/2026/00045", 4000m, "GP/2026/00123", now);
        }
        catch (Exception ex)
        {
            return "invalid: " + ex.Message;
        }
    }

    // ---------------------------------------------------------------- internals

    private static void Fill(GatePassEndpointRow row, GatePassEndpoint endpoint)
    {
        row.Path = endpoint.Path;
        row.Method = endpoint.Method;
    }

    private static GatePassEndpoint ToEndpoint(GatePassEndpointRow row) =>
        new(row.Path.Trim(), row.Method.Trim().ToUpperInvariant());

    private GatePassFieldRow Field(string key) => GetFields.First(x => x.Key == key);
    private void SetPath(string key, string? value) => Field(key).Path = value ?? string.Empty;
    private string PathOf(string key) => Field(key).Path.Trim();

    private void AddRow(GatePassFlowRuleRow row) => FlowRules.Add(row);

    private void OnChildEdited()
    {
        if (!_loading)
            RaiseEdited();
    }

    private void OnFlowRulesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (GatePassFlowRuleRow row in e.OldItems)
                Detach(row);

        if (e.NewItems is not null)
            foreach (GatePassFlowRuleRow row in e.NewItems)
            {
                Detach(row);
                row.Edited += OnChildEdited;
                row.PropertyChanged += OnRulePropertyChanged;
            }

        RefreshRequirements();
        if (!_loading)
            RaiseEdited();
    }

    private void Detach(GatePassFlowRuleRow row)
    {
        row.Edited -= OnChildEdited;
        row.PropertyChanged -= OnRulePropertyChanged;
    }

    private void OnRulePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GatePassFlowRuleRow.Document))
            RefreshRequirements();
    }

    private void RefreshRequirements()
    {
        var dispatch = HasDispatchRule;
        Field("ReadyToWeigh").SetRequired(dispatch);
        RaiseWithoutEdit(nameof(HasDispatchRule));
    }
}
