# Changelog

All notable changes to this component are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/).
This component adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased](https://github.com/signalfx/splunk-otel-dotnet/compare/v1.19.0...HEAD)

### Added

- An SPDX software bill of materials (`sbom.spdx.json`) for each GitHub release.

### Changed

### Deprecated

### Removed

### Fixed

### Security

## [1.19.0](https://github.com/signalfx/splunk-otel-dotnet/compare/v1.18.0...v1.19.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.21.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.21.0).

### Added

- Experimental support for OpAMP remote configuration for
  Callgraph snapshot sampling interval.

### Changed

- OpAMP validates the CPU and Callgraph sampling intervals, memory sample limit,
  and Callgraph selection probability before applying a profiling update. When
  both profilers are enabled, the CPU interval must be a multiple of the
  Callgraph interval in the payload and at least twice as long. For invalid
  updates, the agent logs the reason, reports `Failed`, and keeps the active
  configuration.

### Removed

- The Zipkin trace exporter was removed. Deployments with
  `OTEL_TRACES_EXPORTER=zipkin` stop sending traces after the upgrade. Before
  upgrading, set `OTEL_TRACES_EXPORTER=otlp` and configure a destination that
  accepts OTLP traces.

### Security

- **Breaking change:** AlwaysOn CPU profiling requires a sampling interval of at
  least `1000` ms at startup and through OpAMP. At startup, values below the
  minimum use the default interval of `10000` ms before Callgraph alignment.

## [1.18.0](https://github.com/signalfx/splunk-otel-dotnet/compare/v1.18.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.20.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.20.0).

> [!WARNING]
> This release of the Splunk Distribution of OpenTelemetry .NET drops support
> for .NET 8 and .NET 9. Both reached end of support on November 10, 2026.
> Customers who want to continue instrumenting .NET 8 or .NET 9 services must use
> Splunk Distribution of OpenTelemetry .NET version 1.17.0 or less.
> Best effort support for Splunk Distribution of OpenTelemetry .NET is provided
> up to May 10, 2027 for the last versions of .NET 8 (version 8.0.34)
> or .NET 9 (version 9.0.23) only.

### Added

- Experimental support for OpAMP remote configuration for memory profiling.
- `linux/arm64` support in the .NET auto-instrumentation image for the
  OpenTelemetry Operator.
- Experimental support for OpAMP remote configuration for Callgraphs, including
  enabling or disabling Callgraphs and updating the trace selection probability.

## [1.17.0](https://github.com/signalfx/splunk-otel-dotnet/compare/v1.17.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.19.1](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.19.1).

This release includes all changes from following versions:

- [OpenTelemetry .NET Auto Instrumentation v1.19.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.19.0),
- [OpenTelemetry .NET Auto Instrumentation v1.18.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.10.0).

### Added

- Experimental support for OpAMP remote configuration for CPU profiling.

### Changed

- **Breaking change:** Span, span-event, and span-link attribute counts, span event
  counts, and span link counts now use the OpenTelemetry default of `128`, as
  required by GDI specification 1.10.0. Previously, counts were unlimited except
  for span links, which defaulted to `1000`.
  This mitigates resource exhaustion from unbounded telemetry collections;
  attributes, events, and links beyond their respective limits are dropped.
  To retain higher counts, explicitly configure the corresponding
  `OTEL_*_COUNT_LIMIT` variables. Existing explicit values are preserved.
  The following example restores the previous effective defaults, using
  `2147483647` for the previous .NET representation of unlimited counts:

  ```text
  OTEL_ATTRIBUTE_COUNT_LIMIT=2147483647
  OTEL_SPAN_ATTRIBUTE_COUNT_LIMIT=2147483647
  OTEL_SPAN_EVENT_COUNT_LIMIT=2147483647
  OTEL_SPAN_LINK_COUNT_LIMIT=1000
  OTEL_EVENT_ATTRIBUTE_COUNT_LIMIT=2147483647
  OTEL_LINK_ATTRIBUTE_COUNT_LIMIT=2147483647
  ```

  Higher limits increase memory usage and the risk of resource exhaustion;
  choose limits appropriate for your workload.

### Fixed

- Corrected the snapshot sampling interval key in OpAMP effective configuration
  reporting from `SPLUNK_SNAPSHOT_PROFILER_SAMPLING_INTERVAL` to
  `SPLUNK_SNAPSHOT_SAMPLING_INTERVAL`.

### Security

## [1.16.0](https://github.com/signalfx/splunk-otel-dotnet/compare/v1.16.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.17.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.17.0).

### Added

- GitHub artifact attestations for release assets.
- Immutable release and artifact attestation verification for the PowerShell
  installation and update commands and the shell installer. The GitHub CLI is
  required by default; use `-SkipReleaseVerification` with
  `Install-OpenTelemetryCore` or `Update-OpenTelemetryCore`, or set
  `SKIP_RELEASE_VERIFICATION=true` for the shell installer, to explicitly skip
  verification.
- Support for snapshot selection probability in the effective configuration.

## [1.15.0](https://github.com/signalfx/splunk-otel-dotnet/compare/v1.15.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.16.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.16.0).

### Added

- Experimental support for effective configuration reporting using OpAmp client.
- Distribution zip files contain `SPLUNK_VERSION` file. It contains the version
  and source reference of Splunk Distribution of OpenTelemetry .NET Automatic
  Instrumentation. `VERSION` file keeps the data for the upstream OpenTelemetry
  .NET Auto Instrumentation distribution.

### Changed

### Deprecated

### Removed

- `instrument.sh` no longer supports launching an application when the script
  is sourced (for example, `. ./instrument.sh <command>`). To launch an
  application, execute the script directly:
  `./instrument.sh <application_executable>`.

### Fixed

### Security

## [1.14.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.14.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.15.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.15.0).

This release includes all changes from [1.14.0-beta.1](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.12.0-beta.1)
release.

## [1.14.0-beta.1](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.14.0-beta.1)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.15.0-beta.1](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.15.0-beta.1).

### Changed

- Updated ingestion URL templates to replace `signalfx.com`
  endpoints with `observability.splunkcloud.com`.
- Updated snapshot profiling to make selection decisions from the trace ID
  instead of baggage propagation,
  with a default selection probability of `0.01` and supported range of `(0.0, 1.0]`.

## [1.13.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.13.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.14.1](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.14.1).

### Added

- Added support for AlwaysOn Profiling for CPU on .NET Framework x64.
- Added experimental support for snapshots collection on .NET Framework x64.
- Support for response header injection (`SPLUNK_TRACE_RESPONSE_HEADER_ENABLED`)
  configuration for ASP.NET and ASP.NET Core instrumentations via file-based configuration.

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.14.1`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.14.1).

## [1.12.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.12.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.13.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.13.0).

This release includes all changes from [1.12.0-beta.1](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.12.0-beta.1)
release.

### Added

- Experimental support for file-based configuration.

### Changed

- **Breaking change for 1.12.0-beta.1 users**. Environment variable
  `SPLUNK_SNAPSHOT_SELECTION_RATE` renamed to
  `SPLUNK_SNAPSHOT_SELECTION_PROBABILITY`.

### Deprecated

- Support for environment variable `OTEL_DOTNET_AUTO_OPENTRACING_ENABLED`
  is deprecated. If your application is still depending on legacy [OpenTracing](https://www.nuget.org/packages/OpenTracing)
  update it to use OpenTelemetry API.

## [1.12.0-beta.1](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.12.0-beta.1)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.13.0-beta.1](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.13.0-beta.1).

### Added

- Added support for environmental variable `SPLUNK_PROFILER_EXPORT_TIMEOUT`.
  It allows to set timeout in milliseconds. Default is `3000` ms.
- Added support for environmental variable `SPLUNK_PROFILER_MAX_MEMORY_SAMPLES`.
  It allows to set maximum memory samples collected per minute. The maximum
  value is 200. Default is `200`.
- Added support for environmental variable `SPLUNK_PROFILER_EXPORT_INTERVAL`.
  It allows to set export interval in milliseconds. The minimum value is `500` ms.
  Default is `500` ms.

- Added experimental support for snapshots collection.

## [1.11.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.11.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.12.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.12.0).

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.12.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.12.0).

## [1.10.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.10.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.11.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.11.0).

### Added

- Added a cmdlet to get the Splunk distribution version:
  - `Get-SplunkOpenTelemetryForDotNetVersion`

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.11.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.11.0).

## [1.9.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.9.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.10.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.10.0)
bringing changes also from [v1.10.0-beta.1](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.10.0-beta.1).

> [!WARNING]
> Version 1.9.0 of Splunk Distribution of OpenTelemetry .NET will no longer work
> with .NET 6 or .NET 7. .NET 6 reached End of Life on November 12, 2024
> and .NET 7 reached End of Life on May 14, 2024.
> Customers who want to continue instrumenting .NET 6 or .NET 7 services must use
> Splunk Distribution of OpenTelemetry .NET version 1.8.0 or less.
> Best effort support for Splunk Distribution of OpenTelemetry .NET is provided
> up to November 12, 2025 for the last versions of .NET 6 (version 6.0.36)
> or .NET 7 (version 7.0.20) only.

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.10.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.10.0).

## [1.8.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.8.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.9.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.9.0).

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.9.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.9.0).

## [1.7.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.7.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.8.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.8.0).

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.8.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.8.0).

## [1.6.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.6.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.7.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.7.0).

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.7.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.7.0).

## [1.5.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.5.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.6.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.6.0).

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.6.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.6.0).

## [1.4.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.4.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.4.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.4.0).

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.4.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.4.0).

## [1.3.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.3.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.3.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.3.0).

### Added

- Added support for AlwaysOn Profiling for CPU and memory allocation.

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.3.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.3.0).

## [1.2.1](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.2.1)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.2.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.2.0).
This release is being created to publish the corresponding Docker image.

### Added

- Workflow to publish Docker image.

## [1.2.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.2.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.2.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.2.0).

### Added

- Ability to update installation via PS module (`Splunk.OTel.DotNet.psm1`).

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
[`1.2.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.2.0).
- Updated value for following attributes:
  - `telemetry.distro.name` to `splunk-otel-dotnet`
  - `telemetry.distro.version` to current release version.

