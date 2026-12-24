using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Anpr;
using TruckMate.Application.Features.Anpr.Services;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Admin;

/// <summary>
/// Admin page for the one ANPR setting an Admin may change: the Stale Plate Protection Duration. The camera address and
/// credentials stay Super Admin only. Saving applies at once (no restart, no reconnect).
/// </summary>
public sealed class AdminAnprProtectionViewModel : ViewModelBase
{
    private readonly AnprConfigurationService _service;
    private readonly IAnprEventLog _eventLog;

    private string _secondsText = AnprStalePlateProtection.DefaultSeconds.ToString(CultureInfo.InvariantCulture);
    private string _message = string.Empty;
    private string _messageKind = "Info";
    private bool _isBusy;

    public AdminAnprProtectionViewModel(AnprConfigurationService service, IAnprEventLog eventLog)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _eventLog = eventLog ?? throw new ArgumentNullException(nameof(eventLog));

        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy);
    }

    public AsyncRelayCommand SaveCommand { get; }

    public string RangeHint =>
        $"Between {AnprStalePlateProtection.MinSeconds} and {AnprStalePlateProtection.MaxSeconds} seconds (default {AnprStalePlateProtection.DefaultSeconds}).";

    public string SecondsText
    {
        get => _secondsText;
        set => SetProperty(ref _secondsText, value ?? string.Empty);
    }

    public string Message
    {
        get => _message;
        private set
        {
            if (SetProperty(ref _message, value))
                OnPropertyChanged(nameof(HasMessage));
        }
    }

    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);

    /// <summary>Info, Success or Error.</summary>
    public string MessageKind
    {
        get => _messageKind;
        private set => SetProperty(ref _messageKind, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
                SaveCommand.RaiseCanExecuteChanged();
        }
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _service.GetStalePlateProtectionSecondsAsync(cancellationToken);
            if (result.IsSuccess)
                SecondsText = result.Value.ToString(CultureInfo.InvariantCulture);
            else
                Show(result.Error ?? "The setting could not be loaded.", "Error");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _eventLog.Error("ANPR stale plate setting load failed", ex);
            Show("The setting could not be loaded. The error was logged.", "Error");
        }
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            Show(string.Empty, "Info");

            // Anything that is not a whole number is reported with the same friendly range message.
            var seconds = int.TryParse(SecondsText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : -1;

            var result = await _service.SaveStalePlateProtectionSecondsAsync(seconds, cancellationToken);
            if (!result.IsSuccess)
            {
                Show(result.Error ?? "The setting could not be saved.", "Error");
                return;
            }

            SecondsText = seconds.ToString(CultureInfo.InvariantCulture);
            Show($"Saved. Repeated detections of a vehicle that was just saved are ignored for {seconds} seconds. This applies immediately.", "Success");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _eventLog.Error("ANPR stale plate setting save failed", ex);
            Show("The setting could not be saved. The error was logged.", "Error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Show(string text, string kind)
    {
        MessageKind = kind;
        Message = text;
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;

        SaveCommand.Cancel();
        base.Dispose();
    }
}
