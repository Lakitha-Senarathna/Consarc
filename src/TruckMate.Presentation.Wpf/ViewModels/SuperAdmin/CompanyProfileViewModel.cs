using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Presentation.Wpf.Common;
using TruckMate.Presentation.Wpf.Services;

namespace TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;

public sealed class CompanyProfileViewModel : ViewModelBase
{
    private readonly CompanyProfileService _service;
    private readonly DialogService _dialogService;
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly CompanyProfileEditState _editState = new();

    private int _id;
    private string _name = string.Empty;
    private string _address = string.Empty;
    private string _contact = string.Empty;
    private string _headerText = string.Empty;
    private string _footerText = string.Empty;
    private string? _logoPath;
    private bool _isBusy;
    private bool _isSaving;

    public CompanyProfileViewModel(
        CompanyProfileService service,
        DialogService dialogService)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));

        LoadCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy && !IsSaving && _editState.CanSave);
        BrowseLogoCommand = new AsyncRelayCommand(BrowseLogoAsync, () => !IsBusy && !IsSaving);
    }

    public int Id
    {
        get => _id;
        set => SetProperty(ref _id, value);
    }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string Address
    {
        get => _address;
        set => SetProperty(ref _address, value);
    }

    public string Contact
    {
        get => _contact;
        set => SetProperty(ref _contact, value);
    }

    public string HeaderText
    {
        get => _headerText;
        set => SetProperty(ref _headerText, value);
    }

    public string FooterText
    {
        get => _footerText;
        set => SetProperty(ref _footerText, value);
    }

    public string? LogoPath
    {
        get => _logoPath;
        set => SetProperty(ref _logoPath, value);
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
                BrowseLogoCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsSaving
    {
        get => _isSaving;
        set
        {
            if (SetProperty(ref _isSaving, value))
            {
                LoadCommand.RaiseCanExecuteChanged();
                SaveCommand.RaiseCanExecuteChanged();
                BrowseLogoCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Loading / load-failed text shown on the page; empty when the profile is loaded.</summary>
    public string StatusMessage => _editState.StatusMessage;

    public AsyncRelayCommand LoadCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public AsyncRelayCommand BrowseLogoCommand { get; }

    public async Task LoadAsync()
    {
        if (!await _loadLock.WaitAsync(0))
            return;

        try
        {
            _editState.BeginLoad();
            RefreshEditState();
            IsBusy = true;

            await LoadCoreAsync();
            _editState.CompleteLoad();
        }
        catch (Exception ex)
        {
            // Save stays disabled: the form may not reflect what is stored.
            _editState.FailLoad();
            _dialogService.ShowError($"Failed to load company profile. {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            RefreshEditState();
            _loadLock.Release();
        }
    }

    public async Task SaveAsync()
    {
        if (!await _saveLock.WaitAsync(0))
            return;

        try
        {
            IsBusy = true;
            IsSaving = true;

            if (!_editState.CanSave)
            {
                _dialogService.ShowError("The company profile has not been loaded yet. Please wait or use Reload.");
                return;
            }

            if (string.IsNullOrWhiteSpace(Name))
            {
                _dialogService.ShowError("Company name is required.");
                return;
            }

            if (string.IsNullOrWhiteSpace(Address))
            {
                _dialogService.ShowError("Company address is required.");
                return;
            }

            var logoPath = string.IsNullOrWhiteSpace(LogoPath)
                ? null
                : LogoPath.Trim();

            if (!string.IsNullOrWhiteSpace(logoPath) &&
                (!IsAllowedLogoFile(logoPath) || !File.Exists(logoPath)))
            {
                _dialogService.ShowError("Company logo file was not found. Please select an existing PNG, JPG, JPEG, or BMP image file.");
                return;
            }

            var dto = CompanyProfileEditState.BuildSaveDto(Id, Name, Address, Contact, HeaderText, FooterText, logoPath);

            var result = await _service.SaveAsync(dto, CancellationToken.None);
            if (!result.IsSuccess)
            {
                _dialogService.ShowError(result.Error ?? "Failed to save company profile.");
                return;
            }

            _dialogService.ShowInfo("Company profile saved successfully.");

            try
            {
                // Refresh from the stored copy; a failed refresh must not report the (successful) save as failed.
                await LoadCoreAsync();
            }
            catch (Exception refreshEx)
            {
                System.Diagnostics.Trace.TraceError(refreshEx.ToString());
            }
        }
        catch (Exception ex)
        {
            _dialogService.ShowError($"Failed to save company profile. {ex.Message}");
        }
        finally
        {
            IsSaving = false;
            IsBusy = false;
            _saveLock.Release();
        }
    }

    private void RefreshEditState()
    {
        OnPropertyChanged(nameof(StatusMessage));
        SaveCommand.RaiseCanExecuteChanged();
    }

    private Task BrowseLogoAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select Company Logo",
            Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog() == true)
            LogoPath = dialog.FileName;

        return Task.CompletedTask;
    }

    private async Task LoadCoreAsync()
    {
        var data = await _service.GetAsync(CancellationToken.None);
        if (data is null)
        {
            Id = 0;
            Name = string.Empty;
            Address = string.Empty;
            Contact = string.Empty;
            HeaderText = string.Empty;
            FooterText = string.Empty;
            LogoPath = null;
            return;
        }

        Id = data.Id;
        Name = data.Name;
        Address = data.Address;
        Contact = data.Contact ?? string.Empty;
        HeaderText = data.HeaderText ?? string.Empty;
        FooterText = data.FooterText ?? string.Empty;
        LogoPath = data.LogoPath;
    }

    private static bool IsAllowedLogoFile(string path)
    {
        var extension = Path.GetExtension(path);

        return extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase);
    }
}
