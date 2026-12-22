// <copyright file="OpAmpRemoteConfigurationListenerTests.cs" company="Splunk Inc.">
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

#if NET
using System.Diagnostics;
using System.Reflection;
using System.Text;
using OpenTelemetry.OpAmp.Client.Messages;
using Splunk.OpenTelemetry.AutoInstrumentation.Configuration.FileBasedConfiguration;
using Splunk.OpenTelemetry.AutoInstrumentation.Configuration.FileBasedConfiguration.Parser;
using Splunk.OpenTelemetry.AutoInstrumentation.IntegrationTests.Helpers;
using Splunk.OpenTelemetry.AutoInstrumentation.RemoteConfig;

namespace Splunk.OpenTelemetry.AutoInstrumentation.IntegrationTests;

public class OpAmpRemoteConfigurationListenerTests
{
    private const string ProfilingYaml = "distribution:\n  splunk:\n    profiling:\n";
    private const string CpuProfilerYaml = ProfilingYaml + "      always_on:\n        cpu_profiler:\n";
    private const string ValidCpuYaml = CpuProfilerYaml + "          sampling_interval: 1234\n";
    private const string MemoryProfilerYaml = ValidCpuYaml + "        memory_profiler:\n";
    private const string CallgraphsYaml = CpuProfilerYaml + "          sampling_interval: 1200\n      callgraphs:\n";

