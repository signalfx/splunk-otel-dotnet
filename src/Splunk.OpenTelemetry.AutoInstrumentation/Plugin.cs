// <copyright file="Plugin.cs" company="Splunk Inc.">
// Copyright Splunk Inc.
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
// </copyright>

using System.Runtime.InteropServices;
using OpenTelemetry.AutoInstrumentation.PluginApi;
using OpenTelemetry.AutoInstrumentation.PluginApi.ContinuousProfiling;
using OpenTelemetry.AutoInstrumentation.PluginApi.OpAmp;
using OpenTelemetry.AutoInstrumentation.PluginApi.SelectiveSampling;
using OpenTelemetry.AutoInstrumentation.PluginApi.Telemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.OpAmp.Client.Messages;
using OpenTelemetry.OpAmp.Client.Settings;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Splunk.OpenTelemetry.AutoInstrumentation.ContinuousProfiler;
using Splunk.OpenTelemetry.AutoInstrumentation.EffectiveConfig;
using Splunk.OpenTelemetry.AutoInstrumentation.Helpers;
using Splunk.OpenTelemetry.AutoInstrumentation.Logging;
using Splunk.OpenTelemetry.AutoInstrumentation.RemoteConfig;
using Splunk.OpenTelemetry.AutoInstrumentation.Snapshots;

#if NETFRAMEWORK
using OpenTelemetry.Instrumentation.AspNet;
#else
using OpenTelemetry.Instrumentation.AspNetCore;
#endif

namespace Splunk.OpenTelemetry.AutoInstrumentation;

/// <summary>
/// Splunk OTel plugin
/// </summary>
public class Plugin :
    IPlugin,
    ITelemetryPlugin,
    IProvideEffectiveConfig,
    IProvideRemoteConfigStatus,
    IContinuousProfilerPlugin,
    ISelectiveSamplerPlugin,
    IConfigureMetricsOptions<OtlpExporterOptions>,
    IConfigureTracesOptions<OtlpExporterOptions>,
    IConfigureLogsOptions<OtlpExporterOptions>,
    IConfigureLogsOptions<OpenTelemetryLoggerOptions>,
#if NETFRAMEWORK
    IConfigureTracesOptions<AspNetTraceInstrumentationOptions>
#else
    IConfigureTracesOptions<AspNetCoreTraceInstrumentationOptions>
#endif
{
#pragma warning disable SA1401
    internal static Func<PluginSettings> DefaultSettingsFactory = PluginSettings.FromDefaultSources;
#pragma warning restore SA1401
    private static readonly Lazy<PluginSettings> SettingsFactory = new(() => DefaultSettingsFactory());

    private static readonly ILogger Log = new Logger();

    private static PprofInOtlpLogsExporter? _pprofInOtlpLogsExporter;
    private static int _highResTimerEnabled;
    private static int _highResTimerDisabled;

    private readonly Metrics _metrics;
    private readonly Traces _traces;
    private readonly Sdk _sdk;
    private readonly OpAmp _opAmp;

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    public Plugin()
    {
        ProfilerRuntimeConfiguration.Initialize(Settings);
        _metrics = new Metrics(Settings);
        _traces = new Traces(Settings);
        _sdk = new Sdk();
        _opAmp = new OpAmp(new EffectiveConfigStaticSettings(Settings));
    }

    internal static PluginSettings Settings => SettingsFactory.Value;

    /// <summary>
    /// Configures Sdk
    /// </summary>
    public void Initializing()
    {
        _sdk.Initializing(Settings.IsRealmConfigured);
        if (Log.IsDebugEnabled)
        {
            Log.LogConfigurationSetup();
        }

        if (
#if NET
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) &&
#endif
            Settings is { SnapshotsEnabled: true, HighResolutionTimerEnabled: true })
        {
            EnableHighResTimer();
        }
    }

    /// <summary>
    /// Configure Resource Builder for Logs, Metrics and Traces
    /// </summary>
    /// <param name="builder"><see cref="ResourceBuilder"/> to configure</param>
    /// <returns>>Returns <see cref="ResourceBuilder"/> for chaining.</returns>
    public ResourceBuilder ConfigureResource(ResourceBuilder builder)
    {
        ResourceConfigurator.Configure(builder, Settings);
        return builder;
    }

    /// <summary>
    /// Configure metrics OTLP exporter options
    /// </summary>
    /// <param name="options">Otlp options</param>
    public void ConfigureMetricsOptions(OtlpExporterOptions options)
    {
        _metrics.ConfigureMetricsOptions(options);
    }

    /// <summary>
    /// Configure Traces OTLP exporter options.
    /// </summary>
    /// <param name="options">Otlp options.</param>
    public void ConfigureTracesOptions(OtlpExporterOptions options)
    {
        _traces.ConfigureTracesOptions(options);
    }

    /// <summary>
    /// Capture logs OTLP exporter options.
    /// </summary>
    /// <param name="options">OTLP exporter options.</param>
    public void ConfigureLogsOptions(OtlpExporterOptions options)
    {
        _opAmp.RecordLogExporterOptions(options);
    }

    /// <summary>
    /// Mark ILogger logs configuration.
    /// </summary>
    /// <param name="options">ILogger options.</param>
    public void ConfigureLogsOptions(OpenTelemetryLoggerOptions options)
    {
        _opAmp.MarkOpenTelemetryLoggerConfigured();
    }

    /// <summary>
    /// Configure OpAMP client settings.
    /// </summary>
    /// <param name="settings">OpAMP client settings.</param>
    public void ConfigureOpAmpOptions(OpAmpClientSettings settings)
    {
        _opAmp.ConfigureOptions(settings, Settings);
    }

    /// <summary>
    /// Retains the OpAMP client before it starts.
    /// </summary>
    /// <param name="client">OpAMP client.</param>
    public void ConfigureOpAmpClient(IOpAmpClient client)
    {
        _opAmp.ConfigureClient(client);
    }

    /// <summary>
    /// Called when the OpAMP client's start operation completes.
    /// </summary>
    public void AfterOpAmpClientStarted()
    {
        _opAmp.StartClientReporting();
    }

    /// <summary>
    /// Gets the current effective configuration for OpAMP reporting.
    /// </summary>
    /// <returns>The complete effective configuration.</returns>
    public IReadOnlyCollection<EffectiveConfigFile> GetEffectiveConfig()
    {
        return _opAmp.GetEffectiveConfig();
    }

    /// <summary>
    /// Gets the status of the last received remote configuration.
    /// </summary>
    /// <returns>The current remote configuration status, if available.</returns>
    public RemoteConfigStatusReport? GetRemoteConfigStatus()
    {
        return _opAmp.GetRemoteConfigStatus();
    }

    /// <summary>
    /// Called before the OpAMP client is stopped.
    /// </summary>
    public void BeforeOpAmpClientStopped()
    {
        _opAmp.StopClientReporting();
    }

