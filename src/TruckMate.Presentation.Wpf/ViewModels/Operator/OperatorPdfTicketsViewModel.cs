using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

public sealed class OperatorPdfTicketsViewModel : ViewModelBase
{
    private readonly TransactionApplicationService _transactionService;
    private readonly IExceptionLogger _exceptionLogger;

    private string _vehicleNumber = string.Empty;
    private TransactionStatus? _selectedStatus;
    private WeighTransactionDto? _selectedTransaction;
    private PdfTicketListItem? _selectedPdfTicket;

    public string VehicleNumber
    {
        get => _vehicleNumber;
        set => SetProperty(ref _vehicleNumber, value);
    }

    public TransactionStatus? SelectedStatus
    {
        get => _selectedStatus;
        set => SetProperty(ref _selectedStatus, value);
    }

    public WeighTransactionDto? SelectedTransaction
    {
        get => _selectedTransaction;
        set => SetProperty(ref _selectedTransaction, value);
    }

    public PdfTicketListItem? SelectedPdfTicket
    {
        get => _selectedPdfTicket;
        set => SetProperty(ref _selectedPdfTicket, value);
    }

    public ObservableCollection<TransactionStatus> StatusList { get; } =
        new(Enum.GetValues<TransactionStatus>());

    public ObservableCollection<WeighTransactionDto> Transactions { get; } = new();
    public ObservableCollection<PdfTicketListItem> PdfTickets { get; } = new();

    public AsyncRelayCommand SearchCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand OpenSelectedPdfCommand { get; }
    public RelayCommand OpenFirstPdfCommand { get; }
    public RelayCommand OpenFinalPdfCommand { get; }

    public OperatorPdfTicketsViewModel(
        TransactionApplicationService transactionService,
        IExceptionLogger exceptionLogger)
    {
        _transactionService = transactionService;
        _exceptionLogger = exceptionLogger;

        SearchCommand = new AsyncRelayCommand(SearchAsync);
        RefreshCommand = new AsyncRelayCommand(LoadLatestPdfTicketsAsync);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        OpenSelectedPdfCommand = new RelayCommand(OpenSelectedPdf);
        OpenFirstPdfCommand = new RelayCommand(OpenFirstPdf);
        OpenFinalPdfCommand = new RelayCommand(OpenFinalPdf);
    }

    public async Task InitializeAsync()
    {
        await LoadLatestPdfTicketsAsync();
    }

    private async Task SearchAsync()
    {
        Transactions.Clear();
        PdfTickets.Clear();

        var results = await _transactionService.SearchAsync(VehicleNumber, SelectedStatus);

        foreach (var item in results)
        {
            Transactions.Add(item);

            foreach (var pdf in item.PdfLogs.OrderByDescending(x => x.Id))
            {
                PdfTickets.Add(new PdfTicketListItem
                {
                    TransactionNumber = item.TransactionNumber,
                    VehicleNumber = item.VehicleNumber,
                    FilePath = pdf.FilePath,
                    FileName = Path.GetFileName(pdf.FilePath),
                    //CreatedOn = pdf.GeneratedAtUtc
                });
            }
        }
    }

    private async Task LoadLatestPdfTicketsAsync()
    {
        PdfTickets.Clear();

        // "Latest" list: only the newest rows are read (limit applied in SQL), never the whole history.
        var results = await _transactionService.SearchAsync(string.Empty, null, CancellationToken.None, take: 50);

        foreach (var item in results.OrderByDescending(x => x.Id))
        {
            foreach (var pdf in item.PdfLogs.OrderByDescending(x => x.Id))
            {
                PdfTickets.Add(new PdfTicketListItem
                {
                    TransactionNumber = item.TransactionNumber,
                    VehicleNumber = item.VehicleNumber,
                    FilePath = pdf.FilePath,
                    FileName = Path.GetFileName(pdf.FilePath),
                    //CreatedOn = pdf.GeneratedAtUtc
                });
            }
        }
    }

    private void OpenFolder()
    {
        try
        {
            var firstPath = PdfTickets
                .Select(x => x.FilePath)
                .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));

            if (string.IsNullOrWhiteSpace(firstPath))
            {
                MessageBox.Show("No PDF folder is available yet.");
                return;
            }

            var folder = Path.GetDirectoryName(firstPath);
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                MessageBox.Show("PDF folder not found.");
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _ = LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Operator PDF folder open failed",
                nameof(OpenFolder));
            MessageBox.Show("Unable to open folder. The error was logged.");
        }
    }

    private void OpenSelectedPdf()
    {
        if (SelectedPdfTicket is null)
        {
            MessageBox.Show("Select a PDF row.");
            return;
        }

        OpenFile(SelectedPdfTicket.FilePath);
    }

    private void OpenFirstPdf()
    {
        if (SelectedTransaction is null)
        {
            MessageBox.Show("Select a transaction.");
            return;
        }

        var pdf = SelectedTransaction.PdfLogs
            .FirstOrDefault(x => x.VersionType == PdfVersionType.FirstWeightSlip);

        if (pdf is null)
        {
            MessageBox.Show("First-weight PDF not available.");
            return;
        }

        OpenFile(pdf.FilePath);
    }

    private void OpenFinalPdf()
    {
        if (SelectedTransaction is null)
        {
            MessageBox.Show("Select a transaction.");
            return;
        }

        var pdf = SelectedTransaction.PdfLogs
            .FirstOrDefault(x => x.VersionType == PdfVersionType.FinalTicket);

        if (pdf is null)
        {
            MessageBox.Show("Final ticket PDF not available.");
            return;
        }

        OpenFile(pdf.FilePath);
    }

    private void OpenFile(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                MessageBox.Show("File not found.");
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _ = LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Operator PDF open failed",
                nameof(OpenFile),
                new ExceptionLogContext
                {
                    MethodName = nameof(OpenFile),
                    TransactionNumber = SelectedTransaction?.TransactionNumber,
                    VehicleNumber = SelectedTransaction?.VehicleNumber
                }.Add("PdfPath", path));
            MessageBox.Show("Unable to open PDF. The error was logged.");
        }
    }
}

