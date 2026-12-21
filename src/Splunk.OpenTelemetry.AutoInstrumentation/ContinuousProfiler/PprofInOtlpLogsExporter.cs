// <copyright file="PprofInOtlpLogsExporter.cs" company="Splunk Inc.">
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

using OpenTelemetry.AutoInstrumentation.PluginApi.ContinuousProfiling;
using OpenTelemetry.AutoInstrumentation.PluginApi.SelectiveSampling;

namespace Splunk.OpenTelemetry.AutoInstrumentation.ContinuousProfiler;

internal class PprofInOtlpLogsExporter : IContinuousProfilerExporter, ISelectiveSamplerExporter
{
    private readonly ISampleExporter _sampleExporter;
    private readonly NativeFormatParser _nativeFormatParser;

    public PprofInOtlpLogsExporter(SampleProcessor sampleProcessor, ISampleExporter sampleExporter, NativeFormatParser nativeFormatParser)
    {
        SampleProcessor = sampleProcessor;
        _sampleExporter = sampleExporter;
        _nativeFormatParser = nativeFormatParser;
    }

    public SampleProcessor SampleProcessor { get; }

    public void ExportThreadSamples(byte[] buffer, int read, uint samplingInterval, CancellationToken cancellationToken)
    {
        var threadSamples = _nativeFormatParser.ParseThreadSamples(buffer, read);
        var logRecord = SampleProcessor.ProcessThreadSamples(threadSamples, samplingInterval);
        if (logRecord != null)
        {
            _sampleExporter.Export(logRecord, cancellationToken);
        }
    }

    public void ExportAllocationSamples(byte[] buffer, int read, CancellationToken cancellationToken)
    {
#if NET
        var allocationSamples = _nativeFormatParser.ParseAllocationSamples(buffer, read);
        var logRecord = SampleProcessor.ProcessAllocationSamples(allocationSamples);
        if (logRecord != null)
        {
            _sampleExporter.Export(logRecord, cancellationToken);
        }
#endif
    }

    public void ExportSelectedThreadSamples(byte[] buffer, int read, CancellationToken cancellationToken)
    {
        foreach (var (samplingInterval, samples) in _nativeFormatParser.ParseSelectiveSamplerSamples(buffer, read))
        {
            var logRecord = SampleProcessor.ProcessSnapshots(samples, samplingInterval);
            if (logRecord != null)
            {
                _sampleExporter.Export(logRecord, cancellationToken);
            }
        }
    }
}
