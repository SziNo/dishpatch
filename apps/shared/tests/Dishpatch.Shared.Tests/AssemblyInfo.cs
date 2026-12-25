using Xunit.Sdk;
using Xunit.v3;

// The tests read the process's standard output (the real log lines), so they run one by one.
[assembly: Parallelization(Mode = ParallelMode.None)]