    [Theory]
    [InlineData("", 60_000)]
    [InlineData(" null", 60_000)]
    [InlineData(" {}", 60_000)]
    [InlineData("\n      throttle_interval: 0", 0)]
    [InlineData("\n      throttle_interval: 1500", 1500)]
    [InlineData("\n      throttle_interval: !!int 1500", 1500)]
    [InlineData("\n      throttle_interval: ${SPLUNK_TEST_OPAMP_YAML_THROTTLE_MS:-1500}", 1500)]
    public void YamlRemoteConfigFeatureUsesTheConfiguredThrottleInterval(string remoteConfigValue, int expectedMilliseconds)
    {
        var configuration = ParseYamlRemoteConfigFeature(remoteConfigValue);
        Assert.NotNull(configuration);
        var settings = new PluginSettings(configuration);
        Assert.True(settings.OpAmpRemoteConfigEnabled);
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMilliseconds), settings.OpAmpRemoteConfigThrottleInterval);
    }

    [Theory]
    [InlineData(" false")]
    [InlineData(" []")]
    [InlineData("\n      throttle_interval: invalid")]
    [InlineData("\n      throttle_interval: 2147483648")]
    [InlineData("\n      throttle_interval: []")]
    [InlineData("\n      throttle_interval: -1")]
    public void YamlRemoteConfigFeatureRejectsInvalidValues(string remoteConfigValue)
    {
        Assert.Throws<FormatException>(() =>
        {
            var configuration = ParseYamlRemoteConfigFeature(remoteConfigValue);
            Assert.NotNull(configuration);
            _ = new PluginSettings(configuration);
        });
    }

    [Theory]
    [InlineData("distribution: [")]
    [InlineData(CpuProfilerYaml + "          sampling_interval: invalid\n", "Line: 6, Col: 30")]
    [InlineData(CpuProfilerYaml + "          sampling_interval: null\n", "Line: 6, Col: 30")]
    [InlineData(CpuProfilerYaml + "          sampling_interval: -1\n", "Line: 6, Col: 30")]
    [InlineData(CpuProfilerYaml + "          sampling_interval: 0\n", "always_on.cpu_profiler.sampling_interval must be between 1000 and 4294967295 ms.")]
    [InlineData(CpuProfilerYaml + "          sampling_interval: 999\n", "always_on.cpu_profiler.sampling_interval must be between 1000 and 4294967295 ms.")]
    [InlineData(CpuProfilerYaml + "          sampling_interval: 4294967296\n", "Line: 6, Col: 30")]
    [InlineData(CpuProfilerYaml + "          sampling_interval: 1000\n      callgraphs:\n        sampling_interval: 80\n", "always_on.cpu_profiler.sampling_interval must be a multiple of callgraphs.sampling_interval (80 ms) and at least twice as long.")]
    [InlineData(CpuProfilerYaml + "      callgraphs:\n        sampling_interval: 300\n", "always_on.cpu_profiler.sampling_interval must be a multiple of callgraphs.sampling_interval (300 ms) and at least twice as long.")]
    [InlineData(MemoryProfilerYaml + "          max_memory_samples: -1\n", "Line: 8, Col: 31")]
    [InlineData(MemoryProfilerYaml + "          max_memory_samples: 0\n")]
    [InlineData(MemoryProfilerYaml + "          max_memory_samples: 201\n")]
    [InlineData(CallgraphsYaml + "        sampling_interval: invalid\n")]
    [InlineData(CallgraphsYaml + "        sampling_interval: -1\n")]
    [InlineData(CallgraphsYaml + "        sampling_interval: 4294967296\n")]
    [InlineData(CallgraphsYaml + "        sampling_interval: null\n")]
    [InlineData(ProfilingYaml + "      callgraphs:\n        sampling_interval: 0\n", "callgraphs.sampling_interval must be between 1 and 2147483647 ms.")]
    [InlineData(CallgraphsYaml + "        sampling_interval: 2147483648\n", "callgraphs.sampling_interval must be between 1 and 2147483647 ms.")]
    [InlineData(CallgraphsYaml + "        selection_probability: invalid\n")]
    [InlineData(CallgraphsYaml + "        selection_probability: null\n")]
    [InlineData(CallgraphsYaml + "        selection_probability: -0.1\n")]
    [InlineData(CallgraphsYaml + "        selection_probability: 0\n")]
    [InlineData(CallgraphsYaml + "        selection_probability: 1.1\n")]
    [InlineData(CallgraphsYaml + "        selection_probability: NaN\n")]
    [InlineData(CallgraphsYaml + "        selection_probability: Infinity\n")]
    public void InvalidPayloadLeavesPreviousConfigurationActiveAndIsNotRetried(string invalidYaml, string? expectedError = null)
    {
        var assemblyPath = Path.Combine(
            EnvironmentHelper.GetFalloutBuildOutput(),
            "net",
            "OpenTelemetry.AutoInstrumentation.dll");
        _ = Assembly.LoadFrom(assemblyPath);
        ProfilerRuntimeConfiguration.Initialize(new PluginSettings(new YamlRoot()) { SnapshotsSamplingInterval = 120 });

        var configHash = new byte[] { 1, 2, 3 };
        var reports = new List<RemoteConfigStatusReport>();
        var parseAttempts = 0;
        var appliedCount = 0;
        var nativeApplyCount = 0;
        var timestamp = 0L;
        Action? queuedWork = null;
        var listener = new OpAmpRemoteConfigurationListener(
            () => appliedCount++,
            reports.Add,
            configuration => ProfilerRuntimeConfiguration.Apply(configuration, (_, _) =>
            {
                nativeApplyCount++;
                return true;
            }),
            () => timestamp,
            yaml =>
            {
                parseAttempts++;
                return RemoteConfiguration.ParseYaml(yaml);
            },
            queueProcessing: callback => queuedWork = callback,
            throttleInterval: TimeSpan.Zero);
        listener.StartProcessing();

        void ProcessOffer(byte[] hash, string yaml)
        {
            listener.HandleRemoteConfiguration(hash, RemoteConfiguration.RemoteConfigContentType, Encoding.UTF8.GetBytes(yaml));
            var work = queuedWork;
            queuedWork = null;
            work?.Invoke();
        }

        const string InitialYaml = CpuProfilerYaml + "          sampling_interval: 2000\n      callgraphs:\n        sampling_interval: 100\n";
        ProcessOffer([1], InitialYaml);
        Assert.Equal(RemoteConfigStatusCode.Applied, reports.Last().Status);
        var previous = ProfilerRuntimeConfiguration.Current;

        foreach (var nextTimestamp in new[] { 0L, 30 * Stopwatch.Frequency, 60 * Stopwatch.Frequency, 3600 * Stopwatch.Frequency })
        {
            timestamp = nextTimestamp;
            ProcessOffer(configHash.ToArray(), invalidYaml);
        }

        Assert.Equal(2, parseAttempts);
        Assert.Equal(1, appliedCount);
        Assert.Equal(1, nativeApplyCount);
        Assert.Same(previous, ProfilerRuntimeConfiguration.Current);
        Assert.Equal(new[] { RemoteConfigStatusCode.Applying, RemoteConfigStatusCode.Failed }, reports.Skip(2).Select(report => report.Status));
        Assert.All(reports.Skip(2), report => Assert.Equal(configHash, report.LastRemoteConfigHash.ToArray()));
        Assert.False(string.IsNullOrEmpty(reports.Last().ErrorMessage));
        if (expectedError != null)
        {
            Assert.Contains(expectedError, reports.Last().ErrorMessage, StringComparison.Ordinal);
        }

        var nextConfigHash = new byte[] { 4, 5, 6 };
        ProcessOffer(nextConfigHash, ValidCpuYaml);

        Assert.Equal(3, parseAttempts);
        Assert.Equal(2, appliedCount);
        Assert.Equal(2, nativeApplyCount);
        Assert.Equal(1234u, ProfilerRuntimeConfiguration.CurrentCpuProfilerCallStackInterval);
        Assert.Equal(new[] { RemoteConfigStatusCode.Applying, RemoteConfigStatusCode.Applied }, reports.Skip(4).Select(report => report.Status));
        Assert.All(reports.Skip(4), report => Assert.Equal(nextConfigHash, report.LastRemoteConfigHash.ToArray()));
    }

    [Theory]
    [InlineData("callgraphs:", 40u, 10000u, 0.01)]
    [InlineData("callgraphs: {}", 40u, 10000u, 0.01)]
    [InlineData("callgraphs:\n        sampling_interval: 80\n        selection_probability: 0.75", 80u, 10000u, 0.75)]
    [InlineData("callgraphs:\n        sampling_interval: 300", 300u, 9900u, 0.01, "          sampling_interval: 9900\n")]
    [InlineData("callgraphs:\n        sampling_interval: 6000", 6000u, 12000u, 0.01, "          sampling_interval: 12000\n")]
    public void CallgraphsUseFileBasedYamlParserAndApplySamplingIntervals(
        string callgraphs,
        uint expectedSnapshotInterval,
        uint expectedCpuInterval,
        double expectedProbability,
        string cpuSamplingIntervalYaml = "")
    {
        _ = Assembly.LoadFrom(Path.Combine(EnvironmentHelper.GetFalloutBuildOutput(), "net", "OpenTelemetry.AutoInstrumentation.dll"));
        ProfilerRuntimeConfiguration.Initialize(new PluginSettings(new YamlRoot()) { SnapshotsSamplingInterval = 120 });
        var reports = new List<RemoteConfigStatusReport>();
        Action? queuedWork = null;
        var listener = new OpAmpRemoteConfigurationListener(
            () => { },
            reports.Add,
            configuration => ProfilerRuntimeConfiguration.Apply(configuration, (_, _) => true),
            queueProcessing: callback => queuedWork = callback);
        listener.StartProcessing();
        var yaml = CpuProfilerYaml + cpuSamplingIntervalYaml + "      " + callgraphs + "\n";

        listener.HandleRemoteConfiguration([1], RemoteConfiguration.RemoteConfigContentType, Encoding.UTF8.GetBytes(yaml));
        Assert.NotNull(queuedWork);
        queuedWork();

        Assert.True(reports.Last().Status == RemoteConfigStatusCode.Applied, reports.Last().ErrorMessage);
        Assert.Equal(new[] { RemoteConfigStatusCode.Applying, RemoteConfigStatusCode.Applied }, reports.Select(report => report.Status));
        var state = ProfilerRuntimeConfiguration.Current;
        Assert.True(state.CpuProfilerEnabled);
        Assert.Equal(expectedCpuInterval, state.CpuProfilerCallStackInterval);
        Assert.True(state.SnapshotsEnabled);
        Assert.Equal(expectedSnapshotInterval, state.SnapshotsSamplingInterval);
        Assert.Equal(expectedProbability, state.SnapshotsSelectionRate);
    }

    private static YamlRoot? ParseYamlRemoteConfigFeature(string remoteConfigValue)
    {
        _ = Assembly.LoadFrom(Path.Combine(EnvironmentHelper.GetFalloutBuildOutput(), "net", "OpenTelemetry.AutoInstrumentation.dll"));
        return YamlConfigurationParser.ParseContent($"""
            opamp/development:
              features:
                remote_config:{remoteConfigValue}
            """);
    }
}
#endif
