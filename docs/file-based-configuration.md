# File-based Configuration

You can configure Splunk Distribution of OpenTelemetry .NET using a YAML file.

> [!IMPORTANT]
> To start using the Splunk Distribution of OpenTelemetry .NET with file-based configuration,
> you **must** configure the plugin in a YAML file.

```yaml
plugins/development:
  plugins:
    - Splunk.OpenTelemetry.AutoInstrumentation.Plugin, Splunk.OpenTelemetry.AutoInstrumentation
```

## Not Supported configurations

> ⚠️ **Important:**
> File-based configuration support is currently **limited**.
> Some settings **cannot be configured via YAML files**.

The settings listed below are **not supported** through the configuration file.

Future versions may extend file-based configuration to include these parameters.

If you intend to use features controlled by these environment variables,
instrumentation must be configured using environment variables exclusively.

### General

- `SPLUNK_ACCESS_TOKEN`
- `SPLUNK_REALM`

## OpAMP remote configuration feature

Use the top-level `opamp/development` block in the .NET auto-instrumentation
configuration. A bare `remote_config:` enables the feature with defaults. Use a
mapping to configure the interval.

```yaml
opamp/development:
  features:
    remote_config:
      throttle_interval: 60000
```

`throttle_interval` sets the minimum time between accepted updates, from `0`
through `2147483647` milliseconds. An omitted interval uses `60000`. An invalid
interval causes a configuration error. Set it to `0` to disable throttling.
Omit `remote_config` to disable the feature.

## Trace Response Header configuration

```yaml
# Instrumentation configuration
instrumentation/development:
  # Dotnet instrumentation configuration
  dotnet:
    # Traces instrumentation configuration
    traces:
      # ASP.NET
      aspnet:
        # Configure response header injection
        # Adds server trace information to HTTP response headers.
        # If omitted or null, true is used.
        response_header_enabled: true
      # ASP.NET Core
      aspnetcore:
        # Configure response header injection
        # Adds server trace information to HTTP response headers.
        # If omitted or null, true is used.
        response_header_enabled: true
```

## Profiling configuration

> ⚠️ **Important:**  
> Profiling configuration via file-based configuration requires
> `meter_provider` or `tracer_provider` to be configured via file-based
> configuration as well.
> Without any of them, profiling configuration will not work.

Demonstration of all possible configuration options.

```yaml
# Distribution configuration
distribution:
  # Splunk-specific configuration
  splunk:
    # Profiling configuration
    profiling:
      # Exporter configuration
      exporter:
        # Configure exporter to be OTLP Log exporter with HTTP transport.
        otlp_log_http:
          # Configure endpoint, including the logs specific path.
          # If omitted or null, http://localhost:4318/v1/logs is used.
          endpoint: "http://localhost:4318/v1/logs"
          # Configure interval for exporting collected stack data. 
          # Minimum value is 500.
          # If omitted or null, 500 is used.
          schedule_delay: 500
          # Configure timeout for exporting stack data.
          # If omitted or null, 3000 is used.
          export_timeout: 3000
      # Always-on profiling configuration    
      always_on:
        # Configure CPU call stack profiler
        cpu_profiler:
          # Configure the CPU sampling interval in milliseconds. The minimum is 1000.
          # If omitted or null, 10000 is used. Values from 0 to 999 log a warning and use 10000.
          sampling_interval: 10000
        # Configure memory allocation profiler
        # Memory profiling is not supported on .NET Framework.
        memory_profiler:
          # Configure maximum memory samples collected per minute. 
          # Maximum value is 200.
          # If omitted, null, zero, or above 200, 200 is used.
          max_memory_samples: 200
      # Configure Callgraph snapshot profiler
      callgraphs:
        # Configure sampling interval.
        # If omitted or null, 40 is used.
        sampling_interval: 40
        # Configure probability of selecting a trace. 
        # Value must be in range (0.0, 1.0].
        # If omitted or null, 0.01 is used.
        selection_probability: 0.01
        # Configure if the High-resolution Timer is enabled or not.
        # If omitted or null, false is used.
        high_resolution_timer_enabled: false
```

## Configuration Examples

To start using file-based configuration, put
this YAML content into a your configuration file.

