using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Transactions.Services;

public sealed class TransactionOutputJobService : ITransactionOutputJobService
{
    private readonly ITicketPrintJobRepository _ticketPrintJobRepository;
    private readonly IPdfGenerationJobRepository _pdfGenerationJobRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IDateTimeProvider _dateTimeProvider;

    public TransactionOutputJobService(
        ITicketPrintJobRepository ticketPrintJobRepository,
        IPdfGenerationJobRepository pdfGenerationJobRepository,
        IUnitOfWork unitOfWork,
        IDateTimeProvider? dateTimeProvider = null)
    {
        _ticketPrintJobRepository = ticketPrintJobRepository;
        _pdfGenerationJobRepository = pdfGenerationJobRepository;
        _unitOfWork = unitOfWork;
        _dateTimeProvider = dateTimeProvider ?? ApplicationDateTimeProvider.Instance;
    }

    private sealed class ApplicationDateTimeProvider : IDateTimeProvider
    {
        public static readonly ApplicationDateTimeProvider Instance = new();

        private ApplicationDateTimeProvider()
        {
        }

        public DateTime Now => DateTime.Now;

        public DateTime UtcNow => DateTime.Now;
    }

    public async Task<Result> EnqueueTicketPrintAsync(
        WeighTransaction transaction,
        TicketPrintLayout layout,
        TicketPrintJobSource source,
        int? requestedByUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        var existing = await _ticketPrintJobRepository.GetActiveAsync(
            transaction.Id,
            layout,
            source,
            cancellationToken);

        if (existing is not null)
        {
            global::System.Diagnostics.Trace.TraceInformation(
                "TruckMate.Printing | Existing active ticket print job reused | Transaction={0}, Layout={1}, Source={2}",
                transaction.TransactionNumber,
                layout,
                source);

            return Result.Success();
        }

        await _ticketPrintJobRepository.AddAsync(
            new TicketPrintJob(
                transaction.Id,
                transaction.TransactionNumber,
                layout,
                source,
                requestedByUserId,
                createdAt: _dateTimeProvider.Now),
            cancellationToken);

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        global::System.Diagnostics.Trace.TraceInformation(
            "TruckMate.Printing | Ticket print job created | Transaction={0}, Layout={1}, Source={2}, RequestedByUserId={3}",
            transaction.TransactionNumber,
            layout,
            source,
            requestedByUserId);

        return Result.Success();
    }

    public async Task<Result> EnqueuePdfGenerationAsync(
        WeighTransaction transaction,
        PdfVersionType versionType,
        int? requestedByUserId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        var existing = await _pdfGenerationJobRepository.GetActiveAsync(
            transaction.Id,
            versionType,
            cancellationToken);

        if (existing is not null)
            return Result.Success();

        await _pdfGenerationJobRepository.AddAsync(
            new PdfGenerationJob(
                transaction.Id,
                transaction.TransactionNumber,
                versionType,
                requestedByUserId,
                createdAt: _dateTimeProvider.Now),
            cancellationToken);

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