### Deprecated

- Deprecate `splunk.otel.version` attribute.

## [1.1.0](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.1.0)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.1.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.1.0).

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.1.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.1.0).

## [1.0.2](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.0.2)

This release is built on top of [OpenTelemetry .NET Auto Instrumentation v1.0.2](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.0.2).

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.0.2`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.0.2).

## [1.0.0-rc.3](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.0.0-rc.3)

This is a release candidate,
built on top of [OpenTelemetry .NET Auto Instrumentation v1.0.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.0.0).

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.0.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.0.0).

## [1.0.0-rc.2](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.0.0-rc.2)

This is a release candidate,
built on top of [OpenTelemetry .NET Auto Instrumentation v1.0.0-rc.2](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.0.0-rc.2).

### Added

- Added NuGet package `Splunk.OpenTelemetry.AutoInstrumentation`.

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.0.0-rc.2`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.0.0-rc.2).

## [1.0.0-rc.1](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v1.0.0-rc.1)

This is a release candidate,
built on top of [OpenTelemetry .NET Auto Instrumentation v1.0.0-rc.1](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.0.0-rc.1).

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`1.0.0-rc.1`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v1.0.0-rc.1).

## [0.2.0-beta.1](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v0.2.0-beta.1)

This is a beta release,
built on top of [OpenTelemetry .NET Auto Instrumentation v0.7.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v0.7.0).

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`0.7.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v0.7.0).

## [0.1.0-beta.1](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v0.1.0-beta.1)

This is a beta release,
built on top of [OpenTelemetry .NET Auto Instrumentation v0.6.0](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v0.6.0).

### Added

- .NET Framework settings can read configuration from Web.config and App.config
- Add `SPLUNK_REALM` configuration key to specify direct ingest realm.
- Add `SPLUNK_ACCESS_TOKEN` configuration key to authorize direct ingest.
- Add `SPLUNK_TRACE_RESPONSE_HEADER_ENABLED` configuration key
  to support Splunk RUM.

### Changed

- Updated [OpenTelemetry .NET Auto Instrumentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation):
  [`0.6.0`](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v0.6.0).

## [0.0.1-alpha.2](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v0.0.1-alpha.2)

This is an alpha release,
built on top of [OpenTelemetry .NET Auto Instrumentation v0.4.0-beta.1](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v0.4.0-beta.1).

## [0.0.1-alpha.1](https://github.com/signalfx/splunk-otel-dotnet/releases/tag/v0.0.1-alpha.1)

This is the first alpha release,
built on top of [OpenTelemetry .NET Auto Instrumentation v0.3.1-beta.1](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/releases/tag/v0.3.1-beta.1).
