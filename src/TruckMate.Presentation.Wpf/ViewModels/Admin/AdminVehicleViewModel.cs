using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Admin;

public sealed class AdminVehicleViewModel : ViewModelBase
{
    private readonly IVehicleRepository _vehicleRepository;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    private string _searchRegistrationNumber = string.Empty;
    private VehicleRow? _selectedVehicle;
    private bool _isInitialized;

    public ObservableCollection<VehicleRow> Vehicles { get; } = new();

    public string SearchRegistrationNumber
    {
        get => _searchRegistrationNumber;
        set => SetProperty(ref _searchRegistrationNumber, value);
    }

    public VehicleRow? SelectedVehicle
    {
        get => _selectedVehicle;
        set => SetProperty(ref _selectedVehicle, value);
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand SearchCommand { get; }

    public AdminVehicleViewModel(IVehicleRepository vehicleRepository)
    {
        _vehicleRepository = vehicleRepository;

        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        SearchCommand = new AsyncRelayCommand(SearchAsync);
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

            var vehicles = await _vehicleRepository.GetActiveAsync();
            Vehicles.Clear();

            foreach (var vehicle in vehicles)
            {
                Vehicles.Add(new VehicleRow
                {
                    RegistrationNumber = vehicle.RegistrationNumber,
                    TransporterId = vehicle.TransporterId,
                    DefaultTareWeight = vehicle.DefaultTareWeight,
                    MinAllowedWeight = vehicle.MinAllowedWeight,
                    MaxAllowedWeight = vehicle.MaxAllowedWeight,
                    IsActive = vehicle.IsActive
                });
            }

            _isInitialized = true;
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private async Task SearchAsync()
    {
        if (string.IsNullOrWhiteSpace(SearchRegistrationNumber))
        {
            await LoadCoreAsync(skipIfInitialized: false);
            return;
        }

        await _loadLock.WaitAsync();
        try
        {
            Vehicles.Clear();

            var vehicle = await _vehicleRepository.GetByRegistrationNumberAsync(SearchRegistrationNumber);

            if (vehicle is null)
                return;

            Vehicles.Add(new VehicleRow
            {
                RegistrationNumber = vehicle.RegistrationNumber,
                TransporterId = vehicle.TransporterId,
                DefaultTareWeight = vehicle.DefaultTareWeight,
                MinAllowedWeight = vehicle.MinAllowedWeight,
                MaxAllowedWeight = vehicle.MaxAllowedWeight,
                IsActive = vehicle.IsActive
            });

            SelectedVehicle = Vehicles.FirstOrDefault();
        }
        finally
        {
            _loadLock.Release();
        }
    }
}

public sealed class VehicleRow : ViewModelBase
{
    private string _registrationNumber = string.Empty;
    private int? _transporterId;
    private decimal? _defaultTareWeight;
    private decimal _minAllowedWeight;
    private decimal _maxAllowedWeight;
    private bool _isActive;

    public string RegistrationNumber
    {
        get => _registrationNumber;
        set => SetProperty(ref _registrationNumber, value);
    }

    public int? TransporterId
    {
        get => _transporterId;
        set => SetProperty(ref _transporterId, value);
    }

    public decimal? DefaultTareWeight
    {
        get => _defaultTareWeight;
        set => SetProperty(ref _defaultTareWeight, value);
    }

    public decimal MinAllowedWeight
    {
        get => _minAllowedWeight;
        set => SetProperty(ref _minAllowedWeight, value);
    }

    public decimal MaxAllowedWeight
    {
        get => _maxAllowedWeight;
        set => SetProperty(ref _maxAllowedWeight, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}
