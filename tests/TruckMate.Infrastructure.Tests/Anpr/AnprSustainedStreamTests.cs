using System.Collections.Concurrent;
using System.Diagnostics;
using FluentAssertions;
using TruckMate.Application.Anpr;
using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Anpr;
using TruckMate.Infrastructure.Hardware.Indicator.State;

namespace TruckMate.Infrastructure.Tests.Anpr;

/// <summary>
/// Soak test: a camera that keeps sending events and pictures while connections are repeatedly cut. Meanwhile a stand-in for
/// the WPF UI thread and the live-weight (indicator) path run alongside, and the test proves they keep their pace and that
/// memory stays flat. This is a simulation: it says nothing about a physical camera.
/// </summary>
public sealed class AnprSustainedStreamTests
{
    /// <summary>A dedicated thread with a message queue, standing in for the WPF dispatcher.</summary>
    private sealed class UiPump : IDisposable
    {
        private readonly BlockingCollection<Action> _queue = new();
        private readonly Thread _thread;
        private int _maxDepth;

        public UiPump()
        {
            _thread = new Thread(() =>
            {
                foreach (var work in _queue.GetConsumingEnumerable())
                    work();
            })
            { IsBackground = true, Name = "FakeUi" };
            _thread.Start();
        }

        public int MaxDepth => Volatile.Read(ref _maxDepth);

        public void Post(Action work)
        {
            _queue.Add(work);
            var depth = _queue.Count;
            int seen;
            while (depth > (seen = Volatile.Read(ref _maxDepth)) && Interlocked.CompareExchange(ref _maxDepth, depth, seen) != seen)
            {
            }
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
            _thread.Join(2000);
        }
    }

    [Fact]
    public async Task SustainedEvents_WithDisconnectsAndReconnects_KeepUiAndWeighingResponsive_AndMemoryFlat()
    {
        var options = new AnprServiceOptions
        {
            ConnectTimeout = TimeSpan.FromSeconds(3),
            IdleTimeout = TimeSpan.FromSeconds(10),
            ReconnectDelays = new[] { TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(80) },
            JitterFraction = 0,
            MaxJitter = TimeSpan.Zero,
            StableConnectionThreshold = TimeSpan.FromMilliseconds(300),
            DuplicateWindow = TimeSpan.FromMilliseconds(20),
            MaxEventBytes = 64 * 1024
        };

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var memoryBefore = GC.GetTotalMemory(forceFullCollection: true);

        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        var harness = new AnprServiceHarness(options);
        using var pump = new UiPump();

        // "UI": every detected plate is posted to the pump, exactly like the real view model does with the dispatcher.
        var uiPlates = 0;
        harness.Service.PlateDetected += (_, _) => pump.Post(() => Interlocked.Increment(ref uiPlates));

        // "Weighing": the live indicator path, completely independent of ANPR, delivering readings to the same UI thread.
        var indicator = new IndicatorStateStore();
        var uiLatencies = new ConcurrentBag<double>();
        indicator.ReadingChanged += (_, reading) =>
        {
            var sentAt = reading.ReceivedAtUtc;
            pump.Post(() => uiLatencies.Add((DateTime.UtcNow - sentAt).TotalMilliseconds));
        };

        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(server));
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();

        using var run = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var token = run.Token;
        var maxListeners = 0;
        var tickLateness = new ConcurrentBag<double>();
        var readingsSent = 0;

        var plates = new[] { "WP-1234", "CP-5678", "NB-0001", "SP-4321", "UVA-9999", "NC-2468", "EP-1357" };

        var producer = Task.Run(async () =>
        {
            var n = 0;
            while (!token.IsCancellationRequested)
            {
                var plate = plates[(n / 3) % plates.Length]; // 3 duplicates in a row, then the next vehicle
                var bytes = AnprTestData.Concat(
                    AnprTestData.AnprEventWithPicture(plate, 2_000 + (n % 10) * 1_500),
                    n % 5 == 0 ? AnprTestData.XmlPart(AnprTestData.HeartbeatXml()) : Array.Empty<byte>());

                if (n % 11 == 0)
                    await server.BroadcastFragmentedAsync(bytes, 97, 0);
                else
                    await server.BroadcastAsync(bytes);

                n++;
                await Task.Delay(4);
            }
        });

