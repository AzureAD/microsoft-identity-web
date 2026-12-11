window.BENCHMARK_DATA = {
  "lastUpdate": 1797004145669,
  "repoUrl": "https://github.com/AzureAD/microsoft-identity-web",
  "entries": {
    "Offline-windows2022-net8": [
      {
        "commit": {
          "author": {
            "name": "Iarek Kovtunenko",
            "username": "iarekk",
            "email": "16271112+iarekk@users.noreply.github.com"
          },
          "committer": {
            "name": "Iarek Kovtunenko",
            "username": "iarekk",
            "email": "16271112+iarekk@users.noreply.github.com"
          },
          "id": "0f44072a139d7897ea7e85d8d53038e51b69d3d3",
          "message": "Replace custom perf storage with generic gh-pages benchmark history\n\nCo-authored-by: Copilot <223556219+Copilot@users.noreply.github.com>\n\nCopilot-Session: e749d63c-a12e-4bbd-a730-3d4a746bdb95",
          "timestamp": "2026-12-11T15:30:11Z",
          "url": "https://github.com/AzureAD/microsoft-identity-web/commit/0f44072a139d7897ea7e85d8d53038e51b69d3d3"
        },
        "date": 1797004145027,
        "tool": "benchmarkdotnet",
        "benches": [
          {
            "name": "Benchmarks.CredentialRecoveryBenchmark.CachedApplicationAfterFallbackAsync",
            "value": 563.031531231744,
            "unit": "ns",
            "range": "± 146.54235262861042"
          },
          {
            "name": "Benchmarks.CredentialRecoveryBenchmark.CachedTokenAfterFallbackAsync",
            "value": 24095.6477028983,
            "unit": "ns",
            "range": "± 325.5376872782237"
          },
          {
            "name": "Benchmarks.CredentialRecoveryBenchmark.ColdFallbackSelectionAsync",
            "value": 320155.23003472225,
            "unit": "ns",
            "range": "± 5377.300825889673"
          },
          {
            "name": "Benchmarks.CredentialRecoveryBenchmark.ColdSuccessfulSelectionAsync",
            "value": 155505.28254104874,
            "unit": "ns",
            "range": "± 4790.68006728423"
          },
          {
            "name": "Benchmarks.CredentialRecoveryBenchmark.RepeatedSelectionFailureAsync",
            "value": 268172.51068691036,
            "unit": "ns",
            "range": "± 55909.2531849544"
          }
        ]
      }
    ]
  }
}