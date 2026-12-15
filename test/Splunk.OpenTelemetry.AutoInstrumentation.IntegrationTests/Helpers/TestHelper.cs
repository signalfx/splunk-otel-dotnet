// <copyright file="TestHelper.cs" company="Splunk Inc.">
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

using System.Diagnostics;
using System.Reflection;
#if NET
using OpenTelemetry.Proto.Collector.Logs.V1;
#endif
using Xunit.Abstractions;

namespace Splunk.OpenTelemetry.AutoInstrumentation.IntegrationTests.Helpers;

public abstract class TestHelper
{
    protected TestHelper(string testApplicationName, ITestOutputHelper output, string testApplicationType = "integrations")
    {
        Output = output;
        EnvironmentHelper = new EnvironmentHelper(testApplicationName, typeof(TestHelper), output, testApplicationType: testApplicationType);

        output.WriteLine($"Platform: {EnvironmentTools.GetPlatform()}");
        output.WriteLine($"Configuration: {EnvironmentTools.GetBuildConfiguration()}");
        output.WriteLine($"TargetFramework: {EnvironmentHelper.GetTargetFramework()}");
        output.WriteLine($".NET Core: {EnvironmentHelper.IsCoreClr()}");
        if (testApplicationType == "integrations")
        {
            output.WriteLine($"Profiler DLL: {EnvironmentHelper.GetProfilerPath()}");
        }
    }

    protected EnvironmentHelper EnvironmentHelper { get; }

    protected ITestOutputHelper Output { get; }

    public string GetTestAssemblyPath()
    {
        // Gets the path for the test assembly, not the shadow copy created by xunit.
#if NETFRAMEWORK
        // CodeBase is deprecated outside .NET Framework, instead of suppressing the error
        // build the code as per recommendation for each runtime.
        var codeBaseUrl = new Uri(Assembly.GetExecutingAssembly().CodeBase);
        var codeBasePath = Uri.UnescapeDataString(codeBaseUrl.AbsolutePath);
        var directory = Path.GetDirectoryName(codeBasePath);
        return Path.GetFullPath(directory);
#else
        return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
#endif
    }

    public void SetEnvironmentVariable(string key, string? value)
    {
        EnvironmentHelper.CustomEnvironmentVariables[key] = value;
    }

    public void RemoveEnvironmentVariable(string key)
    {
        EnvironmentHelper.CustomEnvironmentVariables.Remove(key);
    }

    internal void SetExporter(MockSpansCollector collector)
    {
        SetEnvironmentVariable("OTEL_TRACES_EXPORTER", "otlp");
        SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", collector.BaseAddress.AbsoluteUri);
    }

    internal void SetFileBasedExporter(MockSpansCollector collector)
    {
        SetEnvironmentVariable("OTEL_EXPORTER_OTLP_TRACES_ENDPOINT", new Uri(collector.BaseAddress, "/v1/traces").AbsoluteUri);
    }

    internal void SetExporter(MockMetricsCollector collector)
    {
        SetEnvironmentVariable("OTEL_METRICS_EXPORTER", "otlp");
        SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", collector.BaseAddress.AbsoluteUri);
    }

    internal void SetFileBasedExporter(MockMetricsCollector collector)
    {
        SetEnvironmentVariable("OTEL_EXPORTER_OTLP_METRICS_ENDPOINT", new Uri(collector.BaseAddress, "/v1/metrics").AbsoluteUri);
    }

    internal void SetExporter(MockLogsCollector collector)
    {
        SetEnvironmentVariable("OTEL_LOGS_EXPORTER", "otlp");
        SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", collector.BaseAddress.AbsoluteUri);
    }

    internal void SetFileBasedExporter(MockLogsCollector collector)
    {
        SetEnvironmentVariable("OTEL_EXPORTER_OTLP_LOGS_ENDPOINT", new Uri(collector.BaseAddress, "/v1/logs").AbsoluteUri);
    }

    internal void SetExporter(MockContinuousProfilerCollector collector)
    {
        SetEnvironmentVariable("SPLUNK_PROFILER_LOGS_ENDPOINT", new Uri(collector.BaseAddress, "/v1/logs").AbsoluteUri);
    }

    internal void EnableBytecodeInstrumentation()
    {
        SetEnvironmentVariable("CORECLR_ENABLE_PROFILING", "1");
    }

    internal void EnableDefaultExporters()
    {
        RemoveEnvironmentVariable("OTEL_TRACES_EXPORTER");
        RemoveEnvironmentVariable("OTEL_METRICS_EXPORTER");
        RemoveEnvironmentVariable("OTEL_LOGS_EXPORTER");
    }

    internal void EnableFileBasedConfig(string fileName = "config.yaml")
    {
        SetEnvironmentVariable("OTEL_EXPERIMENTAL_FILE_BASED_CONFIGURATION_ENABLED", "true");
        SetEnvironmentVariable("OTEL_CONFIG_FILE", Path.Combine(EnvironmentHelper.GetTestApplicationApplicationOutputDirectory(), fileName));
    }

