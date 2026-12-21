// <copyright file="MockLogsCollector.cs" company="Splunk Inc.">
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

// Copyright The OpenTelemetry Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using System.Text;
#if NET
using System.Threading.Channels;
#endif
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Logs.V1;
using Xunit.Abstractions;

#if NET
using Microsoft.AspNetCore.Http;
using OpenTelemetry.Proto.Resource.V1;
#endif

namespace Splunk.OpenTelemetry.AutoInstrumentation.IntegrationTests.Helpers;

internal sealed class MockLogsCollector : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly TestHttpServer _listener;
    private readonly BlockingCollection<LogRecord> _logs = new(100); // bounded to avoid memory leak

#if NET
    // _logs retains received records for timeout diagnostics. The assertion reads this channel
    // to match records with their resources after the HTTP response completes. Handlers add each
    // record to _logs first, and the smoke tests retain those entries, so _logs bounds this queue.
    private readonly Channel<(LogRecord Record, Resource? Resource)> _completedLogs =
        Channel.CreateUnbounded<(LogRecord, Resource?)>();
#endif

    private CollectedExpectation? _collectedExpectation;

    public MockLogsCollector(ITestOutputHelper output, string host = "localhost")
    {
        _output = output;

#if NETFRAMEWORK
        _listener = new(output, HandleHttpRequests, host, "/v1/logs/");
#else
        _listener = new(output, nameof(MockLogsCollector), new PathHandler(HandleHttpRequests, "/v1/logs"), MockCollectorHealthZ.CreateHealthZHandler());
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

    public OtlpResourceExpector ResourceExpector { get; } = new();

#if NET
    public async Task AssertLogResponseAsync(
        Func<LogRecord, bool> matchesLog,
        string expectedLog,
        CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                var (logRecord, resource) = await _completedLogs.Reader.ReadAsync(cancellationToken);
                if (matchesLog(logRecord))
                {
                    Assert.NotNull(resource);
                    ResourceExpector.Collect(resource);
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Assert.Fail($"Timed out waiting for the collector's response to {expectedLog}. {DescribeReceivedLogBodies()}");
        }
    }
#endif

    public void Dispose()
    {
        WriteOutput($"Shutting down. Total logs requests received: '{_logs.Count}'");
        ResourceExpector.Dispose();
        _logs.Dispose();
        _listener.Dispose();
    }

    public void ExpectCollected(Func<ICollection<LogRecord>, bool> collectedExpectation, string description)
    {
        _collectedExpectation = new(collectedExpectation, description);
    }

    public void AssertCollected()
    {
        if (_collectedExpectation == null)
        {
            throw new InvalidOperationException("Expectation for collected logs was not set");
        }

        var collected = _logs.ToArray();

        if (!_collectedExpectation.Predicate(collected))
        {
            FailCollectedExpectation(_collectedExpectation.Description, collected);
        }
    }

    public void AssertEmpty(TimeSpan? timeout = null)
    {
        timeout ??= TestTimeout.NoExpectation;
        if (_logs.TryTake(out var logRecord, timeout.Value))
        {
            Assert.Fail($"Expected nothing, but got: {logRecord}");
        }
    }

    private static void FailCollectedExpectation(string? collectedExpectationDescription, LogRecord[] collectedLogRecords)
    {
        var message = new StringBuilder();
        message.AppendLine($"Collected logs expectation failed: {collectedExpectationDescription}");
        message.AppendLine("Collected logs:");
        foreach (var logRecord in collectedLogRecords)
        {
            message.AppendLine($"    \"{logRecord}\"");
        }

        Assert.Fail(message.ToString());
    }

    private static IEnumerable<LogRecord> GetLogRecords(ResourceLogs resourceLogs)
    {
        return resourceLogs.ScopeLogs.SelectMany(scope => scope.LogRecords);
    }

#if NETFRAMEWORK
    private void HandleHttpRequests(HttpListenerContext ctx)
    {
        var logsMessage = ExportLogsServiceRequest.Parser.ParseFrom(ctx.Request.InputStream);
        HandleLogsMessage(logsMessage);

        ctx.GenerateEmptyProtobufResponse<ExportLogsServiceResponse>();
    }
#else
    private string DescribeReceivedLogBodies()
    {
        var logs = _logs.ToArray();
        if (logs.Length == 0)
        {
            return "The collector received no log records.";
        }

        var bodies = logs.Select(log => $"  {log.Body?.ToString() ?? "<missing body>"}");
        return $"Received log bodies{Environment.NewLine}{string.Join(Environment.NewLine, bodies)}";
    }

    private async Task HandleHttpRequests(HttpContext ctx)
    {
        using var bodyStream = await ctx.ReadBodyToMemoryAsync();
        var logsMessage = ExportLogsServiceRequest.Parser.ParseFrom(bodyStream);
        HandleLogsMessage(logsMessage);

        await ctx.GenerateEmptyProtobufResponseAsync<ExportLogsServiceResponse>();

        if (ctx.RequestAborted.IsCancellationRequested)
        {
            return;
        }

        foreach (var resourceLogs in logsMessage.ResourceLogs)
        {
            foreach (var logRecord in GetLogRecords(resourceLogs))
            {
                _completedLogs.Writer.TryWrite((logRecord, resourceLogs.Resource));
            }
        }
    }
#endif

    private void HandleLogsMessage(ExportLogsServiceRequest logsMessage)
    {
        foreach (var resourceLogs in logsMessage.ResourceLogs)
        {
#if NETFRAMEWORK
            ResourceExpector.Collect(resourceLogs.Resource);
#endif
            foreach (var logRecord in GetLogRecords(resourceLogs))
            {
                _logs.Add(logRecord);
            }
        }
    }

    private void WriteOutput(string msg)
    {
        const string name = nameof(MockLogsCollector);
        _output.WriteLine($"[{name}]: {msg}");
    }

    private class CollectedExpectation
    {
        public CollectedExpectation(Func<ICollection<LogRecord>, bool> predicate, string? description)
        {
            Predicate = predicate;
            Description = description;
        }

        public Func<ICollection<LogRecord>, bool> Predicate { get; }

        public string? Description { get; }
    }
}
