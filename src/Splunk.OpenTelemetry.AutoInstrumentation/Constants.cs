// <copyright file="Constants.cs" company="Splunk Inc.">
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

namespace Splunk.OpenTelemetry.AutoInstrumentation;

internal static class Constants
{
    // Callgraphs
    // Maximum/default values, are defined in GDI spec.
    public const double MaxSnapshotSelectionRate = 1.0;
    public const double DefaultSnapshotSelectionRate = 0.01;
    // Runtime suspensions done to collect thread samples often take ~0.25ms.
    public const int DefaultSnapshotSamplingIntervalMs = 40;
    public const bool DefaultHighResolutionTimer = false;

    // Cpu Profiler
    public const uint MinCpuSamplingIntervalMs = 1000;
    public const int DefaultSamplingInterval = 10000;

    // Memory Profiler
    public const int DefaultMaxMemorySamples = 200;

    // Profiler Exporter
    public const int DefaultProfilerExportTimeout = 3000;
    public const int DefaultProfilerExportInterval = 500;
    public const string DefaultProfilerLogsEndpoint = "http://localhost:4318/v1/logs";

    public const string None = "none";

    public const bool DefaultTraceResponseHeaderEnabled = true;

    public const string DefaultFileBasedConfigFileName = "config.yaml";

    public const int DefaultOpAmpRemoteConfigThrottleIntervalMilliseconds = 60_000;

    public static class Ingest
    {
        public const string TracesIngestTemplate = "https://ingest.{0}.observability.splunkcloud.com/v2/trace/otlp";
        public const string MetricsIngestTemplate = "https://ingest.{0}.observability.splunkcloud.com/v2/datapoint/otlp";
    }
}
