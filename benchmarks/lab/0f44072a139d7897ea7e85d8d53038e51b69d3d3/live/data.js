window.BENCHMARK_DATA = {
  "lastUpdate": 1797004176804,
  "repoUrl": "https://github.com/AzureAD/microsoft-identity-web",
  "entries": {
    "Live-windows2022-net8": [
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
        "date": 1797004175954,
        "tool": "benchmarkdotnet",
        "benches": [
          {
            "name": "Benchmarks.TokenAcquisitionBenchmark.CreateAuthorizationHeaderAsync",
            "value": 29352.88443729795,
            "unit": "ns",
            "range": "± 8604.695762148636"
          },
          {
            "name": "Benchmarks.TokenAcquisitionBenchmark.GetTokenAcquirerAsync",
            "value": 24580.027961730957,
            "unit": "ns",
            "range": "± 260.77336998192254"
          }
        ]
      }
    ]
  }
}