# OpAMP

You can configure Splunk Distribution of OpenTelemetry .NET to report effective
configuration using Open Agent Management Protocol (OpAMP) to a configured
OpAMP server.

Effective configuration reporting is enabled when OpAMP is enabled and the
active configuration passes startup validation. Automatic SDK setup is required;
`OTEL_SDK_DISABLED=true` remains supported as a valid no-op SDK configuration.

See the [upstream OpAMP plugin documentation](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/blob/v1.21.0/docs/plugins.md#opamp)
for reporting behavior, plugin selection, and client lifecycle.
Remote configuration is available through the opt-in Splunk feature described
below.

## OpAMP client configuration

Configure the OpAMP client through the OpenTelemetry .NET auto-instrumentation
OpAMP options:

- [Environment variables](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/blob/v1.21.0/docs/config.md#opamp-client)
- [File-based configuration](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/blob/v1.21.0/docs/file-based-configuration.md#opamp)

## Effective configuration contents

When instrumentation is configured without file-based configuration, the OpAMP
effective configuration contains one file named `environment` with content type
`text/plain; format=properties; vendor=splunk; v=1.0.0`.

The properties body contains the final values for:

- `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT`
- `OTEL_EXPORTER_OTLP_METRICS_ENDPOINT`
- `OTEL_EXPORTER_OTLP_LOGS_ENDPOINT`
- `SPLUNK_PROFILER_ENABLED`
- `SPLUNK_PROFILER_MEMORY_ENABLED`
- `SPLUNK_PROFILER_MAX_MEMORY_SAMPLES`
- `SPLUNK_SNAPSHOT_PROFILER_ENABLED`
- `SPLUNK_SNAPSHOT_SAMPLING_INTERVAL`
- `SPLUNK_SNAPSHOT_SELECTION_PROBABILITY`
- `SPLUNK_PROFILER_CALL_STACK_INTERVAL`
- `OTEL_CONFIG_FILE`

For .NET Framework applications, `SPLUNK_PROFILER_MEMORY_ENABLED` is always
reported as `false` because memory profiling is not supported on .NET Framework.
Profiler enablement and active sampling intervals come from the upstream
runtime sampler's committed configuration. Inactive features retain their
configured interval defaults in the environment representation.
The memory sample limit is reported as `0` while allocation sample collection
is disabled.

When instrumentation is configured with file-based configuration, the OpAMP
effective configuration contains one file named after the configured YAML file
path with content type `application/yaml; vendor=splunk; v=1.0.0`.

The YAML body is a filtered effective representation of the active configuration:
resolved OTLP endpoints for active providers, plus active Splunk profiling
settings. Environment variable templates and omitted YAML defaults are reported
as their final evaluated values.

Endpoint hosts and paths are not redacted and must not contain secrets.

Endpoints that cannot be represented as absolute HTTP or HTTPS URIs cause
effective-configuration resolution to fail. In this case, the agent omits the
effective-configuration section but may still send the full-state report.

The serialized effective configuration file is limited to 4 MiB. Content that
exceeds this limit is rejected rather than truncated.

File-based configuration may report multiple active OTLP endpoints per signal.
The environment representation supports only one endpoint per signal; multiple
active endpoints therefore cause effective-configuration resolution to fail.

## Remote configuration

Remote configuration is a Splunk OpAMP feature flag. Configure it through:

- [Advanced Configuration](advanced-config.md) for the
  `SPLUNK_OPAMP_REMOTE_CONFIG` environment variable.
- [File-based Configuration](file-based-configuration.md) for
  `opamp/development.features.remote_config`.

Remote configuration is opt-in. When OpAMP and the remote configuration feature
are enabled, the distribution advertises `AcceptsRemoteConfig` and
`ReportsRemoteConfig` and listens for an OpAMP
`AgentRemoteConfig.AgentConfigMap` entry named `splunk.remote.config` with
content type `application/yaml`.

The distribution reports remote configuration status for each new
`AgentRemoteConfig.config_hash`. It sends `Applying` before processing the
payload, then `Applied` after the payload is applied or `Failed` with an error
message when the payload cannot be applied. YAML parsing errors include a line
and column when available. If YAML parsing or validation fails, the
distribution rejects the entire payload and keeps the previously active
configuration.

After a remote configuration is applied, subsequent OpAMP effective
configuration reports reflect the active CPU, memory, and Callgraph profiling
settings, including the memory sample limit per minute, the Callgraph sampling
interval, and the trace selection probability.

### Remote configuration payload

```yaml
distribution:
  splunk:
    profiling:
      always_on:
        cpu_profiler:
          sampling_interval: 10000
        memory_profiler:
          max_memory_samples: 200
      callgraphs:
        sampling_interval: 80
        selection_probability: 0.01
```

### Runtime behavior

Profiling remote configuration only works when the
[.NET CLR Profiler](https://github.com/open-telemetry/opentelemetry-dotnet-instrumentation/blob/v1.21.0/docs/config.md#net-clr-profiler)
is enabled before the process starts. Without the .NET CLR Profiler, profiling
does not run, and remote configuration cannot enable or configure the .NET CLR
Profiler at runtime.

Enabling remote configuration initializes the continuous and Callgraph profiling
pipelines at startup so that CPU profiling, memory profiling, and Callgraphs can
be enabled at runtime.
This setup occurs even when profiling is initially disabled. Sample collection
follows the startup configuration until a remote configuration is accepted,
but the initialized pipelines can still add CPU, memory, and thread overhead.
Leave remote configuration disabled when runtime profiler activation is not
required.

Supported at runtime:

- `always_on.cpu_profiler`: enable or disable CPU profiling.
- `always_on.cpu_profiler.sampling_interval`: change the CPU sampling interval in
  milliseconds. Specify an integer from `1000` to `4294967295`. If omitted or
  `null`, the default is `10000` ms before Callgraph alignment.
- `always_on.memory_profiler`: enable or disable memory profiling on .NET.
  .NET Framework ignores this section after YAML parsing.
- `always_on.memory_profiler.max_memory_samples`: change the maximum number of
  allocation samples collected per minute. On .NET, specify an integer from `1`
  to `200`. If omitted, the default of `200` is used.
- `callgraphs`: enable Callgraph snapshot profiling.
- `callgraphs.sampling_interval`: change the snapshot sampling interval in
  milliseconds. Specify an integer from `1` to `2147483647`. If omitted, the
  default is `40` ms.
- `callgraphs.selection_probability`: change the probability of selecting new
  traces. Specify a number greater than `0` and less than or equal to `1`.
  If omitted, the default of `0.01` is used.

When a remote payload enables both CPU profiling and Callgraphs, an explicit
CPU sampling interval must be a multiple of the Callgraph sampling interval in
the same payload and at least twice as long. An incompatible interval causes
the entire payload to be rejected. The error includes an aligned interval
computed as
`snapshot * max(2, ceil(1000 / snapshot), floor(cpu / snapshot))`.
The agent applies the same formula to align the default CPU interval when it
is omitted or `null`.

Each remote payload replaces CPU, memory, and Callgraph profiling settings. An
omitted profiler section disables that profiler. If a profiler section is present
and omits a configurable value, the file-based default applies.

Configure the profiler exporter and high-resolution timer at startup.
