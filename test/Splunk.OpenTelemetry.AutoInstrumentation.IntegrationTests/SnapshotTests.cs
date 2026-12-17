// <copyright file="SnapshotTests.cs" company="Splunk Inc.">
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

using OpenTelemetry.Proto.Common.V1;
using Splunk.OpenTelemetry.AutoInstrumentation.IntegrationTests.Helpers;
using Xunit.Abstractions;

namespace Splunk.OpenTelemetry.AutoInstrumentation.IntegrationTests
{
    public class SnapshotTests : TestHelper
    {
        public SnapshotTests(ITestOutputHelper output)
            : base("Snapshots", output)
        {
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task SubmitSnapshots(bool isFileBased)
        {
            EnableBytecodeInstrumentation();
            if (isFileBased)
            {
                EnableFileBasedConfig();
            }
            else
            {
                SetEnvironmentVariable("SPLUNK_SNAPSHOT_PROFILER_ENABLED", "true");
                SetEnvironmentVariable("SPLUNK_SNAPSHOT_SAMPLING_INTERVAL", "300");
                SetEnvironmentVariable("SPLUNK_SNAPSHOT_SELECTION_PROBABILITY", "1.0");
                SetEnvironmentVariable("SPLUNK_PROFILER_EXPORT_TIMEOUT", "10000");
                // Disable to ensure trace starts on the server side.
                SetEnvironmentVariable("OTEL_DOTNET_AUTO_TRACES_HTTPCLIENT_INSTRUMENTATION_ENABLED", "false");
            }

            using var logsCollector = new MockContinuousProfilerCollector(Output);
            SetExporter(logsCollector);
            var expectedStackTrace = string.Join("\n", CreateExpectedStackTrace());
            await RunTestApplicationUntilAsync(
                new(),
                cancellationToken => logsCollector.AssertProfileReceivedAsync(
                    request => ProfilerTestHelpers.GetProfilesWithAttribute(request, "profiling.instrumentation.source", "snapshot")
                        .Any(profile => ProfilerTestHelpers.GetContainsStackTraceCount(profile, expectedStackTrace) > 0),
                    "a snapshot profile containing the expected stack trace",
                    cancellationToken));
            var logsData = logsCollector.GetAllLogs();

            Assert.True(logsData.Length > 0);

            var expectedAttributes = GetExpectedLogRecordAttributes();

            var stackTraceForClassHierarchyCount = 0;

            // The controller blocks for 1,000 ms and the profiler samples every 300 ms.
            const int maxMatchCount = 4;

            foreach (var data in logsData)
            {
                var dataResourceLog = data.ResourceLogs[0];
                var instrumentationLibraryLogs = dataResourceLog.ScopeLogs[0];
                var logRecords = instrumentationLibraryLogs.LogRecords;

                var profiles = logRecords.Select(ProfilerTestHelpers.ReadProfile);
                stackTraceForClassHierarchyCount += profiles.Sum(profile => ProfilerTestHelpers.GetContainsStackTraceCount(profile, expectedStackTrace));

                ProfilerTestHelpers.AllShouldHaveBasicAttributes(logRecords, expectedAttributes);
                ProfilerTestHelpers.RecordsContainFrameCountAttribute(logRecords);
                ProfilerTestHelpers.ResourceContainsExpectedAttributes(dataResourceLog.Resource, "TestApplication.Snapshots");
                ProfilerTestHelpers.HasNameAndVersionSet(instrumentationLibraryLogs.Scope);

                logRecords.Clear();
            }

            Assert.InRange(stackTraceForClassHierarchyCount, 1, maxMatchCount);
        }

        private static List<KeyValue> GetExpectedLogRecordAttributes()
        {
            return ProfilerTestHelpers.ConstantValuedAttributes("cpu")
                .Concat(
                [
                    new KeyValue
                    {
                        Key = "profiling.instrumentation.source",
                        Value = new AnyValue { StringValue = "snapshot" }
                    }
                ])
                .ToList();
        }

        private static IEnumerable<string> CreateExpectedStackTrace()
        {
            var stackTrace = new List<string>
            {
                "System.Threading.Thread.Sleep(System.Int32)",
                "TestApplication.Snapshots.Controllers.WeatherForecastController.Get()"
            };

            return stackTrace;
        }
    }
}
#endif
