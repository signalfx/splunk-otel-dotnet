// <copyright file="Program.cs" company="Splunk Inc.">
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

using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using Microsoft.Extensions.Logging;
using TestApplication.Shared;

namespace TestApplication.Smoke;

public class Program
{
    public const string SourceName = "MyCompany.MyProduct.MyLibrary";

    public static void Main(string[] args)
    {
        var command = args.FirstOrDefault();
        if (command == "--print-environment")
        {
            Console.WriteLine("Child environment variables:");
            foreach (var name in args.Skip(1))
            {
                Console.WriteLine($"\t{name}={Environment.GetEnvironmentVariable(name)}");
            }

            return;
        }

        ConsoleHelper.WriteSplashScreen(args);

        // This is needed to verify OpAmp effective config reporting when ILogger integration is used.
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddConsole());
        var logger = loggerFactory.CreateLogger<Program>();

        if (command == "--print-child-environment")
        {
            PrintChildEnvironment(args.Skip(1));
            return;
        }

        if (Environment.GetEnvironmentVariable("SKIP_TELEMETRY_EMISSION") == "true")
        {
            WaitIfLongRunning();
            return;
        }

        if (args.Length != 1 || args[0] != "--logs-only")
        {
            if (args.Length != 2)
            {
                throw new InvalidOperationException("Missing arguments. Provide server port with --test-server-port <test-server-port>.");
            }

            var testServerPort = int.Parse(args[1], CultureInfo.InvariantCulture);
            EmitTraces(testServerPort);
            EmitMetrics();
        }

        EmitLogs(logger);

        WaitIfLongRunning();
    }

    private static void PrintChildEnvironment(IEnumerable<string> variableNames)
    {
        var arguments = $"--print-environment {string.Join(" ", variableNames)}";
        var applicationPath = typeof(Program).Assembly.Location;
#if NETFRAMEWORK
        var startInfo = new ProcessStartInfo(applicationPath, arguments);
#else
        var startInfo = new ProcessStartInfo("dotnet", $"\"{applicationPath}\" {arguments}");
#endif
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        startInfo.RedirectStandardOutput = true;

        // Run the probe before any child instrumentation can modify the reported values.
        startInfo.EnvironmentVariables.Remove("DOTNET_STARTUP_HOOKS");
        startInfo.EnvironmentVariables["CORECLR_ENABLE_PROFILING"] = "0";
        startInfo.EnvironmentVariables["COR_ENABLE_PROFILING"] = "0";

        using var child = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start the child environment probe.");
        var output = child.StandardOutput.ReadToEndAsync();
        if (!child.WaitForExit(30_000))
        {
            child.Kill();
            throw new TimeoutException("The child environment probe timed out.");
        }

        if (child.ExitCode != 0)
        {
            throw new InvalidOperationException($"The child environment probe exited with code {child.ExitCode}.");
        }

        Console.Write(output.GetAwaiter().GetResult());
    }

    private static void WaitIfLongRunning()
    {
        // The "LONG_RUNNING" environment variable is used by tests that access/receive
        // data that takes time to be produced.
        if (Environment.GetEnvironmentVariable("LONG_RUNNING") == "true")
        {
            // In this case it is necessary to ensure that the test has a chance to read the
            // expected data, only by keeping the application alive for some time that can
            // be ensured. Anyway, tests that set "LONG_RUNNING" env var to true are expected
            // to kill the process directly.
            Console.WriteLine("LONG_RUNNING is true, waiting for process to be killed...");
            Thread.Sleep(Timeout.Infinite);
        }
    }

    private static void EmitTraces(int testServerPort)
    {
        var myActivitySource = new ActivitySource(SourceName, "1.0.0");

        using (var activity = myActivitySource.StartActivity("SayHello"))
        {
            activity?.SetTag("foo", 1);
            activity?.SetTag("bar", "Hello, World!");
            activity?.SetTag("baz", new[] { 1, 2, 3 });

            activity?.SetTag("long", new string('*', 13000));
        }

        using var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(5)
        };

        try
        {
            client.GetStringAsync(new Uri($"http://localhost:{testServerPort}/test")).Wait();
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
        }
    }

    private static void EmitMetrics()
    {
        var myMeter = new Meter(SourceName, "1.0");
        var myFruitCounter = myMeter.CreateCounter<int>("MyFruitCounter");

        myFruitCounter.Add(1, new KeyValuePair<string, object?>("name", "apple"));
    }

    private static void EmitLogs(ILogger<Program> logger)
    {
        logger.LogInformation("SmokeTest app log");
    }
}
