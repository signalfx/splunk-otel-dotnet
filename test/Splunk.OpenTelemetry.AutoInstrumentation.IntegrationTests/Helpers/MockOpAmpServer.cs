// <copyright file="MockOpAmpServer.cs" company="Splunk Inc.">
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

#if NET
using System.Buffers;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Http;
#endif

using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Globalization;
using System.Net;
using System.Text;
using Google.Protobuf;
using OpAmp.Proto.V1;
using Xunit.Abstractions;

namespace Splunk.OpenTelemetry.AutoInstrumentation.IntegrationTests.Helpers;

internal sealed class MockOpAmpServer : IDisposable
{
#if NET
    // OpAMP v1 uses a single zero byte before the protobuf message.
    private const byte WebSocketHeader = 0x00;
    private const int MaxWebSocketMessageSize = 8 * 1024 * 1024;
#endif

    private readonly ITestOutputHelper _output;
    private readonly TestHttpServer _listener;
    private readonly Action<AgentToServer, ServerToAgent>? _configureRemoteConfigResponse;

    private readonly List<Expectation> _expectations = new();
    private readonly BlockingCollection<AgentToServer> _frames = new(10);
    private readonly object _effectiveConfigFramesLock = new();
    private readonly List<EffectiveConfigFrameSnapshot> _effectiveConfigFrames = [];
    private readonly ManualResetEventSlim _effectiveConfigReceived = new(false);
    private long _firstResponseFlags;

    public MockOpAmpServer(
        ITestOutputHelper output,
        string host = "localhost",
        ServerToAgentFlags firstResponseFlags = 0,
        Action<AgentToServer, ServerToAgent>? configureRemoteConfigResponse = null)
    {
        _output = output;
        _configureRemoteConfigResponse = configureRemoteConfigResponse;
        _firstResponseFlags = unchecked((long)firstResponseFlags);
#if NETFRAMEWORK
        _listener = new TestHttpServer(output, HandleHttpRequests, host, "/v1/opamp/");
#else
        _listener = new TestHttpServer(
            output,
            nameof(MockOpAmpServer),
            enableWebSockets: true,
            new PathHandler(HandleRequestAsync, "/v1/opamp"));
#endif
    }

    /// <summary>
    /// Gets the TCP port that this collector is listening on.
    /// </summary>
    public int Port => _listener.Port;

    public void Expect(Func<AgentToServer, bool>? predicate = null, string? description = null)
    {
        predicate ??= _ => true;
        _expectations.Add(new Expectation(predicate, description));
    }