#if NETFRAMEWORK

    /// <summary>
    /// Configures ASP.NET instrumentation options.
    /// </summary>
    /// <param name="options">ASP.NET Trace InstrumentationO options.</param>
    public void ConfigureTracesOptions(AspNetTraceInstrumentationOptions options)
    {
        _traces.ConfigureTracesOptions(options);
    }

#else

    /// <summary>
    /// Configures ASP.NET Core instrumentation options.
    /// </summary>
    /// <param name="options">ASP.NET Core Trace InstrumentationO options.</param>
    public void ConfigureTracesOptions(AspNetCoreTraceInstrumentationOptions options)
    {
        _traces.ConfigureTracesOptions(options);
    }

#endif

    /// <summary>
    /// Configure Continuous Profiler.
    /// </summary>
    /// <returns>Continuous profiler configuration.</returns>
    public ContinuousProfilerConfiguration GetFirstContinuousProfilerConfiguration()
    {
        if (Settings.IsRealmConfigured)
        {
            return ContinuousProfilerConfiguration.Default;
        }

        var remoteConfigState = ProfilerRuntimeConfiguration.Current;
        var threadSamplingEnabled = remoteConfigState.CpuProfilerEnabled && !Settings.OpAmpRemoteConfigEnabled;
        var threadSamplingInterval = ProfilerRuntimeConfiguration.StartupCpuProfilerCallStackInterval;
#if NET
        var allocationSamplingEnabled = remoteConfigState.MemoryProfilerEnabled;
        var maxMemorySamplesPerMinute = ProfilerRuntimeConfiguration.StartupMemoryProfilerMaxMemorySamplesPerMinute;
#else
        // Allocation sampling is not supported on .NET Framework
        var allocationSamplingEnabled = false;
        var maxMemorySamplesPerMinute = 0u;
#endif
        var exportInterval = TimeSpan.FromMilliseconds(PluginSettingsHelper.GetFinalExportInterval(Settings.ProfilerExportInterval));
        var exportTimeout = TimeSpan.FromMilliseconds(PluginSettingsHelper.GetFinalExportTimeout(Settings.ProfilerHttpClientTimeout));

        var pprofInOtlpLogsExporter = GetPprofInOtlpLogsExporter();

        return new ContinuousProfilerConfiguration
        {
            ThreadSamplingEnabled = threadSamplingEnabled,
            ThreadSamplingInterval = threadSamplingInterval,
            AllocationSamplingEnabled = allocationSamplingEnabled,
            MaxMemorySamplesPerMinute = maxMemorySamplesPerMinute,
            ExportInterval = exportInterval,
            ExportTimeout = exportTimeout,
            Exporter = pprofInOtlpLogsExporter
        };
    }

    /// <summary>
    /// Returns selective sampling configuration.
    /// </summary>
    /// <returns>Selective sampling configuration or null.</returns>
    public SelectiveSamplerConfiguration? GetFirstSelectiveSamplingConfiguration()
    {
        if (Settings.SnapshotsEnabled || Settings.OpAmpRemoteConfigEnabled)
        {
            var frequentSamplingInterval = PluginSettingsHelper.GetFinalSnapshotSamplingInterval(Settings.SnapshotsSamplingInterval);
            var pprofInOtlpLogsExporter = GetPprofInOtlpLogsExporter();
            var exportInterval = GetSampleExportInterval();
            var exportTimeout = GetSampleExportTimeout();
            if (Settings.OpAmpRemoteConfigEnabled)
            {
                NativeContinuousProfilerConfigurator.ConfigureStartup(Settings, ProfilerRuntimeConfiguration.Current);
            }

            return new SelectiveSamplerConfiguration
            {
                SamplingInterval = frequentSamplingInterval,
                ExportInterval = exportInterval,
                ExportTimeout = exportTimeout,
                Exporter = pprofInOtlpLogsExporter
            };
        }

        return null;
    }

    /// <summary>
    /// Modify SDK config.
    /// </summary>
    /// <param name="builder">TracerProviderBuilder instance to customize.</param>
    /// <returns>TracerProviderBuilder instance for chaining.</returns>
    public TracerProviderBuilder BeforeConfigureTracerProvider(TracerProviderBuilder builder)
    {
        if (Settings.SnapshotsEnabled || Settings.OpAmpRemoteConfigEnabled)
        {
            builder.AddProcessor(new SnapshotSelectingProcessor(SnapshotFilter.Instance, new RuntimeSnapshotSelector()));
        }

        return builder;
    }

    /// <summary>
    /// Preserve the configured meter provider builder before upstream configuration.
    /// </summary>
    /// <param name="builder">MeterProviderBuilder instance to customize.</param>
    /// <returns>MeterProviderBuilder instance for chaining.</returns>
    public MeterProviderBuilder BeforeConfigureMeterProvider(MeterProviderBuilder builder)
    {
        return builder;
    }

    /// <summary>
    /// Preserve the configured tracer provider builder after upstream configuration.
    /// </summary>
    /// <param name="builder">TracerProviderBuilder instance to customize.</param>
    /// <returns>TracerProviderBuilder instance for chaining.</returns>
    public TracerProviderBuilder AfterConfigureTracerProvider(TracerProviderBuilder builder)
    {
        return builder;
    }

    /// <summary>
    /// Preserve the configured meter provider builder after upstream configuration.
    /// </summary>
    /// <param name="builder">MeterProviderBuilder instance to customize.</param>
    /// <returns>MeterProviderBuilder instance for chaining.</returns>
    public MeterProviderBuilder AfterConfigureMeterProvider(MeterProviderBuilder builder)
    {
        return builder;
    }

    /// <summary>
    /// Called when the tracer provider has been initialized.
    /// </summary>
    /// <param name="tracerProvider">Tracer provider.</param>
    public void TracerProviderInitialized(TracerProvider tracerProvider)
    {
        _opAmp.RecordTraceProviderEndpoints(tracerProvider);
    }

    /// <summary>
    /// Called when the meter provider has been initialized.
    /// </summary>
    /// <param name="meterProvider">Meter provider.</param>
    public void MeterProviderInitialized(MeterProvider meterProvider)
    {
        _opAmp.RecordMetricProviderEndpoints(meterProvider);
    }

    /// <summary>
    /// Called after instrumentation was initialized.
    /// </summary>
    public void Initialized()
    {
    }

    private static void EnableHighResTimer()
    {
        if (Interlocked.Exchange(ref _highResTimerEnabled, value: 1) != 0)
        {
            // Timer already enabled
            return;
        }

        if (!WinApi.TryEnableHighResolutionTimer())
        {
            return;
        }

        AppDomain.CurrentDomain.ProcessExit += DisableHighResTimer;
        AppDomain.CurrentDomain.DomainUnload += DisableHighResTimer;
    }

    private static void DisableHighResTimer(object? o, EventArgs args)
    {
        if (Interlocked.Exchange(ref _highResTimerDisabled, value: 1) != 0)
        {
            // Timer already disabled
            return;
        }

        WinApi.TryDisableHighResolutionTimer();
    }

    private static TimeSpan GetSampleExportTimeout()
    {
        return TimeSpan.FromMilliseconds(PluginSettingsHelper.GetFinalExportTimeout(Settings.ProfilerHttpClientTimeout));
    }

    private static TimeSpan GetSampleExportInterval()
    {
        return TimeSpan.FromMilliseconds(PluginSettingsHelper.GetFinalExportInterval(Settings.ProfilerExportInterval));
    }

    private static PprofInOtlpLogsExporter GetPprofInOtlpLogsExporter()
    {
        _pprofInOtlpLogsExporter ??= CreatePprofInOtlpLogsExporter();
        return _pprofInOtlpLogsExporter;
    }

    private static PprofInOtlpLogsExporter CreatePprofInOtlpLogsExporter()
    {
        var parser = Settings.OpAmpRemoteConfigEnabled
            ? new NativeFormatParser(() => ProfilerRuntimeConfiguration.Current.SnapshotsEnabled)
            : new NativeFormatParser(Settings.SnapshotsEnabled);
        return new PprofInOtlpLogsExporter(
            new SampleProcessor { SelectedSamplingPeriod = PluginSettingsHelper.GetFinalSnapshotSamplingInterval(Settings.SnapshotsSamplingInterval) },
            new SampleExporter(new OtlpHttpLogSender(Settings.ProfilerLogsEndpoint)),
            parser);
    }
}
