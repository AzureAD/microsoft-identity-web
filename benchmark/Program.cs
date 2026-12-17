// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using BenchmarkDotNet.Configs;
using BenchmarkDotNet.ConsoleArguments;
using BenchmarkDotNet.ConsoleArguments.ListBenchmarks;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using Benchmarks;

namespace daemon_console
{
    class Program
    {
        static int Main(string[] args)
        {
            // StepthroughValidateBenchmarks();
#if DEBUG
            var benchmarkConfig = ManualConfig.Union(DefaultConfig.Instance, new DebugInProcessConfig()); // Allows debugging into benchmarks
#else
            var benchmarkConfig = ManualConfig.Union(DefaultConfig.Instance, new BenchmarkConfig());
#endif
            Summary[] summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, benchmarkConfig).ToArray();
            if (summaries.Length == 0)
            {
                var logger = new AccumulationLogger();
                var (success, _, options) = ConfigParser.Parse(args, logger, benchmarkConfig);
                if (success && (options.PrintInformation || options.ListBenchmarkCaseMode != ListBenchmarkCaseMode.Disabled))
                {
                    return 0;
                }

                if (!success)
                {
                    // ConfigParser expands response files but hides help/version result types.
                    string output = logger.GetLog();
                    foreach (string option in new[] { "--help", "--version" })
                    {
                        logger.ClearLog();
                        ConfigParser.Parse([option], logger, benchmarkConfig);
                        if (string.Equals(output, logger.GetLog(), StringComparison.Ordinal))
                        {
                            return 0;
                        }
                    }
                }
            }

            return GetExitCode(summaries);
        }

        private static int GetExitCode(Summary[] summaries)
        {
            return summaries.Length > 0
                && summaries.All(summary => !summary.HasCriticalValidationErrors
                    && summary.Reports.Length > 0
                    && summary.Reports.All(report => report.Success))
                ? 0
                : 1;
        }
    }
}