### Default Configuration With All Profilings

Standard configurations that were used for enabling all profilers with default settings.

```yaml
# Distribution configuration
distribution:
  # Splunk-specific configuration
  splunk:
    # Profiling configuration
    profiling:
      # Exporter configuration
      exporter:
        # Configure exporter to be OTLP Log exporter with HTTP transport with default settings
        otlp_log_http:
      # Always-on profiling configuration  
      always_on:
        # Configure CPU stack profiler with default settings
        cpu_profiler:
        # Configure Memory allocation profiler with default settings
        # Memory profiling is not supported on .NET Framework.
        memory_profiler:
      # Configure Callgraph snapshot profiler with default settings
      callgraphs:
# Instrumentation configuration
instrumentation/development:
  # Dotnet instrumentation configuration
  dotnet:
    # Traces instrumentation configuration
    traces:
      # ASP.NET
      # It will enable response header injection by default
      aspnet:
      # ASP.NET Core
      # It will enable response header injection by default
      aspnetcore:
```

### Environment Variable Migration Example

Here is a typical starting point for configuring
the Splunk Distribution of OpenTelemetry .NET
when migrating from environment variable based configuration.

```yaml
# Distribution configuration
distribution:
  # Splunk-specific configuration
  splunk:
    # Profiling configuration
    profiling:
      # Exporter configuration
      exporter:
        # Configure exporter to be OTLP Log exporter with HTTP transport.
        otlp_log_http:
          # Configure endpoint, including the logs specific path.
          # If omitted or null, http://localhost:4318/v1/logs is used.
          endpoint: ${SPLUNK_PROFILER_LOGS_ENDPOINT}
          # Configure interval for exporting collected stack data. 
          # Minimum value is 500.
          # If omitted or null, 500 is used.
          schedule_delay: ${SPLUNK_PROFILER_EXPORT_INTERVAL}
          # Configure timeout for exporting stack data.
          # If omitted or null, 3000 is used.
          export_timeout: ${SPLUNK_PROFILER_EXPORT_TIMEOUT}
      # Always-on profiling configuration    
      always_on:
        # Configure CPU call stack profiler
        cpu_profiler:
          # Configure the CPU sampling interval in milliseconds. The minimum is 1000.
          # If omitted or null, 10000 is used. Values from 0 to 999 log a warning and use 10000.
          sampling_interval: ${SPLUNK_PROFILER_CALL_STACK_INTERVAL}
        # Configure memory allocation profiler
        # Memory profiling is not supported on .NET Framework.
        memory_profiler:
          # Configure maximum memory samples collected per minute. 
          # Maximum value is 200.
          # If omitted, null, zero, or above 200, 200 is used.
          # Negative values are invalid and cause the configuration to be rejected.
          max_memory_samples: ${SPLUNK_PROFILER_MAX_MEMORY_SAMPLES}
      # Configure Callgraph snapshot profiler
      callgraphs:
        # Configure sampling interval.
        # If omitted or null, 40 is used.
        sampling_interval: ${SPLUNK_SNAPSHOT_SAMPLING_INTERVAL}
        # Configure probability of selecting a trace. 
        # Value must be in range (0.0, 1.0].
        # If omitted or null, 0.01 is used.
        selection_probability: ${SPLUNK_SNAPSHOT_SELECTION_PROBABILITY}
        # Configure if the High-resolution Timer is enabled or not.
        # If omitted or null, false is used.
        high_resolution_timer_enabled: ${SPLUNK_SNAPSHOT_HIGH_RES_TIMER_ENABLED}
# Instrumentation configuration
instrumentation/development:
  # Dotnet instrumentation configuration
  dotnet:
    # Traces instrumentation configuration
    traces:
      # ASP.NET
      aspnet:
        # Configure response header injection
        # Adds server trace information to HTTP response headers.
        # If omitted or null, true is used.
        response_header_enabled: ${SPLUNK_TRACE_RESPONSE_HEADER_ENABLED}
      # ASP.NET Core
      aspnetcore:
        # Configure response header injection
        # Adds server trace information to HTTP response headers.
        # If omitted or null, true is used.
        response_header_enabled: ${SPLUNK_TRACE_RESPONSE_HEADER_ENABLED}
```
