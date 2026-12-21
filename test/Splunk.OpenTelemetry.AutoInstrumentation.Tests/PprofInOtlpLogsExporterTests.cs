// <copyright file="PprofInOtlpLogsExporterTests.cs" company="Splunk Inc.">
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

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Splunk.OpenTelemetry.AutoInstrumentation.ContinuousProfiler;
using Splunk.OpenTelemetry.AutoInstrumentation.Pprof.Proto.Profile;
using Splunk.OpenTelemetry.AutoInstrumentation.Proto.Logs.V1;
using Splunk.OpenTelemetry.AutoInstrumentation.Vendors.ProtoBuf;

namespace Splunk.OpenTelemetry.AutoInstrumentation.Tests
{
    public class PprofInOtlpLogsExporterTests
    {
        [Theory]
        [InlineData(1000u)]
        [InlineData(2500u)]
        public void CpuSamplesUseTheContinuousProfilerInterval(uint samplingInterval)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write((byte)0x01); // CPU batch start
            writer.Write(BinaryPrimitives.ReverseEndianness(2)); // CPU buffer version
            writer.Write(BinaryPrimitives.ReverseEndianness(100L)); // capture time
            writer.Write((byte)0x02); // CPU sample
            WriteThreadSample(writer);
            writer.Write((byte)0x06); // CPU batch end

            var testExporter = new TestSampleExporter();
            var exporter = new PprofInOtlpLogsExporter(new SampleProcessor(), testExporter, new NativeFormatParser());
            exporter.ExportThreadSamples(stream.ToArray(), (int)stream.Length, samplingInterval, CancellationToken.None);

            var record = Assert.Single(testExporter.Records);
            // For continuous profiling samples, `profiling.instrumentation.source` attribute can be omitted.
            Assert.DoesNotContain(record.Attributes, kv => kv.Key == "profiling.instrumentation.source");
            Assert.Equal(new long[] { samplingInterval }, ReadPeriods(record));
        }

        [Fact]
        public void SelectedThreadSamplesUseTheIntervalFromEachNativeBatch()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            WriteSelectiveBatch(writer, 40, 100);
            WriteSelectiveBatch(writer, 40, 140);
            WriteSelectiveBatch(writer, 80, 220);

            var testExporter = new TestSampleExporter();
            var exporter = new PprofInOtlpLogsExporter(new SampleProcessor(), testExporter, new NativeFormatParser());
            exporter.ExportSelectedThreadSamples(stream.ToArray(), (int)stream.Length, CancellationToken.None);

            Assert.Collection(
                testExporter.Records,
                record => Assert.Equal(new long[] { 40, 40 }, ReadPeriods(record)),
                record => Assert.Equal(new long[] { 80 }, ReadPeriods(record)));
            Assert.All(testExporter.Records, record =>
                Assert.Contains(record.Attributes, kv => kv.Key == "profiling.instrumentation.source" && kv.Value.StringValue == "snapshot"));
        }

        private static void WriteSelectiveBatch(BinaryWriter writer, int samplingInterval, long timestamp)
        {
            writer.Write((byte)0x0A); // selective batch start
            writer.Write(BinaryPrimitives.ReverseEndianness(1)); // selective buffer version
            writer.Write(BinaryPrimitives.ReverseEndianness(samplingInterval));
            writer.Write((byte)0x09); // selective sample
            writer.Write(BinaryPrimitives.ReverseEndianness(timestamp));
            WriteThreadSample(writer);
            writer.Write((byte)0x0B); // selective batch end
        }

        private static void WriteThreadSample(BinaryWriter writer)
        {
            writer.Write(BinaryPrimitives.ReverseEndianness((short)6));
            writer.Write(Encoding.Unicode.GetBytes("thread"));
            writer.Write(0L); // trace ID high bits
            writer.Write(0L); // trace ID low bits
            writer.Write(0L); // span ID
            writer.Write(BinaryPrimitives.ReverseEndianness((short)-1)); // new frame
            writer.Write(BinaryPrimitives.ReverseEndianness((short)5));
            writer.Write(Encoding.Unicode.GetBytes("frame"));
            writer.Write((short)0); // end of stack
        }

        private static long[] ReadPeriods(LogRecord record)
        {
            using var stream = new MemoryStream(Convert.FromBase64String(record.Body.StringValue));
            using var gzip = new GZipStream(stream, CompressionMode.Decompress);
            var profile = Serializer.Deserialize<Profile>(gzip);
            return profile.Samples.Select(sample =>
                Assert.Single(sample.Labels, label => profile.StringTables[(int)label.Key] == "source.event.period").Num).ToArray();
        }
    }
}
#endif