    public void AssertExpectations(TimeSpan? timeout = null)
    {
        if (_expectations.Count == 0)
        {
            throw new InvalidOperationException("Expectations were not set.");
        }

        var missingExpectations = new List<Expectation>(_expectations);
        var expectationsMet = new List<AgentToServer>();
        var additionalEntries = new List<AgentToServer>();

        timeout ??= TestTimeout.Expectation;
        using var cts = new CancellationTokenSource();

        try
        {
            cts.CancelAfter(timeout.Value);
            foreach (var frame in _frames.GetConsumingEnumerable(cts.Token))
            {
                var found = false;
                for (var i = missingExpectations.Count - 1; i >= 0; i--)
                {
                    var missingExpectation = missingExpectations[i];

                    if (!missingExpectation.Predicate(frame))
                    {
                        continue;
                    }

                    expectationsMet.Add(frame);
                    missingExpectations.RemoveAt(i);
                    found = true;
                    break;
                }

                if (!found)
                {
                    additionalEntries.Add(frame);
                    continue;
                }

                if (missingExpectations.Count == 0)
                {
                    return;
                }
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            FailExpectations(missingExpectations, expectationsMet, additionalEntries);
        }
        catch (OperationCanceledException)
        {
            FailExpectations(missingExpectations, expectationsMet, additionalEntries);
        }
    }

    public void AssertEmpty(TimeSpan? timeout = null)
    {
        timeout ??= TestTimeout.NoExpectation;
        if (_frames.TryTake(out var frame, timeout.Value))
        {
            Assert.Fail($"Expected nothing, but got: {frame}");
        }
    }

    public void ExpectEffectiveConfigPayload(
        string fileName,
        string contentType,
        Func<string, bool> payloadPredicate,
        string? description = null)
    {
        Expect(
            frame => TryReadEffectiveConfigPayload(frame, fileName, contentType, out var payload) && payloadPredicate(payload),
            description);
    }

    public string AssertEffectiveConfigPayloads(
        string fileName,
        string contentType,
        Func<string, bool> finalPayloadPredicate)
    {
        var frames = GetEffectiveConfigFrames();
        Assert.NotEmpty(frames);

        var fileCounts = frames.Select(frame => frame.Files.Count).ToArray();
        if (fileCounts.Any(count => count != 1))
        {
            Assert.Fail($"Expected each effective config frame to contain exactly one file, but received file counts: {string.Join(", ", fileCounts)}.");
        }

        var files = frames.SelectMany(frame => frame.Files).ToArray();
        Assert.All(files, file =>
        {
            Assert.Equal(fileName, file.Name);
            Assert.Equal(contentType, file.ContentType);
            Assert.False(string.IsNullOrWhiteSpace(file.Body));
        });

        var finalPayload = frames
            .OrderBy(frame => frame.SequenceNum)
            .Last()
            .Files[0]
            .Body;
        Assert.True(finalPayloadPredicate(finalPayload), "The final effective config payload did not contain the expected values.");
        return finalPayload;
    }

    public void AssertNoEffectiveConfigFrames(TimeSpan? timeout = null)
    {
        timeout ??= TestTimeout.NoExpectation;
        Assert.False(
            _effectiveConfigReceived.Wait(timeout.Value),
            "Expected no effective configuration frames.");
    }

    public void Dispose()
    {
        WriteOutput("Shutting down.");
        _listener.Dispose();
        _effectiveConfigReceived.Dispose();
        _frames.Dispose();
    }

    private static bool TryReadEffectiveConfigPayload(AgentToServer frame, string fileName, string contentType, out string payload)
    {
        payload = string.Empty;

        var configMap = frame.EffectiveConfig?.ConfigMap?.ConfigMap;
        if (configMap == null ||
            configMap.Count != 1 ||
            !configMap.TryGetValue(fileName, out var configFile) ||
            configFile.ContentType != contentType)
        {
            return false;
        }

        payload = configFile.Body.ToStringUtf8();
        return !string.IsNullOrWhiteSpace(payload);
    }

    private static void FailExpectations(
        List<Expectation> missingExpectations,
        List<AgentToServer> expectationsMet,
        List<AgentToServer> additionalEntries)
    {
        var message = new StringBuilder();
        message.AppendLine();

        message.AppendLine("Missing expectations:");
        foreach (var expectation in missingExpectations)
        {
            message.AppendLine(string.Format(CultureInfo.InvariantCulture, "  - \"{0}\"", expectation.Description));
        }

        message.AppendLine("Entries meeting expectations:");
        foreach (var frame in expectationsMet)
        {
            message.AppendLine(string.Format(CultureInfo.InvariantCulture, "    \"{0}\"", frame));
        }

        message.AppendLine("Additional entries:");
        foreach (var frame in additionalEntries)
        {
            message.AppendLine(string.Format(CultureInfo.InvariantCulture, "  + \"{0}\"", frame));
        }

        Assert.Fail(message.ToString());
    }

#if !NETFRAMEWORK
    private static async Task<AgentToServer?> ProcessReceiveAsync(HttpRequest request)
    {
        var reader = request.BodyReader;
        var messageBuffer = new ArrayBufferWriter<byte>();

        while (true)
        {
            var result = await reader.ReadAsync().ConfigureAwait(false);
            var buffer = result.Buffer;

            if (result.IsCanceled)
            {
                reader.AdvanceTo(buffer.End);
                return null;
            }

            foreach (var segment in buffer)
            {
                messageBuffer.Write(segment.Span);
            }

            reader.AdvanceTo(buffer.End);

            if (result.IsCompleted)
            {
                break;
            }
        }

        return AgentToServer.Parser.ParseFrom(messageBuffer.WrittenSpan);
    }
#endif

    private ServerToAgent HandleFrame(AgentToServer frame, CancellationToken cancellationToken = default)
    {
        RecordEffectiveConfigFrame(frame);

        var content = "This is a mock server frame for testing purposes.";
        var flags = unchecked((ulong)Interlocked.Exchange(ref _firstResponseFlags, 0));
        var responseFrame = new ServerToAgent
        {
            InstanceUid = frame.InstanceUid,
            Capabilities = (ulong)(ServerCapabilities.AcceptsStatus | ServerCapabilities.AcceptsEffectiveConfig),
            Flags = flags,
            CustomMessage = new CustomMessage
            {
                Data = ByteString.CopyFromUtf8(content),
                Type = "Utf8String",
            },
        };

        if (_configureRemoteConfigResponse != null)
        {
            responseFrame.Capabilities |= (ulong)ServerCapabilities.OffersRemoteConfig;
            _configureRemoteConfigResponse(frame, responseFrame);
        }

        // Let the response callback record its observations before assertions consume this frame.
        _frames.Add(frame, cancellationToken);
        return responseFrame;
    }

#if NETFRAMEWORK
    private void HandleHttpRequests(HttpListenerContext ctx)
    {
        var frame = AgentToServer.Parser.ParseFrom(ctx.Request.InputStream);
        var response = HandleFrame(frame).ToByteArray();

        ctx.Response.StatusCode = (int)HttpStatusCode.OK;
        ctx.Response.ContentType = "application/x-protobuf";
        ctx.Response.OutputStream.Write(response, 0, response.Length);
        ctx.Response.OutputStream.Close();
    }
#else
    private async Task HandleRequestAsync(HttpContext ctx)
    {
        if (ctx.WebSockets.IsWebSocketRequest)
        {
            await HandleWebSocketAsync(ctx).ConfigureAwait(false);
            return;
        }

        var frame = await ProcessReceiveAsync(ctx.Request).ConfigureAwait(false);
        if (frame == null)
        {
            return;
        }

        var response = HandleFrame(frame, ctx.RequestAborted).ToByteArray();

        ctx.Response.StatusCode = (int)HttpStatusCode.OK;
        ctx.Response.ContentType = "application/x-protobuf";
        await ctx.Response.Body.WriteAsync(response).ConfigureAwait(false);
        await ctx.Response.CompleteAsync().ConfigureAwait(false);
    }

    private async Task HandleWebSocketAsync(HttpContext ctx)
    {
        using var socket = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        var cancellationToken = ctx.RequestAborted;
        var messageBuffer = new ArrayBufferWriter<byte>();
        while (socket.State == WebSocketState.Open)
        {
            var chunk = await socket.ReceiveAsync(messageBuffer.GetMemory(4096), cancellationToken).ConfigureAwait(false);
            if (chunk.MessageType == WebSocketMessageType.Close)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cancellationToken).ConfigureAwait(false);
                return;
            }

            Assert.Equal(WebSocketMessageType.Binary, chunk.MessageType);
            messageBuffer.Advance(chunk.Count);
            Assert.InRange(messageBuffer.WrittenCount, 0, MaxWebSocketMessageSize);
            if (!chunk.EndOfMessage)
            {
                continue;
            }

            Assert.True(messageBuffer.WrittenCount > 0, "Expected an OpAMP WebSocket header.");
            Assert.Equal(WebSocketHeader, messageBuffer.WrittenSpan[0]);
            var frame = AgentToServer.Parser.ParseFrom(messageBuffer.WrittenSpan[1..]);
            messageBuffer.Clear();

            var response = HandleFrame(frame, cancellationToken);
            var responseBytes = new byte[1 + response.CalculateSize()];
            responseBytes[0] = WebSocketHeader;
            response.WriteTo(responseBytes.AsSpan(1));
            await socket.SendAsync(responseBytes.AsMemory(), WebSocketMessageType.Binary, true, cancellationToken).ConfigureAwait(false);
        }
    }
