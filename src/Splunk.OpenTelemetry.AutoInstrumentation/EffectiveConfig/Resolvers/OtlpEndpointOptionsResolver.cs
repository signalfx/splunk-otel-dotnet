// <copyright file="OtlpEndpointOptionsResolver.cs" company="Splunk Inc.">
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

using System.Reflection;
using OpenTelemetry;
using OpenTelemetry.Exporter;

namespace Splunk.OpenTelemetry.AutoInstrumentation.EffectiveConfig.Resolvers;

internal static class OtlpEndpointOptionsResolver
{
    private const string TracesHttpSignalPath = "v1/traces";
    private const string TracesGrpcSignalPath = "opentelemetry.proto.collector.trace.v1.TraceService/Export";
    private const string LogsHttpSignalPath = "v1/logs";
    private const string LogsGrpcSignalPath = "opentelemetry.proto.collector.logs.v1.LogsService/Export";

    private static readonly PropertyInfo? AppendSignalPathToEndpointProperty =
        typeof(OtlpExporterOptions).GetProperty("AppendSignalPathToEndpoint", BindingFlags.Instance | BindingFlags.NonPublic);

    public static void ValidateCompatibility()
    {
        if (AppendSignalPathToEndpointProperty?.PropertyType != typeof(bool))
        {
            throw new MissingMemberException(
                typeof(OtlpExporterOptions).FullName,
                "AppendSignalPathToEndpoint");
        }
    }

    public static EffectiveOtlpEndpoint ResolveTraceEndpoint(OtlpExporterOptions options)
    {
        return ResolveEndpoint(options, TracesHttpSignalPath, TracesGrpcSignalPath);
    }

    public static EffectiveOtlpEndpoint ResolveLogEndpoint(OtlpExporterOptions options)
    {
        return ResolveEndpoint(options, LogsHttpSignalPath, LogsGrpcSignalPath);
    }

    private static EffectiveOtlpEndpoint ResolveEndpoint(OtlpExporterOptions options, string httpSignalPath, string grpcSignalPath)
    {
        var pipelineType = ResolvePipelineType(options.ExportProcessorType);

        // The SDK export client adds the signal path after the options are configured.
#pragma warning disable CS0618 // OtlpExportProtocol.Grpc is obsolete but still used by the SDK and specification.
        if (options.Protocol == OtlpExportProtocol.Grpc)
#pragma warning restore CS0618
        {
            return EffectiveOtlpEndpoint.Grpc(
                Format(AppendPathIfNotPresent(options.Endpoint, grpcSignalPath)),
                pipelineType);
        }

        if (options.Protocol != OtlpExportProtocol.HttpProtobuf)
        {
            throw new InvalidOperationException(
                $"The active OTLP exporter uses unsupported protocol {options.Protocol}.");
        }

        var endpoint = GetAppendSignalPathToEndpoint(options)
            ? AppendPathIfNotPresent(options.Endpoint, httpSignalPath)
            : options.Endpoint;

        return EffectiveOtlpEndpoint.Http(Format(endpoint), pipelineType);
    }

    private static EffectiveOtlpPipelineType ResolvePipelineType(ExportProcessorType processorType)
    {
        return processorType switch
        {
            ExportProcessorType.Batch => EffectiveOtlpPipelineType.Batch,
            ExportProcessorType.Simple => EffectiveOtlpPipelineType.Simple,
            _ => throw new InvalidOperationException(
                $"The active OTLP exporter uses unsupported processor type {processorType}.")
        };
    }

    private static bool GetAppendSignalPathToEndpoint(OtlpExporterOptions options)
    {
        ValidateCompatibility();
        return (bool)AppendSignalPathToEndpointProperty!.GetValue(options)!;
    }

    private static Uri AppendPathIfNotPresent(Uri endpoint, string path)
    {
        // Explicit signal endpoints should not get the same path appended twice.
        var absoluteUri = endpoint.AbsoluteUri;
        var separator = string.Empty;

        if (absoluteUri.EndsWith("/", StringComparison.Ordinal))
        {
            if (absoluteUri.EndsWith(string.Concat(path, "/"), StringComparison.OrdinalIgnoreCase))
            {
                return endpoint;
            }
        }
        else
        {
            if (absoluteUri.EndsWith(path, StringComparison.OrdinalIgnoreCase))
            {
                return endpoint;
            }

            separator = "/";
        }

        return new Uri(string.Concat(endpoint.AbsoluteUri, separator, path));
    }

    private static string Format(Uri endpoint)
    {
        return new UriBuilder(endpoint).Uri.AbsoluteUri;
    }
}
