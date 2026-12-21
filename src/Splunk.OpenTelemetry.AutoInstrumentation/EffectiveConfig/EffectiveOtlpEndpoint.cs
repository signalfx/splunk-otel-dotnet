// <copyright file="EffectiveOtlpEndpoint.cs" company="Splunk Inc.">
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

namespace Splunk.OpenTelemetry.AutoInstrumentation.EffectiveConfig;

internal readonly struct EffectiveOtlpEndpoint : IEquatable<EffectiveOtlpEndpoint>
{
    private readonly string? _canonicalEndpointIdentity;

    public EffectiveOtlpEndpoint(
        string endpoint,
        EffectiveOtlpExporterType exporterType,
        EffectiveOtlpPipelineType pipelineType)
    {
        endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var endpointUri) ||
            (endpointUri.Scheme != Uri.UriSchemeHttp && endpointUri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(endpointUri.Host))
        {
            throw new ArgumentException(
                "The OTLP endpoint must be an absolute HTTP or HTTPS URI with a host.",
                nameof(endpoint));
        }

        _canonicalEndpointIdentity = endpointUri.AbsoluteUri;
        Endpoint = SanitizeEndpoint(endpointUri);
        ExporterType = exporterType;
        PipelineType = pipelineType;
    }

    private EffectiveOtlpEndpoint(EffectiveOtlpEndpoint endpoint, EffectiveOtlpPipelineType pipelineType)
    {
        _canonicalEndpointIdentity = endpoint._canonicalEndpointIdentity;
        Endpoint = endpoint.Endpoint;
        ExporterType = endpoint.ExporterType;
        PipelineType = pipelineType;
    }

    public string Endpoint { get; }

    public EffectiveOtlpExporterType ExporterType { get; }

    public EffectiveOtlpPipelineType PipelineType { get; }

    public static EffectiveOtlpEndpoint Http(
        string endpoint,
        EffectiveOtlpPipelineType pipelineType = EffectiveOtlpPipelineType.Batch)
    {
        return new EffectiveOtlpEndpoint(endpoint, EffectiveOtlpExporterType.HttpProtobuf, pipelineType);
    }

    public static EffectiveOtlpEndpoint Grpc(
        string endpoint,
        EffectiveOtlpPipelineType pipelineType = EffectiveOtlpPipelineType.Batch)
    {
        return new EffectiveOtlpEndpoint(endpoint, EffectiveOtlpExporterType.Grpc, pipelineType);
    }

    public EffectiveOtlpEndpoint WithPipelineType(EffectiveOtlpPipelineType pipelineType)
    {
        return new EffectiveOtlpEndpoint(this, pipelineType);
    }

    public bool Equals(EffectiveOtlpEndpoint other)
    {
        return string.Equals(_canonicalEndpointIdentity, other._canonicalEndpointIdentity, StringComparison.Ordinal)
            && ExporterType == other.ExporterType
            && PipelineType == other.PipelineType;
    }

    public override bool Equals(object? obj)
    {
        return obj is EffectiveOtlpEndpoint other && Equals(other);
    }

    public override int GetHashCode()
    {
        unchecked
        {
            var hashCode = _canonicalEndpointIdentity == null
                ? 0
                : StringComparer.Ordinal.GetHashCode(_canonicalEndpointIdentity);
            hashCode = (hashCode * 397) ^ (int)ExporterType;
            return (hashCode * 397) ^ (int)PipelineType;
        }
    }

    public override string ToString()
    {
        return $"{PipelineType}:{ExporterType}:{Endpoint}";
    }

    private static string SanitizeEndpoint(Uri endpointUri)
    {
        if (string.IsNullOrEmpty(endpointUri.UserInfo) &&
            string.IsNullOrEmpty(endpointUri.Query) &&
            string.IsNullOrEmpty(endpointUri.Fragment))
        {
            return endpointUri.AbsoluteUri;
        }

        var redactedEndpoint = new UriBuilder(endpointUri)
        {
            UserName = string.Empty,
            Password = string.Empty,
            Query = string.Empty,
            Fragment = string.Empty,
        };
        return redactedEndpoint.Uri.AbsoluteUri;
    }
}
