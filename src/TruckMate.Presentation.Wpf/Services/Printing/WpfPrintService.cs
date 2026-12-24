using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Printing;

namespace TruckMate.Presentation.Wpf.Services.Printing;

public sealed class WpfPrintService : IPrintService
{
    private static readonly TimeSpan PrinterDiscoveryTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PrintWriteTimeout = TimeSpan.FromSeconds(15);

    private readonly PrintLayoutOptions _layoutOptions;

    public WpfPrintService()
    {
        _layoutOptions = new PrintLayoutOptions
        {
            WidthCm = 21.6,
            HeightCm = 14.0
        };
    }

    public Task PrintTicketAsync(
        TicketPrintRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return RunStaAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var discoveryCts =
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            discoveryCts.CancelAfter(PrinterDiscoveryTimeout);

            using var queue = GetQueue(request.PreferredPrinterName, discoveryCts.Token);

            queue.Refresh();

            global::System.Diagnostics.Trace.TraceInformation(
                "TruckMate.Printing | WPF print dispatch | Document={0}, Layout={1}, PreferredPrinter={2}, ActualPrinter={3}, Status={4}",
                request.DocumentName,
                request.Layout,
                request.PreferredPrinterName ?? "<default>",
                queue.FullName,
                queue.QueueStatus);

            if (queue.QueueStatus.HasFlag(PrintQueueStatus.Offline) ||
                queue.QueueStatus.HasFlag(PrintQueueStatus.PaperProblem) ||
                queue.QueueStatus.HasFlag(PrintQueueStatus.Error))
            {
                throw new InvalidOperationException(
                    $"Printer '{queue.FullName}' is not ready: {queue.QueueStatus}.");
            }

            var fixedDocument = TicketPrintDocumentBuilder.Build(request, _layoutOptions);

            using var writeCts =
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            writeCts.CancelAfter(PrintWriteTimeout);
            writeCts.Token.ThrowIfCancellationRequested();

            var writer = PrintQueue.CreateXpsDocumentWriter(queue);

            // IMPORTANT:
            // Do not force PageMediaSize or PageOrientation here.
            // Some receipt / dot-matrix / custom ticket printer drivers scale the page badly.
            // The FixedPage size from TicketPrintDocumentBuilder controls the ticket size.
            writer.Write(fixedDocument.DocumentPaginator);

        }, cancellationToken, PrinterDiscoveryTimeout + PrintWriteTimeout + TimeSpan.FromSeconds(2));
    }

    private static PrintQueue GetQueue(
        string? preferredPrinterName,
        CancellationToken cancellationToken)
    {
        var server = new LocalPrintServer();

        if (!string.IsNullOrWhiteSpace(preferredPrinterName))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var namedQueue = server
                .GetPrintQueues()
                .FirstOrDefault(x =>
                    x.FullName.Equals(
                        preferredPrinterName,
                        StringComparison.OrdinalIgnoreCase));

            if (namedQueue is not null)
                return namedQueue;
        }

        return server.DefaultPrintQueue;
    }

    private static async Task RunStaAsync(
        Action action,
        CancellationToken cancellationToken,
        TimeSpan timeout)
    {
        var completion =
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                action();

                completion.TrySetResult();
            }
            catch (OperationCanceledException ex)
            {
                completion.TrySetCanceled(ex.CancellationToken);
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();

        var timeoutTask = Task.Delay(timeout, cancellationToken);
        var completed = await Task.WhenAny(completion.Task, timeoutTask);

        if (completed == timeoutTask)
        {
            throw new TimeoutException(
                $"Printing did not complete within {timeout.TotalSeconds:N0} seconds.");
        }

        await completion.Task;
    }
}





//using System.Printing;
//using System.Windows.Controls;
//using System.Windows;
//using System.Windows.Documents;
//using TruckMate.Application.Abstractions.Printing;
//using TruckMate.Application.Printing;

//namespace TruckMate.Presentation.Wpf.Services.Printing;

//public sealed class WpfPrintService : IPrintService
//{
//    private static readonly TimeSpan PrinterDiscoveryTimeout = TimeSpan.FromSeconds(5);
//    private static readonly TimeSpan PrintWriteTimeout = TimeSpan.FromSeconds(15);
//    private readonly PrintLayoutOptions _layoutOptions;

//    public WpfPrintService()
//    {
//        _layoutOptions = new PrintLayoutOptions();
//    }