#endif

    private void RecordEffectiveConfigFrame(AgentToServer frame)
    {
        var effectiveConfig = frame.EffectiveConfig;
        if (effectiveConfig == null)
        {
            return;
        }

        _effectiveConfigReceived.Set();
        var files = effectiveConfig.ConfigMap?.ConfigMap
            .Select(file => new EffectiveConfigFileSnapshot(file.Key, file.Value.ContentType, file.Value.Body.ToStringUtf8()))
            .ToArray() ?? [];

        lock (_effectiveConfigFramesLock)
        {
            _effectiveConfigFrames.Add(new EffectiveConfigFrameSnapshot(frame.SequenceNum, files));
        }
    }

    private IReadOnlyList<EffectiveConfigFrameSnapshot> GetEffectiveConfigFrames()
    {
        lock (_effectiveConfigFramesLock)
        {
            return _effectiveConfigFrames.ToArray();
        }
    }

    private void WriteOutput(string msg)
    {
        _output.WriteLine($"[{nameof(MockOpAmpServer)}]: {msg}");
    }

    private sealed class EffectiveConfigFrameSnapshot
    {
        public EffectiveConfigFrameSnapshot(ulong sequenceNum, IReadOnlyList<EffectiveConfigFileSnapshot> files)
        {
            SequenceNum = sequenceNum;
            Files = files;
        }

        public ulong SequenceNum { get; }

        public IReadOnlyList<EffectiveConfigFileSnapshot> Files { get; }
    }

    private sealed class EffectiveConfigFileSnapshot
    {
        public EffectiveConfigFileSnapshot(string name, string contentType, string body)
        {
            Name = name;
            ContentType = contentType;
            Body = body;
        }

        public string Name { get; }

        public string ContentType { get; }

        public string Body { get; }
    }

    private sealed class Expectation
    {
        public Expectation(Func<AgentToServer, bool> predicate, string? description)
        {
            Predicate = predicate;
            Description = description;
        }

        public Func<AgentToServer, bool> Predicate { get; }

        public string? Description { get; }
    }
}
