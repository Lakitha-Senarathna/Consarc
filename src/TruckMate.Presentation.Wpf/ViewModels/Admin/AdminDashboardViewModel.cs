using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Admin;

public sealed class AdminDashboardViewModel : ViewModelBase
{
    private readonly IWeighTransactionRepository _weighTransactionRepository;
    private readonly IUserRepository _userRepository;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private int _totalTransactions;
    private int _pendingCount;
    private int _completedCount;
    private int _todayCount;
    private int _totalOperators;
    private bool _isInitialized;

    public int TotalTransactions
    {
        get => _totalTransactions;
        set => SetProperty(ref _totalTransactions, value);
    }

    public int PendingCount
    {
        get => _pendingCount;
        set => SetProperty(ref _pendingCount, value);
    }

    public int CompletedCount
    {
        get => _completedCount;
        set => SetProperty(ref _completedCount, value);
    }

    public int TodayCount
    {
        get => _todayCount;
        set => SetProperty(ref _todayCount, value);
    }

    public int TotalOperators
    {
        get => _totalOperators;
        set => SetProperty(ref _totalOperators, value);
    }

    public AsyncRelayCommand RefreshCommand { get; }

    public AdminDashboardViewModel(
        IWeighTransactionRepository weighTransactionRepository,
        IUserRepository userRepository)
    {
        _weighTransactionRepository = weighTransactionRepository;
        _userRepository = userRepository;

        RefreshCommand = new AsyncRelayCommand(LoadAsync);
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => LoadCoreAsync(skipIfInitialized: true);

    private Task LoadAsync() => LoadCoreAsync(skipIfInitialized: false);

    private async Task LoadCoreAsync(bool skipIfInitialized)
    {
        await _loadLock.WaitAsync();
        try
        {
            if (skipIfInitialized && _isInitialized)
                return;

            // Aggregate COUNT queries only: the dashboard never loads the transaction history.
            var allUsers = await _userRepository.GetAllAsync();
            var overall = await _weighTransactionRepository.CountByStatusAsync(DateTime.MinValue, DateTime.MaxValue);

            // The stored "Utc" columns hold local time (project convention), so the business day is the local day.
            var today = DateTime.Today;
            var todayCounts = await _weighTransactionRepository.CountByStatusAsync(today, today.AddDays(1));

            TotalTransactions = overall.Total;
            PendingCount = overall.Pending;
            CompletedCount = overall.Completed;
            TodayCount = todayCounts.Total;
            TotalOperators = allUsers.Count(x => x.RoleId == 4);
            _isInitialized = true;
        }
        finally
        {
            _loadLock.Release();
        }
    }
}
