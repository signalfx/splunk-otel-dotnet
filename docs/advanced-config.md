# Advanced configuration

> **The official Splunk documentation for this page is
> [Configure the Splunk Distribution of OTel .NET](https://help.splunk.com/en/splunk-observability-cloud/manage-data/available-data-sources/supported-integrations-in-splunk-observability-cloud/apm-instrumentation/instrument-a-.net-application/configure-the-.net-instrumentation).**
>
> **For instructions on how to contribute to the docs, see [CONTRIBUTING.md](../CONTRIBUTING.md#documentation).**

## OpenTelemetry configuration

See [OpenTelemetry .NET Auto Instrumentation documentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/blob/v1.21.0/docs/config.md)
for configuration details.

## Splunk distribution configuration

### Manual installation

Download and install the latest binaries from
[the latest release](https://github.com/signalfx/splunk-otel-dotnet/releases/latest).

> The path where you place the binaries is referenced as `$INSTALL_DIR` in this
documentation.

### Manual instrumentation

When running your application, make sure to:

1. Set the [resources](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/blob/v1.21.0/docs/config.md#resources).
1. Set the environment variables for your runtime and platform from the table below.

| Environment variable       | .NET version and platform | Value                                                                                       |
|----------------------------|---------------------------|---------------------------------------------------------------------------------------------|
| `COR_ENABLE_PROFILING`     | .NET Framework            | `1`                                                                                         |
| `COR_PROFILER`             | .NET Framework            | `{918728DD-259F-4A6A-AC2B-B85E1B658318}`                                                    |
| `COR_PROFILER_PATH_32`     | .NET Framework            | `$INSTALL_DIR/win-x86/OpenTelemetry.AutoInstrumentation.Native.dll`                         |
| `COR_PROFILER_PATH_64`     | .NET Framework            | `$INSTALL_DIR/win-x64/OpenTelemetry.AutoInstrumentation.Native.dll`                         |
| `CORECLR_ENABLE_PROFILING` | .NET                      | `1`                                                                                         |
| `CORECLR_PROFILER`         | .NET                      | `{918728DD-259F-4A6A-AC2B-B85E1B658318}`                                                    |
| `CORECLR_PROFILER_PATH`    | .NET on Linux glibc x64   | `$INSTALL_DIR/linux-x64/OpenTelemetry.AutoInstrumentation.Native.so`                        |
| `CORECLR_PROFILER_PATH`    | .NET on Linux glibc ARM64 | `$INSTALL_DIR/linux-arm64/OpenTelemetry.AutoInstrumentation.Native.so`                      |
| `CORECLR_PROFILER_PATH`    | .NET on Linux musl x64    | `$INSTALL_DIR/linux-musl-x64/OpenTelemetry.AutoInstrumentation.Native.so`                   |
| `CORECLR_PROFILER_PATH`    | .NET on Linux musl ARM64  | `$INSTALL_DIR/linux-musl-arm64/OpenTelemetry.AutoInstrumentation.Native.so`                 |
| `CORECLR_PROFILER_PATH`    | .NET on macOS ARM64       | `$INSTALL_DIR/osx-arm64/OpenTelemetry.AutoInstrumentation.Native.dylib`                     |
| `CORECLR_PROFILER_PATH_32` | .NET on Windows           | `$INSTALL_DIR/win-x86/OpenTelemetry.AutoInstrumentation.Native.dll`                         |
| `CORECLR_PROFILER_PATH_64` | .NET on Windows           | `$INSTALL_DIR/win-x64/OpenTelemetry.AutoInstrumentation.Native.dll`                         |
| `DOTNET_STARTUP_HOOKS`     | .NET                      | `$INSTALL_DIR/net/OpenTelemetry.AutoInstrumentation.StartupHook.dll`                        |
| `OTEL_DOTNET_AUTO_HOME`    | All versions              | `$INSTALL_DIR`                                                                              |
| `OTEL_DOTNET_AUTO_PLUGINS` | All versions              | `Splunk.OpenTelemetry.AutoInstrumentation.Plugin, Splunk.OpenTelemetry.AutoInstrumentation` |

> The CLR profiler is required on .NET Framework. On .NET, you can omit the
> `CORECLR_*` variables when you only need source instrumentation and don't
> use Splunk profiling or Callgraphs. See the [CLR profiler settings](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/blob/v1.21.0/docs/config.md#net-clr-profiler).

### Splunk plugin settings

Note: .NET Framework apps can read settings also from `Web.config` and `App.config`.

| Environment variable                           | Default | Description                                                                                                |
|------------------------------------------------|---------|------------------------------------------------------------------------------------------------------------|
| `SPLUNK_REALM`                                 | `none`  | Specifies direct OTLP ingest realm. [1]                                                                    |
| `SPLUNK_ACCESS_TOKEN`                          |         | Specifies direct OTLP ingest access token.                                                                 |
| `SPLUNK_TRACE_RESPONSE_HEADER_ENABLED`         | `true`  | Enables Splunk RUM integration.                                                                            |
| `SPLUNK_PROFILER_CALL_STACK_INTERVAL`          | `10000` | CPU profiling sampling interval in milliseconds. Values below `1000` ms use the default.                   |
| `SPLUNK_OPAMP_REMOTE_CONFIG`                   | `false` | Enables OpAMP remote configuration for CPU profiling, memory profiling, and Callgraphs. [2]                |
| `SPLUNK_OPAMP_REMOTE_CONFIG_THROTTLE_INTERVAL` | `60000` | Minimum time in milliseconds between accepted remote configuration updates. Use `0` to disable throttling. |

- [1]: By default, instrumentation libraries are configured to send to a local
  collector. If `SPLUNK_REALM` is set to
  anything besides `none` then the `OTEL_EXPORTER_*_ENDPOINT` is set to an
  [endpoint](https://dev.splunk.com/observability/docs/realms_in_endpoints/)
  based on the defined realm. If both `SPLUNK_REALM` and
  `OTEL_EXPORTER_*_ENDPOINT` are set then `OTEL_EXPORTER_*_ENDPOINT` takes
  precedence.
- [2]: Remote configuration requires OpAMP. It initializes the continuous and
  Callgraph profiling pipelines and can add overhead even while profiling is
  disabled. See [OpAMP runtime behavior](opamp-config.md#runtime-behavior).

### Known differences to GDI Specification

This distribution follows [GDI Specification](https://github.com/signalfx/gdi-specification/blob/v1.7.0).
There is one known difference in the default configuration.
This package by default sets `OTEL_TRACES_SAMPLER`
to `parentbased_always_on` instead of `always_on`
for backwards compatibility.
