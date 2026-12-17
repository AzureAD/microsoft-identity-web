// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Runtime.InteropServices;
using System.Text;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Reports;

namespace Benchmarks;

/// <summary>Exports measured IdWeb caching results and a separate strategy comparison.</summary>
public sealed class TokenCacheStrategyExporter : IExporter
{
    /// <inheritdoc/>
    public string Name => nameof(TokenCacheStrategyExporter);

    /// <inheritdoc/>
    public void ExportToLog(Summary summary, ILogger logger)
    {
        if (ContainsStrategies(summary))
        {
            logger.WriteLine(LogKind.Default, CreateReport(summary));
        }
    }

    /// <inheritdoc/>
    public IEnumerable<string> ExportToFiles(Summary summary, ILogger consoleLogger)
    {
        if (ContainsStrategies(summary))
        {
            string path = Path.Combine(summary.ResultsDirectoryPath, "idweb-token-cache-strategies.md");
            File.WriteAllText(path, CreateReport(summary));
            yield return path;
        }
    }

    private static bool ContainsStrategies(Summary summary) =>
        summary.BenchmarksCases.Any(benchmark => benchmark.Descriptor.Type == typeof(TokenCacheStrategyBenchmarks));

    private static string CreateReport(Summary summary)
    {
        BenchmarkReport[] reports = summary.Reports
            .Where(report => report.BenchmarkCase.Descriptor.Type == typeof(TokenCacheStrategyBenchmarks)).ToArray();
        if (reports.Length == 0 || reports.Any(report => !report.Success || report.ResultStatistics is null))
        {
            throw new InvalidOperationException("Cannot report failed or unmeasured IdWeb cache strategies.");
        }

        Dictionary<string, string> jobs = reports.Select(report => report.BenchmarkCase.Job.DisplayInfo)
            .Distinct(StringComparer.Ordinal)
            .Select((job, index) => (Job: job, Label: FormattableString.Invariant($"J{index + 1}")))
            .ToDictionary(pair => pair.Job, pair => pair.Label, StringComparer.Ordinal);
        var groups = reports.GroupBy(report => (
            Scenario: report.BenchmarkCase.Descriptor.Categories.Single(),
            Tokens: (int)report.BenchmarkCase.Parameters.Items.Single(parameter =>
                parameter.Name == nameof(TokenCacheStrategyBenchmarks.TokensPerPartition)).Value,
            Job: report.BenchmarkCase.Job.DisplayInfo))
            .OrderBy(group => group.Key.Job, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Scenario, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Tokens).ToArray();
        var text = new StringBuilder();
        text.AppendLine("# IdWeb token cache strategy results");
        text.AppendLine();
        text.AppendLine(FormattableString.Invariant($"Environment: {RuntimeInformation.FrameworkDescription}; {RuntimeInformation.OSDescription}; {RuntimeInformation.ProcessArchitecture}."));
        text.AppendLine();
        text.AppendLine("All acquisitions use ITokenAcquisition.GetAuthenticationResultForAppAsync. External warm hits bypass IdWeb/MSAL; external misses/refreshes invoke IdWeb with MSAL's internal cache disabled.");
        text.AppendLine("JSON uses IdWeb's MsalMemoryTokenCacheProvider. Snapshot uses a benchmark-only IMsalTokenCacheProvider with MSAL snapshots. External uses a process-local concurrent result dictionary and a five-minute expiry margin.");
        text.AppendLine("One fixed client/authority, two tenant partitions, one scope per request, 3,000-character synthetic tokens; audience partitioning is not enabled. Cache fixtures and IdWeb service construction are outside timing.");
        text.AppendLine("WarmHit is a valid cached token. CacheMiss requests an absent scope. ExpiredRefresh replaces an expired app access token using client credentials, not a refresh-token grant.");
        text.AppendLine("Miss/refresh fixtures reset outside timing before each single-invocation iteration; those timings can be noisy. HTTP is mocked: no Entra, certificate, network, Redis, or disk latency is measured. This is single-threaded, without stampede protection.");
        text.AppendLine("Allocated bytes are per operation, not retained cache size. Results describe this machine/run, not performance guarantees. Raw BenchmarkDotNet reports contain job settings and sample distributions.");
        text.AppendLine();
        foreach (var job in jobs)
        {
            text.AppendLine(FormattableString.Invariant($"{job.Value}: `{job.Key}`"));
        }
        text.AppendLine();
        text.AppendLine("## Measured results");
        text.AppendLine();
        text.AppendLine("| Job | Scenario | Tokens/partition | Strategy | Mean (us) | StdDev (us) | Allocated (B/op) |");
        text.AppendLine("| --- | --- | ---: | --- | ---: | ---: | ---: |");
        foreach (var group in groups)
        {
            foreach (string strategy in new[] { "Json", "Snapshot", "External" })
            {
                BenchmarkReport? report = Find(group, strategy);
                if (report is not null)
                {
                    text.AppendLine(FormattableString.Invariant(
                        $"| {jobs[group.Key.Job]} | {group.Key.Scenario} | {group.Key.Tokens} | {strategy} | {report.ResultStatistics!.Mean / 1000:F4} | {report.ResultStatistics.StandardDeviation / 1000:F4} | {Allocated(report)} |"));
                }
            }
        }

        text.AppendLine();
        text.AppendLine("## Strategy comparison");
        text.AppendLine();
        text.AppendLine("Speedup = JSON mean / strategy mean (higher is better). Allocation ratio = strategy bytes / JSON bytes (lower is better). JSON is the 1.00x baseline. Ratios rounded to 0.00x do not mean zero allocation.");
        text.AppendLine("Only groups with all three strategies are compared; CLI-filtered partial selections still export their measured rows.");
        text.AppendLine();
        text.AppendLine("| Job | Scenario | Tokens/partition | JSON speedup | Snapshot speedup | External speedup | JSON allocation ratio | Snapshot allocation ratio | External allocation ratio |");
        text.AppendLine("| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var group in groups)
        {
            BenchmarkReport? json = Find(group, "Json");
            BenchmarkReport? snapshot = Find(group, "Snapshot");
            BenchmarkReport? external = Find(group, "External");
            if (json is not null && snapshot is not null && external is not null)
            {
                text.AppendLine(FormattableString.Invariant(
                    $"| {jobs[group.Key.Job]} | {group.Key.Scenario} | {group.Key.Tokens} | 1.00x | {json.ResultStatistics!.Mean / snapshot.ResultStatistics!.Mean:F2}x | {json.ResultStatistics.Mean / external.ResultStatistics!.Mean:F2}x | 1.00x | {(double)Allocated(snapshot) / Allocated(json):F2}x | {(double)Allocated(external) / Allocated(json):F2}x |"));
            }
        }
        return text.ToString();
    }

    private static BenchmarkReport? Find(IEnumerable<BenchmarkReport> reports, string strategy) =>
        reports.SingleOrDefault(report => report.BenchmarkCase.Descriptor.WorkloadMethod.Name.StartsWith(strategy, StringComparison.Ordinal));

    private static long Allocated(BenchmarkReport report) =>
        report.GcStats.GetBytesAllocatedPerOperation(report.BenchmarkCase)
            ?? throw new InvalidOperationException("The IdWeb cache comparison requires memory diagnostics.");
}
