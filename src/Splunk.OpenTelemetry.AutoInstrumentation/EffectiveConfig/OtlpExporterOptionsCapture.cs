// <copyright file="OtlpExporterOptionsCapture.cs" company="Splunk Inc.">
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

using System.Runtime.CompilerServices;
using OpenTelemetry.Exporter;

namespace Splunk.OpenTelemetry.AutoInstrumentation.EffectiveConfig;

internal sealed class OtlpExporterOptionsCapture<TProvider>
    where TProvider : class
{
    private readonly Lock _lock = new();
    private readonly List<OtlpExporterOptions> _pending = [];
    private readonly ConditionalWeakTable<TProvider, EffectiveOtlpEndpoint[]> _endpointsByProvider = new();
    private readonly Func<OtlpExporterOptions, EffectiveOtlpEndpoint> _resolveEndpoint;

    public OtlpExporterOptionsCapture(Func<OtlpExporterOptions, EffectiveOtlpEndpoint> resolveEndpoint)
    {
        _resolveEndpoint = resolveEndpoint;
    }

    public void Capture(OtlpExporterOptions options)
    {
        lock (_lock)
        {
            _pending.Add(options);
        }
    }

    public IReadOnlyList<EffectiveOtlpEndpoint> GetForProvider(TProvider provider)
    {
        lock (_lock)
        {
            if (!_endpointsByProvider.TryGetValue(provider, out var endpoints))
            {
                // Read the finalized options once the SDK has built the provider.
                endpoints = _pending.Select(_resolveEndpoint).ToArray();
                _endpointsByProvider.Add(provider, endpoints);
                _pending.Clear();
            }

            return endpoints;
        }
    }

    public void ClearPending()
    {
        lock (_lock)
        {
            _pending.Clear();
        }
    }
}
