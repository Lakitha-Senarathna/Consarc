using Xunit;

// All UI tests share one WPF dispatcher thread and the process-wide ANPR save gate, and several of them measure dispatcher
// traffic or latency. Running them one at a time keeps those measurements honest and the tests deterministic.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
