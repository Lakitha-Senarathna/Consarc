using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Domain.Enums;
using TruckMate.Presentation.Wpf.Common;

namespace TruckMate.Presentation.Wpf.ViewModels.Admin;

public sealed class AdminPdfTicketsViewModel : ViewModelBase
{
    private readonly TransactionApplicationService _transactionService;
    private readonly IExceptionLogger _exceptionLogger;

    private string _vehicleNumber = string.Empty;
    private TransactionStatus? _selectedStatus;
    private WeighTransactionDto? _selectedTransaction;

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

    public ObservableCollection<TransactionStatus> StatusList { get; } =
        new(Enum.GetValues<TransactionStatus>());

    public ObservableCollection<WeighTransactionDto> Transactions { get; } = new();

    public WeighTransactionDto? SelectedTransaction
    {
        get => _selectedTransaction;
        set => SetProperty(ref _selectedTransaction, value);
    }

    public AsyncRelayCommand SearchCommand { get; }
    public RelayCommand OpenFirstPdfCommand { get; }
    public RelayCommand OpenFinalPdfCommand { get; }

    public AdminPdfTicketsViewModel(
        TransactionApplicationService transactionService,
        IExceptionLogger exceptionLogger)
    {
        _transactionService = transactionService;
        _exceptionLogger = exceptionLogger;

        SearchCommand = new AsyncRelayCommand(SearchAsync);
        OpenFirstPdfCommand = new RelayCommand(OpenFirstPdf);
        OpenFinalPdfCommand = new RelayCommand(OpenFinalPdf);
    }

    private async Task SearchAsync()
    {
        Transactions.Clear();

        var results = await _transactionService.SearchAsync(VehicleNumber, SelectedStatus);

        foreach (var item in results)
        {
            Transactions.Add(item);
        }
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
            MessageBox.Show("First weight PDF not available.");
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
            if (!System.IO.File.Exists(path))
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
        catch (System.Exception ex)
        {
            _ = LogSafelyAsync(
                _exceptionLogger,
                ex,
                "Admin PDF open failed",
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
