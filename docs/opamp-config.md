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

Over HTTP and WebSocket, the plugin readies its remote config listener after
instrumentation initializes and before the OpAMP transport starts. The listener
dispatches the first accepted offer immediately to a background worker. Each
accepted offer starts a throttle interval at receipt, even if validation or
application fails. The interval defaults to 60 seconds.

To change it, set
`SPLUNK_OPAMP_REMOTE_CONFIG_THROTTLE_INTERVAL` or
`opamp/development.features.remote_config.throttle_interval` in file-based
configuration. Use an integer from `0` through `2147483647` milliseconds.
An omitted value uses the default. An invalid YAML interval causes a
configuration error. When configuring directly through the environment variable,
an invalid value uses the default. A value of `0` disables remote configuration
throttling.

The distribution logs and discards a changed offer received during the interval
without sending a status or effective configuration notification for it. The
60-second default breaks immediate feedback from offers that arrive within the
window. A server can sustain a paced exchange by sending each new offer after
the window expires. A single accepted offer can produce several reports.

The server can resend a discarded offer after the interval elapses. Every offer,
including a resend, requires the complete `splunk.remote.config` file. For the
most recently attempted hash, a validation failure ends retries. An application
failure allows two retries, for a maximum of three attempts. Each application
retry must arrive at least 30 seconds after the previous failure and pass the
configured throttle. Attempting a different hash resets the retry history.
Skipped replays leave the throttle window unchanged.

Eligible offers are processed one at a time. When an offer is waiting to be
processed, the newest eligible offer replaces it. Superseded offers produce no
status or effective configuration reports.

Offers matching the configuration in use preserve the interval and the status
of the last attempt when no active attempt can change that configuration. An
eligible matching offer cancels a pending change in this case. If a different
configuration is already being applied, an eligible rollback can wait in the
pending slot.

A complete repeat offer with the same hash as the config being applied cancels a
different pending offer if it passes the throttle. The active attempt continues,
and the cancellation produces no report or new throttle window.

The distribution sets `Applying` for the `AgentRemoteConfig.config_hash` being
processed, then sets `Applied` or `Failed`. A failed attempt includes an error
message. YAML parsing errors include a line and column when available. If YAML
parsing or validation fails, the distribution rejects the entire payload and
keeps the previously active configuration. A change to effective profiler
settings triggers an effective configuration report. A terminal status triggers
reporting even if the server sends no more offers.
The OpAMP client can coalesce pending status updates and send the latest status.

When the OpAMP client finishes starting, the plugin notifies it of the current
effective configuration and any status recorded during startup. Server-requested
full-state reports follow their own schedule. Shutdown drops any offer still
waiting to be processed. The client can discard queued terminal status reports
during shutdown. An active attempt can finish after OpAMP reporting stops.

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
  milliseconds. Specify an integer from `1000` to `4294967295`. If omitted, the
  default is `10000` ms.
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

When a remote payload enables both CPU profiling and Callgraphs, the CPU
sampling interval, including the default, must be a multiple of the Callgraph
sampling interval in the same payload and at least twice as long.

Each remote payload replaces CPU, memory, and Callgraph profiling settings. An
omitted profiler section disables that profiler. If a profiler section is present
and omits a configurable value, the file-based default applies.

Configure the profiler exporter and high-resolution timer at startup.
