namespace NServiceBus.Benchmarks;

using BenchmarkDotNet.Running;

static class Program
{
    static void Main(string[] args) => BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
}