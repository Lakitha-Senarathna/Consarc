using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.Services;

namespace TruckMate.Presentation.Wpf.Services;

/// <summary>
/// Single source of truth for the "Odoo Sync" attention notification, shared by the Operator and Admin shells.
/// <para>
/// It only reads a counts-only summary through <see cref="IErpSyncQueueService.GetAttentionAsync"/>; it never sends
/// anything to the ERP (the background worker is the only sender). Each refresh uses its own short-lived DI scope,
/// so no DbContext is held between refreshes.
/// </para>
/// <para>
/// Refresh triggers (no tight polling): when a shell attaches (login / window open), every 30 seconds while at least
/// one shell is attached, and on demand via <see cref="NotifyQueueChanged"/> (navigation, retry, regenerate, a
/// completed weighing).
/// </para>
/// </summary>
public sealed class ErpQueueAttentionMonitor : IDisposable
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IUserContext _userContext;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private DispatcherTimer? _timer;
    private int _attachedShells;
    private volatile bool _refreshAgain;
    private ErpQueueAttentionDto _current = ErpQueueAttentionDto.Empty;

    public ErpQueueAttentionMonitor(IServiceScopeFactory scopeFactory, IUserContext userContext)
    {
        _scopeFactory = scopeFactory;
        _userContext = userContext;
    }

    /// <summary>Latest known summary. Never null; <see cref="ErpQueueAttentionDto.Empty"/> until the first refresh.</summary>
    public ErpQueueAttentionDto Current => Volatile.Read(ref _current);

    /// <summary>Raised on the UI thread only when the summary actually changed.</summary>
    public event EventHandler? Changed;

    /// <summary>A shell (Operator/Admin window) starts showing the notification. Call from the UI thread.</summary>
    public void Attach()
    {
        if (Interlocked.Increment(ref _attachedShells) == 1)
        {
            _timer = new DispatcherTimer { Interval = RefreshInterval };
            _timer.Tick += OnTimerTick;
            _timer.Start();
        }

        NotifyQueueChanged();
    }

    /// <summary>A shell stopped showing the notification (window closed). Call from the UI thread.</summary>
    public void Detach()
    {
        if (Interlocked.Decrement(ref _attachedShells) <= 0)
        {
            _attachedShells = 0;
            StopTimer();
        }
    }

    /// <summary>Asks for a refresh without waiting; safe to call from any thread and any number of times.</summary>
    public void NotifyQueueChanged()
    {
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        // One refresh at a time. A request that arrives while one is running schedules exactly one more pass,
        // so the final state always reflects the latest change without queueing a refresh per request.
        if (!await _refreshGate.WaitAsync(0).ConfigureAwait(false))
        {
            _refreshAgain = true;
            return;
        }

        try
        {
            do
            {
                _refreshAgain = false;
                await RefreshCoreAsync(_shutdown.Token).ConfigureAwait(false);
            }
            while (_refreshAgain && !_shutdown.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // The notification is best effort: a database or ERP outage must never surface as a popup.
            Trace.TraceWarning("ERP attention refresh failed: " + ex.GetType().Name);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        if (!_userContext.GetCurrentUser().IsAuthenticated)
        {
            Publish(ErpQueueAttentionDto.Empty);
            return;
        }

        using var scope = _scopeFactory.CreateScope();
        var queueService = scope.ServiceProvider.GetRequiredService<IErpSyncQueueService>();
        var result = await queueService.GetAttentionAsync(cancellationToken).ConfigureAwait(false);

        // Not authorized (for example an Auditor) or a read failure: show nothing rather than a stale warning.
        Publish(result.IsSuccess && result.Value is not null ? result.Value : ErpQueueAttentionDto.Empty);
    }

    private void Publish(ErpQueueAttentionDto next)
    {
        var previous = Current;
        if (SameCounts(previous, next))
            return;

        Volatile.Write(ref _current, next);

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
            return;

        dispatcher.BeginInvoke(() => Changed?.Invoke(this, EventArgs.Empty));
    }

    private static bool SameCounts(ErpQueueAttentionDto a, ErpQueueAttentionDto b) =>
        a.PendingCount == b.PendingCount &&
        a.ProcessingCount == b.ProcessingCount &&
        a.StaleProcessingCount == b.StaleProcessingCount &&
        a.RetryableFailedCount == b.RetryableFailedCount &&
        a.PermanentFailedCount == b.PermanentFailedCount;

    private void OnTimerTick(object? sender, EventArgs e) => NotifyQueueChanged();

    private void StopTimer()
    {
        if (_timer is null)
            return;

        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        _timer = null;
    }

    public void Dispose()
    {
        _shutdown.Cancel();
        StopTimer();
        _shutdown.Dispose();
        _refreshGate.Dispose();
    }
}