public sealed class PdfTicketListItem
{
    public string TransactionNumber { get; init; } = string.Empty;
    public string VehicleNumber { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string FilePath { get; init; } = string.Empty;
    public DateTime CreatedOn { get; init; }
}


//using System.Collections.ObjectModel;
//using System.Diagnostics;
//using System.IO;
//using System.Linq;
//using System.Windows;
//using TruckMate.Application.Abstractions.System;
//using TruckMate.Application.DTOs.Transactions;
//using TruckMate.Application.Features.Transactions.Services;
//using TruckMate.Domain.Enums;
//using TruckMate.Presentation.Wpf.Common;

//namespace TruckMate.Presentation.Wpf.ViewModels.Operator;

//public sealed class OperatorPdfTicketsViewModel : ViewModelBase
//{
//    private readonly TransactionApplicationService _transactionService;
//    private readonly IExceptionLogger _exceptionLogger;

//    private string _vehicleNumber = string.Empty;
//    private TransactionStatus? _selectedStatus;
//    private WeighTransactionDto? _selectedTransaction;

//    public string VehicleNumber
//    {
//        get => _vehicleNumber;
//        set => SetProperty(ref _vehicleNumber, value);
//    }

//    public TransactionStatus? SelectedStatus
//    {
//        get => _selectedStatus;
//        set => SetProperty(ref _selectedStatus, value);
//    }

//    public WeighTransactionDto? SelectedTransaction
//    {
//        get => _selectedTransaction;
//        set => SetProperty(ref _selectedTransaction, value);
//    }

//    public ObservableCollection<TransactionStatus> StatusList { get; } =
//        new(Enum.GetValues<TransactionStatus>());

//    public ObservableCollection<WeighTransactionDto> Transactions { get; } = new();

//    public AsyncRelayCommand SearchCommand { get; }
//    public RelayCommand OpenFirstPdfCommand { get; }
//    public RelayCommand OpenFinalPdfCommand { get; }

//    public OperatorPdfTicketsViewModel(
//        TransactionApplicationService transactionService,
//        IExceptionLogger exceptionLogger)
//    {
//        _transactionService = transactionService;
//        _exceptionLogger = exceptionLogger;

//        SearchCommand = new AsyncRelayCommand(SearchAsync);
//        OpenFirstPdfCommand = new RelayCommand(OpenFirstPdf);
//        OpenFinalPdfCommand = new RelayCommand(OpenFinalPdf);
//    }

//    private async Task SearchAsync()
//    {
//        Transactions.Clear();

//        var results = await _transactionService.SearchAsync(VehicleNumber, SelectedStatus);

//        foreach (var item in results)
//        {
//            Transactions.Add(item);
//        }
//    }

//    private void OpenFirstPdf()
//    {
//        if (SelectedTransaction is null)
//        {
//            MessageBox.Show("Select a transaction.");
//            return;
//        }

//        var pdf = SelectedTransaction.PdfLogs
//            .FirstOrDefault(x => x.VersionType == PdfVersionType.FirstWeightSlip);

//        if (pdf is null)
//        {
//            MessageBox.Show("First-weight PDF not available.");
//            return;
//        }

//        OpenFile(pdf.FilePath);
//    }

//    private void OpenFinalPdf()
//    {
//        if (SelectedTransaction is null)
//        {
//            MessageBox.Show("Select a transaction.");
//            return;
//        }

//        var pdf = SelectedTransaction.PdfLogs
//            .FirstOrDefault(x => x.VersionType == PdfVersionType.FinalTicket);

//        if (pdf is null)
//        {
//            MessageBox.Show("Final ticket PDF not available.");
//            return;
//        }

//        OpenFile(pdf.FilePath);
//    }

//    private void OpenFile(string path)
//    {
//        try
//        {
//            if (!File.Exists(path))
//            {
//                MessageBox.Show("File not found.");
//                return;
//            }

//            Process.Start(new ProcessStartInfo
//            {
//                FileName = path,
//                UseShellExecute = true
//            });
//        }
//        catch (Exception ex)
//        {
//            _ = LogSafelyAsync(
//                _exceptionLogger,
//                ex,
//                "Operator PDF open failed",
//                nameof(OpenFile),
//                new ExceptionLogContext
//                {
//                    MethodName = nameof(OpenFile),
//                    TransactionNumber = SelectedTransaction?.TransactionNumber,
//                    VehicleNumber = SelectedTransaction?.VehicleNumber
//                }.Add("PdfPath", path));
//            MessageBox.Show("Unable to open PDF. The error was logged.");
//        }
//    }
//}