//    public Task PrintTicketAsync(TicketPrintRequest request, CancellationToken cancellationToken = default)
//    {
//        ArgumentNullException.ThrowIfNull(request);

//        return RunStaAsync(() =>
//        {
//            cancellationToken.ThrowIfCancellationRequested();

//            using var discoveryCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
//            discoveryCts.CancelAfter(PrinterDiscoveryTimeout);

//            using var queue = GetQueue(request.PreferredPrinterName, discoveryCts.Token);
//            queue.Refresh();

//            global::System.Diagnostics.Trace.TraceInformation(
//                "TruckMate.Printing | WPF print dispatch | Document={0}, Layout={1}, PreferredPrinter={2}, ActualPrinter={3}, Status={4}",
//                request.DocumentName,
//                request.Layout,
//                request.PreferredPrinterName ?? "<default>",
//                queue.FullName,
//                queue.QueueStatus);

//            if (queue.QueueStatus.HasFlag(PrintQueueStatus.Offline) ||
//                queue.QueueStatus.HasFlag(PrintQueueStatus.PaperProblem) ||
//                queue.QueueStatus.HasFlag(PrintQueueStatus.Error))
//            {
//                throw new InvalidOperationException($"Printer '{queue.FullName}' is not ready: {queue.QueueStatus}.");
//            }

//            var fixedDocument = TicketPrintDocumentBuilder.Build(request, _layoutOptions);




//            using var writeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
//            writeCts.CancelAfter(PrintWriteTimeout);
//            writeCts.Token.ThrowIfCancellationRequested();

//            var printTicket = queue.DefaultPrintTicket;

//            // WPF printing uses 1/96 inch units, not millimeters.
//            const double dpi = 96.0;
//            const double cmToDip = dpi / 2.54;

//            printTicket.PageMediaSize = new PageMediaSize(
//                _layoutOptions.WidthCm * cmToDip,
//                _layoutOptions.HeightCm * cmToDip);

//            // Your ticket is wider than height: 21.6cm x 14cm.
//            printTicket.PageOrientation = PageOrientation.Landscape;

//            var writer = PrintQueue.CreateXpsDocumentWriter(queue);
//            writer.Write(fixedDocument.DocumentPaginator, printTicket);

//            //var writer = PrintQueue.CreateXpsDocumentWriter(queue);
//            //writer.Write(fixedDocument.DocumentPaginator);

//            //var previewWindow = new Window
//            //{
//            //    Title = "Print Preview",
//            //    Content = new DocumentViewer { Document = fixedDocument },
//            //    Width = 800,
//            //    Height = 900
//            //};

//            //previewWindow.ShowDialog();

//        }, cancellationToken, PrinterDiscoveryTimeout + PrintWriteTimeout + TimeSpan.FromSeconds(2));
//    }

//    private static PrintQueue GetQueue(string? preferredPrinterName, CancellationToken cancellationToken)
//    {
//        var server = new LocalPrintServer();

//        if (!string.IsNullOrWhiteSpace(preferredPrinterName))
//        {
//            cancellationToken.ThrowIfCancellationRequested();
//            var namedQueue = server.GetPrintQueues()
//                .FirstOrDefault(x => x.FullName.Equals(preferredPrinterName, StringComparison.OrdinalIgnoreCase));

//            if (namedQueue is not null)
//                return namedQueue;
//        }

//        return server.DefaultPrintQueue;
//    }

//    private static async Task RunStaAsync(
//        Action action,
//        CancellationToken cancellationToken,
//        TimeSpan timeout)
//    {
//        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

//        var thread = new Thread(() =>
//        {
//            try
//            {
//                cancellationToken.ThrowIfCancellationRequested();
//                action();
//                completion.TrySetResult();
//            }
//            catch (OperationCanceledException ex)
//            {
//                completion.TrySetCanceled(ex.CancellationToken);
//            }
//            catch (Exception ex)
//            {
//                completion.TrySetException(ex);
//            }
//        });

//        thread.SetApartmentState(ApartmentState.STA);
//        thread.IsBackground = true;
//        thread.Start();

//        var timeoutTask = Task.Delay(timeout, cancellationToken);
//        var completed = await Task.WhenAny(completion.Task, timeoutTask);

//        if (completed == timeoutTask)
//            throw new TimeoutException($"Printing did not complete within {timeout.TotalSeconds:N0} seconds.");

//        await completion.Task;
//    }
//}