        var dropper = Task.Run(async () =>
        {
            var random = new Random(99);
            while (!token.IsCancellationRequested)
            {
                try { await Task.Delay(random.Next(500, 900), token); } catch (OperationCanceledException) { break; }
                server.DropAllStreams();
            }
        });

        var indicatorFeed = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                indicator.SetReading(new IndicatorReading
                {
                    IndicatorType = IndicatorType.Unknown,
                    Weight = 12000 + readingsSent % 7,
                    DisplayWeight = "12000",
                    IsOnline = true,
                    IsStable = true,
                    HealthStatus = IndicatorHealthStatus.Online,
                    ReceivedAtUtc = DateTime.UtcNow
                });
                Interlocked.Increment(ref readingsSent);
                try { await Task.Delay(20, token); } catch (OperationCanceledException) { break; }
            }
        });

        var ticker = Task.Run(async () =>
        {
            var watch = Stopwatch.StartNew();
            while (!token.IsCancellationRequested)
            {
                var start = watch.Elapsed;
                try { await Task.Delay(10, token); } catch (OperationCanceledException) { break; }
                tickLateness.Add((watch.Elapsed - start).TotalMilliseconds - 10);
            }
        });

        var sampler = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                maxListeners = Math.Max(maxListeners, harness.Service.ActiveListenerCount);
                try { await Task.Delay(2, token); } catch (OperationCanceledException) { break; }
            }
        });

        await Task.WhenAll(producer, dropper, indicatorFeed, ticker, sampler);

        // Let the last events drain, then check the camera path.
        (await server.WaitForActiveStreamsAsync(1, 3000)).Should().BeTrue("the service must be reconnected after the last drop");
        var attempts = harness.Service.ConnectionAttempts;
        var published = harness.Service.PlatesPublished;
        var duplicates = harness.Service.DuplicatesSuppressed;

        await harness.DisposeAsync();
        await Task.Delay(100);

        // ---- the camera path did real work, through many disconnects --------------------------------------------
        attempts.Should().BeGreaterThan(5, "connections were cut roughly every 700 ms");
        published.Should().BeGreaterThan(30);
        duplicates.Should().BeGreaterThan(published, "most repeated reads of the same vehicle are suppressed");
        maxListeners.Should().Be(1, "never more than one listener, even across reconnects");
        uiPlates.Should().BeGreaterThan(0);

        // ---- weighing and UI stayed responsive ----------------------------------------------------------------
        var latencies = uiLatencies.OrderBy(x => x).ToArray();
        latencies.Length.Should().BeGreaterThan((int)(readingsSent * 0.9), "indicator readings keep flowing to the UI");
        latencies[(int)(latencies.Length * 0.99)].Should().BeLessThan(250, "p99 indicator-to-UI latency");
        latencies.Last().Should().BeLessThan(1000, "worst-case indicator-to-UI latency");
        pump.MaxDepth.Should().BeLessThan(100, "the UI queue never builds up");

        var lateness = tickLateness.OrderBy(x => x).ToArray();
        lateness[(int)(lateness.Length * 0.99)].Should().BeLessThan(250, "p99 scheduler lateness on the thread pool");
        lateness.Last().Should().BeLessThan(1000);

        // ---- cleanup and memory --------------------------------------------------------------------------------
        harness.Service.ActiveListenerCount.Should().Be(0);
        (await server.WaitForActiveStreamsAsync(0)).Should().BeTrue("no connection may outlive the service");

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var memoryAfter = GC.GetTotalMemory(forceFullCollection: true);
        (memoryAfter - memoryBefore).Should().BeLessThan(30L * 1024 * 1024, "streaming megabytes of events must not grow memory");
    }
}