    /// <summary>
    /// RunTestApplication starts the test application, wait up to DefaultProcessTimeout.
    /// Assertion exceptions are thrown if it timed out or the exit code is non-zero.
    /// </summary>
    /// <param name="testSettings">Test settings</param>
    /// <returns>A tuple containing the standard output, error output, and process ID.</returns>
    internal (string StandardOutput, string ErrorOutput, int ProcessId) RunTestApplication(TestSettings? testSettings = null)
    {
        // RunTestApplication starts the test application, wait up to DefaultProcessTimeout.
        // Assertion exceptions are thrown if it timed out or the exit code is non-zero.
        testSettings ??= new();
        using var process = StartTestApplication(testSettings);
        Output.WriteLine($"ProcessName: " + process?.ProcessName);
        using var helper = new ProcessHelper(process);

        Assert.NotNull(process);

        var processId = process!.Id;

        bool processTimeout = !process!.WaitForExit((int)TestTimeout.ProcessExit.TotalMilliseconds);
        if (processTimeout)
        {
            process.Kill();
        }

        Output.WriteLine("ProcessId: " + process.Id);
        Output.WriteLine("Exit Code: " + process.ExitCode);
        Output.WriteResult(helper);

        Assert.False(processTimeout, "Test application timed out");
        Assert.Equal(0, process.ExitCode);

        return (helper.StandardOutput, helper.ErrorOutput, processId);
    }

#if NET
    internal Task RunTestApplicationUntilProfileReceivedAsync(
        MockContinuousProfilerCollector collector,
        Func<ExportLogsServiceRequest, bool> matchesProfile,
        string expectedProfile)
    {
        return RunTestApplicationUntilAsync(
            new(),
            cancellationToken => collector.WaitForProfileAsync(matchesProfile, cancellationToken),
            expectedProfile,
            () => $"The collector received {collector.GetAllLogs().Length} profiling batches.");
    }

    /// <summary>
    /// Runs an app that waits for stdin to close, and stops it when the supplied condition completes.
    /// </summary>
    internal async Task RunTestApplicationUntilAsync(
        TestSettings testSettings,
        Func<CancellationToken, Task> waitForCompletion,
        string expectedCompletion,
        Func<string>? getTimeoutDetails = null)
    {
        using var process = StartTestApplication(testSettings, redirectStandardInput: true);
        Assert.NotNull(process);
        using var processOutput = new ProcessHelper(process);
        Output.WriteLine($"ProcessId: {process.Id}");

        var processExit = process.WaitForExitAsync();
        using var timeout = new CancellationTokenSource(TestTimeout.Expectation);
        try
        {
            var completion = waitForCompletion(timeout.Token);
            var completed = await Task.WhenAny(completion, processExit).WaitAsync(timeout.Token);
            Assert.True(completed == completion && !process.HasExited, $"The test application exited while waiting for {expectedCompletion}.");
            await completion;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            var message = $"Timed out waiting for {expectedCompletion}.";
            if (getTimeoutDetails != null)
            {
                message += " " + getTimeoutDetails();
            }

            Assert.Fail(message);
        }
        finally
        {
            try
            {
                timeout.Cancel();
                if (!process.HasExited)
                {
                    process.StandardInput.Close();
                }

                await processExit.WaitAsync(TestTimeout.ProcessExit);
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    await processExit.WaitAsync(TestTimeout.Expectation);
                }

                Output.WriteLine($"Exit Code: {process.ExitCode}");
                Output.WriteResult(processOutput);
            }
        }

        Assert.Equal(0, process.ExitCode);
    }

#endif

    internal Process? StartTestApplication(TestSettings? testSettings = null, bool redirectStandardInput = false)
    {
        // StartTestApplication starts the test application
        // and returns the Process instance for further interaction.
        testSettings ??= new();

        var startupMode = testSettings.StartupMode;
        if (startupMode == TestAppStartupMode.Auto)
        {
            startupMode = EnvironmentHelper.IsCoreClr() ? TestAppStartupMode.DotnetCLI : TestAppStartupMode.Exe;
        }

        // get path to test application that the profiler will attach to
        var testApplicationPath = EnvironmentHelper.GetTestApplicationPath(testSettings.PackageVersion, testSettings.Framework, startupMode);
        if (!File.Exists(testApplicationPath))
        {
            throw new Exception($"application not found: {testApplicationPath}");
        }

        if (startupMode == TestAppStartupMode.DotnetCLI)
        {
            Output.WriteLine($"DotnetCLI Starting Application: {testApplicationPath}");
            var executable = EnvironmentHelper.GetTestApplicationExecutionSource();
            var args = $"{testApplicationPath} {testSettings.Arguments ?? string.Empty}";
            return InstrumentedProcessHelper.Start(executable, args, EnvironmentHelper, redirectStandardInput);
        }
        else if (startupMode == TestAppStartupMode.Exe)
        {
            Output.WriteLine($"Starting Application: {testApplicationPath}");
            return InstrumentedProcessHelper.Start(testApplicationPath, testSettings.Arguments, EnvironmentHelper, redirectStandardInput);
        }
        else
        {
            throw new InvalidOperationException($"StartupMode '{startupMode}' has no logic defined.");
        }
    }
}
