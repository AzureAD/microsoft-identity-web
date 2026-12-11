# Genuine BenchmarkDotNet fixture

`token-acquisition.bdn.json` is derived from the genuine
`Benchmarks.TokenAcquisitionBenchmark-report-full-compressed.json` artifact from
a hosted performance run, report title timestamp `20261209-170227`.

- Original report SHA-256:
  `765df7d6297d222095dab33ff73072fc6a48b81fa28ee40d3e9c23cc06456ade`
- Sanitized fixture SHA-256:
  `1ce86a9f244da3e6298cff6548ce0b9860415a2d08731735ced5eb90a60d4205`
- Sanitization: replace the report title with a descriptive fixture title;
  remove per-iteration `Measurements` and optional `Metrics`; serialize with
  sorted keys. Retain the original BDN host profile, identities, statistics
  (including original values), and memory diagnostics. No credentials,
  endpoints, certificate subjects, paths, or machine/user names are included.

The original artifact did not include this harness's checked runner manifest.
Its positive statistics are **not historical proof of successful completion**.
The tests use explicitly labeled offline provenance and a checked fixture-copy
process to exercise evidence/normalization contracts. They do not claim to
rerun benchmarks, certify that historical run, or validate live Kusto integration.

The full workflow, schema, and integration limitations are documented in
`docs\performance-results.md`.
