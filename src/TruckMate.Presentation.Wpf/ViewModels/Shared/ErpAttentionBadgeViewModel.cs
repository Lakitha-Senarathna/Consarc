using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.Shared;

/// <summary>
/// Compact, non-blocking "Odoo Sync" badge shown in the Operator and Admin headers. It only displays counts and
/// navigates; it never sends anything to the ERP and never opens a dialog.
/// </summary>
public sealed class ErpAttentionBadgeViewModel : ViewModelBase
{
    private readonly ErpQueueAttentionMonitor _monitor;
    private bool _isVisible;
    private bool _hasFailures;
    private string _badgeText = string.Empty;
    private string _detailText = string.Empty;

    public ErpAttentionBadgeViewModel(ErpQueueAttentionMonitor monitor, Action openQueue)
    {
        ArgumentNullException.ThrowIfNull(openQueue);
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));

        OpenCommand = new RelayCommand(openQueue);

        Apply(_monitor.Current);
        _monitor.Changed += OnMonitorChanged;
        _monitor.Attach();
    }

    public RelayCommand OpenCommand { get; }

    public bool IsVisible
    {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    /// <summary>True when something is permanently failed; the badge turns red instead of amber.</summary>
    public bool HasFailures
    {
        get => _hasFailures;
        private set => SetProperty(ref _hasFailures, value);
    }

    public string BadgeText
    {
        get => _badgeText;
        private set => SetProperty(ref _badgeText, value);
    }

    public string DetailText
    {
        get => _detailText;
        private set => SetProperty(ref _detailText, value);
    }

    private void OnMonitorChanged(object? sender, EventArgs e) => Apply(_monitor.Current);

    private void Apply(ErpQueueAttentionDto state)
    {
        IsVisible = state.HasNeedsAttention;
        HasFailures = state.HasPermanentFailures;
        BadgeText = state.HasPermanentFailures
            ? $"{state.BadgeText} • {state.PermanentFailedCount:N0} failed"
            : state.BadgeText;
        DetailText = state.HasNeedsAttention
            ? state.ToDisplayText() + " Click to open the ERP queue."
            : string.Empty;
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        _monitor.Changed -= OnMonitorChanged;
        _monitor.Detach();
        base.Dispose();
    }
}
