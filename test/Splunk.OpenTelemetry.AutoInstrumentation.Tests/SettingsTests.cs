// <copyright file="SettingsTests.cs" company="Splunk Inc.">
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

using System.Collections.Specialized;
using Splunk.OpenTelemetry.AutoInstrumentation.Configuration;
using Splunk.OpenTelemetry.AutoInstrumentation.Configuration.FileBasedConfiguration;

namespace Splunk.OpenTelemetry.AutoInstrumentation.Tests
{
    public class SettingsTests : IDisposable
    {
        public SettingsTests()
        {
            ClearEnvVars();
        }

        public void Dispose()
        {
            ClearEnvVars();
        }

#if NET
        [Fact]
        public void MaxSnapshotSelectionRate_IsBoundedByTheValueFromTheSpec()
        {
            var settings = new PluginSettings(new NameValueConfigurationSource(
                new NameValueCollection
                {
                    ["SPLUNK_SNAPSHOT_SELECTION_PROBABILITY"] = "1.5"
                }));
            Assert.Equal(1.0, settings.SnapshotsSelectionRate);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-0.1")]
        [InlineData("NaN")]
        public void SnapshotSelectionRate_HasToBeInBounds(string rate)
        {
            var settings = new PluginSettings(new NameValueConfigurationSource(
                new NameValueCollection
                {
                    ["SPLUNK_SNAPSHOT_SELECTION_PROBABILITY"] = rate
                }));
            Assert.Equal(0.01, settings.SnapshotsSelectionRate);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-1")]
        public void SnapshotSamplingInterval_HasToBeInBounds(string interval)
        {
            var settings = new PluginSettings(new NameValueConfigurationSource(
                new NameValueCollection
                {
                    ["SPLUNK_SNAPSHOT_SAMPLING_INTERVAL"] = interval
                }));
            Assert.Equal(40u, settings.SnapshotsSamplingInterval);
        }

        [Theory]
        [InlineData("40", "1000", 1000u)]
        [InlineData("30", "1000", 1020u)]
        [InlineData("30", "1234", 1230u)]
        [InlineData("30", "999", 9990u)]
        public void SamplingIntervals_HaveToBeAligned(string snapshotSamplingInterval, string configuredContinuousProfilingSamplingInterval, uint finalSamplingInterval)
        {
            var settings = new PluginSettings(new NameValueConfigurationSource(
                new NameValueCollection
                {
                    // Enable snapshots to test alignment logic, otherwise the continuous profiling interval is used as is.
                    ["SPLUNK_PROFILER_ENABLED"] = "true",
                    ["SPLUNK_SNAPSHOT_PROFILER_ENABLED"] = "true",
                    ["SPLUNK_SNAPSHOT_SAMPLING_INTERVAL"] = snapshotSamplingInterval,
                    ["SPLUNK_PROFILER_CALL_STACK_INTERVAL"] = configuredContinuousProfilingSamplingInterval,
                }));
            Assert.Equal(finalSamplingInterval, settings.CpuProfilerCallStackInterval);
        }
#endif

        [Theory]
        [InlineData(999u, 10000u)]
        [InlineData(1000u, 1000u)]
        public void CpuSamplingInterval_RespectsMinimumForStartupConfiguration(uint interval, uint expectedInterval)
        {
            var environmentSettings = new PluginSettings(new NameValueConfigurationSource(
                new NameValueCollection
                {
                    [ConfigurationKeys.Splunk.AlwaysOnProfiler.CpuProfilerEnabled] = "true",
                    [ConfigurationKeys.Splunk.AlwaysOnProfiler.CallStackInterval] = interval.ToString()
                }));

            var yamlSettings = new PluginSettings(new YamlRoot
            {
                Distribution = new Distribution
                {
                    Splunk = new SplunkConfiguration
                    {
                        Profiling = new ProfilerConfiguration
                        {
                            AlwaysOn = new AlwaysOn
                            {
                                CpuProfiler = new CpuProfiler { SamplingInterval = interval }
                            }
                        }
                    }
                }
            });

            Assert.Equal(expectedInterval, environmentSettings.CpuProfilerCallStackInterval);
            Assert.Equal(expectedInterval, yamlSettings.CpuProfilerCallStackInterval);
        }

        [Fact]
        internal void PluginSettings_DefaultValues()
        {
            var settings = PluginSettings.FromDefaultSources();

            Assert.Equal("none", settings.Realm);
            Assert.Null(settings.AccessToken);
            Assert.True(settings.TraceResponseHeaderEnabled);
            Assert.False(settings.HighResolutionTimerEnabled);
            Assert.Equal("http://localhost:4318/v1/logs", settings.ProfilerLogsEndpoint.ToString());
            Assert.False(settings.CpuProfilerEnabled);
            Assert.False(settings.SnapshotsEnabled);
            Assert.Equal(10000u, settings.CpuProfilerCallStackInterval);
            Assert.Equal(3000u, settings.ProfilerHttpClientTimeout);
            Assert.Equal(500u, settings.ProfilerExportInterval);
            Assert.False(settings.OpAmpRemoteConfigEnabled);
            Assert.Equal(TimeSpan.FromSeconds(60), settings.OpAmpRemoteConfigThrottleInterval);
#if NET
            Assert.False(settings.MemoryProfilerEnabled);
            Assert.Equal(200u, settings.MemoryProfilerMaxMemorySamplesPerMinute);
#endif
        }

        [Fact]
        internal void PluginSettings_ReadsOpAmpRemoteConfigFromEnvironment()
        {
            var settings = new PluginSettings(new NameValueConfigurationSource(
                new NameValueCollection
                {
                    [ConfigurationKeys.Splunk.OpAmp.RemoteConfig] = "true"
                }));

            Assert.True(settings.OpAmpRemoteConfigEnabled);
        }

        [Theory]
        [InlineData("1500", 1500)]
        [InlineData("0", 0)]
        [InlineData("-1", 60_000)]
        [InlineData("invalid", 60_000)]
        internal void PluginSettings_ReadsRemoteConfigThrottleIntervalFromEnvironment(string interval, int expectedMilliseconds)
        {
            var settings = new PluginSettings(new NameValueConfigurationSource(
                new NameValueCollection
                {
                    ["SPLUNK_OPAMP_REMOTE_CONFIG_THROTTLE_INTERVAL"] = interval
                }));

            Assert.Equal(TimeSpan.FromMilliseconds(expectedMilliseconds), settings.OpAmpRemoteConfigThrottleInterval);
        }

        [Fact]
        internal void PluginSettings_DisablesOpAmpRemoteConfigWhenYamlFeatureIsOmitted()
        {
            var settings = new PluginSettings(
                new YamlRoot
                {
                    OpampDevelopment = new OpampDevelopment
                    {
                        Features = new Features()
                    }
                });

            Assert.False(settings.OpAmpRemoteConfigEnabled);
        }

        [Theory]
        [InlineData("stable.yaml", "stable.yaml")]
        [InlineData("", "config.yaml")]
        [InlineData(null, "config.yaml")]
        internal void ResolveFileBasedConfigFileName_UsesConfiguredOrDefaultFileName(
            string? stableFileName,
            string expectedFileName)
        {
            var fileName = PluginSettingsHelper.ResolveFileBasedConfigFileName(stableFileName);

            Assert.Equal(expectedFileName, fileName);
        }

        private static void ClearEnvVars()
        {
            Environment.SetEnvironmentVariable(ConfigurationKeys.FileBasedConfiguration.Enabled, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.FileBasedConfiguration.FileName, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.Realm, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.AccessToken, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.TraceResponseHeaderEnabled, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.OpAmp.RemoteConfig, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.OpAmp.RemoteConfigThrottleInterval, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.AlwaysOnProfiler.CpuProfilerEnabled, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.AlwaysOnProfiler.CallStackInterval, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.AlwaysOnProfiler.ProfilerLogsEndpoint, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.AlwaysOnProfiler.ProfilerExportTimeout, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.AlwaysOnProfiler.ProfilerExportInterval, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.Snapshots.Enabled, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.Snapshots.SamplingIntervalMs, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.Snapshots.SelectionRate, null);
#if NET
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.AlwaysOnProfiler.MemoryProfilerEnabled, null);
            Environment.SetEnvironmentVariable(ConfigurationKeys.Splunk.AlwaysOnProfiler.ProfilerMaxMemorySamples, null);
#endif
        }
    }
}
