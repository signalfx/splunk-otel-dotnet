// <copyright file="TestHttpServer.AspNetCore.cs" company="Splunk Inc.">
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

using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit.Abstractions;

namespace Splunk.OpenTelemetry.AutoInstrumentation.IntegrationTests.Helpers;

public class TestHttpServer : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _name;
    private readonly IHost _listener;

    public TestHttpServer(ITestOutputHelper output, string name, params PathHandler[] pathHandlers)
        : this(output, name, enableWebSockets: false, pathHandlers)
    {
    }

    internal TestHttpServer(ITestOutputHelper output, string name, bool enableWebSockets, params PathHandler[] pathHandlers)
    {
        _output = output;
        _name = name;

        _listener = new HostBuilder()
            .ConfigureWebHost(webHostBuilder =>
            {
                webHostBuilder
                    .UseKestrel(options =>
                        options.Listen(IPAddress.Loopback, 0)) // dynamic port
                    .Configure(x =>
                    {
                        if (enableWebSockets)
                        {
                            x.UseWebSockets();
                        }

                        foreach (var pathHandler in pathHandlers)
                        {
                            x.Map(pathHandler.Path, x =>
                            {
                                x.Run(pathHandler.Delegate);
                            });
                        }
                    });
            })
            .Build();

        _listener.Start();

        var server = _listener.Services.GetRequiredService<IServer>();
        var address = server.Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .First();
        BaseAddress = new Uri(address);
        Port = BaseAddress.Port;
        WriteOutput($"Listening on: {string.Join(',', pathHandlers.Select(handler => $"{address}{handler.Path}"))}");
    }

    /// <summary>
    /// Gets the address that this listener is bound to.
    /// </summary>
    public Uri BaseAddress { get; }

    /// <summary>
    /// Gets the TCP port that this listener is listening on.
    /// </summary>
    public int Port { get; }

    public static TestHttpServer CreateDefaultTestServer(ITestOutputHelper output)
    {
        return new TestHttpServer(output, "TestDefault", new PathHandler(HandleTestRequest, "/test"));
    }

    public void Dispose()
    {
        WriteOutput($"Shutting down");
        _listener.Dispose();
    }

    private static Task HandleTestRequest(HttpContext ctx)
    {
        ctx.Response.StatusCode = 200;
        return Task.CompletedTask;
    }

    private void WriteOutput(string msg)
    {
        _output.WriteLine($"[{_name}-{nameof(TestHttpServer)}]: {msg}");
    }
}

#endif
