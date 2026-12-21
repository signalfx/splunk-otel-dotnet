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
    [Theory]
    [InlineData("", 60_000)]
    [InlineData("\n      throttle_interval: 0", 0)]
    [InlineData("\n      throttle_interval: 1500", 1500)]
    public void YamlRemoteConfigFeatureUsesTheConfiguredThrottleInterval(string throttleOption, int expectedMilliseconds)
    {
        _ = Assembly.LoadFrom(Path.Combine(EnvironmentHelper.GetFalloutBuildOutput(), "net", "OpenTelemetry.AutoInstrumentation.dll"));
        var configuration = YamlConfigurationParser.ParseContent($"""
            opamp/development:
              features:
                remote_config:{throttleOption}
            """);

        Assert.NotNull(configuration);
        var settings = new PluginSettings(configuration);
        Assert.True(settings.OpAmpRemoteConfigEnabled);
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMilliseconds), settings.OpAmpRemoteConfigThrottleInterval);
    }

    [Theory]
    [InlineData("distribution: [")]
    [InlineData("distribution:\n  splunk:\n    profiling:\n      always_on:\n        cpu_profiler:\n          sampling_interval: invalid\n")]
    [InlineData("distribution:\n  splunk:\n    profiling:\n      callgraphs:\n        sampling_interval: invalid\n")]
    [InlineData("distribution:\n  splunk:\n    profiling:\n      callgraphs:\n        selection_probability: invalid\n")]
    [InlineData("distribution:\n  splunk:\n    profiling:\n      callgraphs:\n        sampling_interval: null\n")]
    [InlineData("distribution:\n  splunk:\n    profiling:\n      callgraphs:\n        selection_probability: null\n")]
    public void RemoteConfigParserRejectsInvalidYaml(string invalidYaml)
    {
        var parserAssembly = Assembly.LoadFrom(Path.Combine(EnvironmentHelper.GetFalloutBuildOutput(), "net", "OpenTelemetry.AutoInstrumentation.dll"));

        var error = Record.Exception(() => RemoteConfiguration.ParseYaml(invalidYaml));

        Assert.NotNull(error);
        Assert.Same(parserAssembly, error.GetType().Assembly);
    }

    [Theory]
    [InlineData("callgraphs:", 40u, 0.01)]
    [InlineData("callgraphs: {}", 40u, 0.01)]
    [InlineData("callgraphs:\n        sampling_interval: 80\n        selection_probability: 0.75", 40u, 0.75)]
    public void CallgraphsUseFileBasedYamlParserAndKeepStartupSamplingInterval(string callgraphs, uint expectedInterval, double expectedProbability)
    {
        _ = Assembly.LoadFrom(Path.Combine(EnvironmentHelper.GetFalloutBuildOutput(), "net", "OpenTelemetry.AutoInstrumentation.dll"));
        ProfilerRuntimeConfiguration.Initialize(new PluginSettings(new YamlRoot()));
        var reports = new List<RemoteConfigStatusReport>();
        Action? queuedWork = null;
        var listener = new OpAmpRemoteConfigurationListener(
            () => { },
            reports.Add,
            configuration => ProfilerRuntimeConfiguration.Apply(configuration, (_, _) => true),
            queueProcessing: callback => queuedWork = callback);
        listener.StartProcessing();
        var yaml = "distribution:\n  splunk:\n    profiling:\n      always_on:\n        cpu_profiler:\n          sampling_interval: 10000\n      " + callgraphs + "\n";

        listener.HandleRemoteConfiguration([1], RemoteConfiguration.RemoteConfigContentType, Encoding.UTF8.GetBytes(yaml));
        Assert.NotNull(queuedWork);
        queuedWork();

        Assert.True(reports.Last().Status == RemoteConfigStatusCode.Applied, reports.Last().ErrorMessage);
        Assert.Equal(new[] { RemoteConfigStatusCode.Applying, RemoteConfigStatusCode.Applied }, reports.Select(report => report.Status));
        var state = ProfilerRuntimeConfiguration.Current;
        Assert.True(state.CpuProfilerEnabled);
        Assert.Equal(10000u, state.CpuProfilerCallStackInterval);
        Assert.True(state.SnapshotsEnabled);
        Assert.Equal(expectedInterval, state.SnapshotsSamplingInterval);
        Assert.Equal(expectedProbability, state.SnapshotsSelectionRate);
    }
}
#endif
