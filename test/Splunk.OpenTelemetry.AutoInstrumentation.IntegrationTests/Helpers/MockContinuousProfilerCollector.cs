// <copyright file="MockContinuousProfilerCollector.cs" company="Splunk Inc.">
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

// <copyright file="MockLContinuousProfilerCollector.cs" company="OpenTelemetry Authors">
// Copyright The OpenTelemetry Authors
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

#nullable disable

using System.Collections.Concurrent;
#if NET
using System.Threading.Channels;
#endif
using OpenTelemetry.Proto.Collector.Logs.V1;
using Xunit.Abstractions;

#if NETFRAMEWORK
using System.Net;
#else
using Microsoft.AspNetCore.Http;
#endif

namespace Splunk.OpenTelemetry.AutoInstrumentation.IntegrationTests.Helpers;

public class MockContinuousProfilerCollector : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly TestHttpServer _listener;
    private readonly BlockingCollection<ExportLogsServiceRequest> _logs = new(100); // bounded to avoid memory leak
#if NET
    // Each completed request also occupies a slot in the bounded collection above.
    private readonly Channel<ExportLogsServiceRequest> _completedRequests = Channel.CreateUnbounded<ExportLogsServiceRequest>();
#endif

    public MockContinuousProfilerCollector(ITestOutputHelper output, string host = "localhost")
    {
        _output = output;

#if NETFRAMEWORK
        _listener = new(output, HandleHttpRequests, host, "/v1/logs/");
#else
        _listener = new(output, nameof(MockContinuousProfilerCollector), new PathHandler(HandleHttpRequests, "/v1/logs"), MockCollectorHealthZ.CreateHealthZHandler());
        MockCollectorHealthZ.WarmupHealthZEndpoint(output, _listener.BaseAddress);
#endif
    }

    /// <summary>
    /// Gets the address that this collector is bound to.
    /// </summary>
    public Uri BaseAddress { get => _listener.BaseAddress; }

    /// <summary>
    /// Gets the TCP port that this collector is listening on.
    /// </summary>
    public int Port { get => _listener.Port; }

    public ExportLogsServiceRequest[] GetAllLogs()
    {
        return _logs.ToArray();
    }

    public void Dispose()
    {
        WriteOutput($"Shutting down. Total logs requests received: '{_logs.Count}'");
        _logs.Dispose();
        _listener.Dispose();
    }

#if NETFRAMEWORK
    private void HandleHttpRequests(HttpListenerContext ctx)
    {
        var logsMessage = ExportLogsServiceRequest.Parser.ParseFrom(ctx.Request.InputStream);
        HandleLogsMessage(logsMessage);

        ctx.GenerateEmptyProtobufResponse<ExportLogsServiceResponse>();
    }
#else
    internal async Task AssertProfileReceivedAsync(
        Func<ExportLogsServiceRequest, bool> matchesProfile,
        string expectedProfile,
        CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                var request = await _completedRequests.Reader.ReadAsync(cancellationToken);
                if (matchesProfile(request))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Assert.Fail($"Timed out waiting for {expectedProfile}. The collector received {_logs.Count} profiling batches.");
        }
    }

    private async Task HandleHttpRequests(HttpContext ctx)
    {
        using var bodyStream = await ctx.ReadBodyToMemoryAsync();
        var logsMessage = ExportLogsServiceRequest.Parser.ParseFrom(bodyStream);
        HandleLogsMessage(logsMessage);

        await ctx.GenerateEmptyProtobufResponseAsync<ExportLogsServiceResponse>();
        _completedRequests.Writer.TryWrite(logsMessage);
    }
#endif

    private void HandleLogsMessage(ExportLogsServiceRequest logsMessage)
    {
        _logs.Add(logsMessage);
    }

    private void WriteOutput(string msg)
    {
        const string name = nameof(MockContinuousProfilerCollector);
        _output.WriteLine($"[{name}]: {msg}");
    }
}
