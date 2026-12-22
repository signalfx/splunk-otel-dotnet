// <copyright file="OpAmpRemoteConfigurationListenerTests.cs" company="Splunk Inc.">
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
using System.Text;
using NSubstitute;
using OpenTelemetry.OpAmp.Client.Messages;
using Splunk.OpenTelemetry.AutoInstrumentation.Configuration.FileBasedConfiguration;
using Splunk.OpenTelemetry.AutoInstrumentation.Logging;
using Splunk.OpenTelemetry.AutoInstrumentation.RemoteConfig;

namespace Splunk.OpenTelemetry.AutoInstrumentation.Tests;

public class OpAmpRemoteConfigurationListenerTests
{
    private const string CpuProfilerRemoteConfiguration = """
        distribution:
          splunk:
            profiling:
              always_on:
                cpu_profiler:
        """;

    [Fact]
    public void HandleRemoteConfiguration_ReportsApplyingAndAppliedWhenConfigIsApplied()
    {
        var configHash = new byte[] { 1, 2, 3 };
        var reports = new List<RemoteConfigStatusReport>();
        var appliedCount = 0;
        var configuration = new YamlRoot();
        YamlRoot? appliedConfiguration = null;
        string? parsedYaml = null;
        var process = CreateProcessor(
            reports,
            () => appliedCount++,
            parsedConfiguration => appliedConfiguration = parsedConfiguration,
            parseYaml: yaml =>
            {
                parsedYaml = yaml;
                return configuration;
            });

        process(
            configHash,
            RemoteConfiguration.RemoteConfigContentType,
            Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration));

        Assert.Equal(1, appliedCount);
        Assert.Equal(CpuProfilerRemoteConfiguration, parsedYaml);
        Assert.Same(configuration, appliedConfiguration);
        Assert.Collection(
            reports,
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applied));
    }

    [Fact]
    public void HandleRemoteConfiguration_ReportsAppliedWithoutNotifyingUnchangedEffectiveConfig()
    {
        var reports = new List<RemoteConfigStatusReport>();
        var attempts = 0;
        var effectiveNotifications = 0;
        var dispatcher = new TestRemoteConfigDispatcher();
        var listener = new OpAmpRemoteConfigurationListener(
            () => effectiveNotifications++,
            reports.Add,
            _ => ++attempts == 1,
            parseYaml: _ => new YamlRoot(),
            queueProcessing: dispatcher.Queue,
            throttleInterval: TimeSpan.Zero);
        listener.StartProcessing();

        listener.HandleRemoteConfiguration([1], RemoteConfiguration.RemoteConfigContentType, Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration));
        dispatcher.RunNext();
        listener.HandleRemoteConfiguration([2], RemoteConfiguration.RemoteConfigContentType, Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration + "\n# Same settings"));
        dispatcher.RunNext();

        Assert.Equal(2, attempts);
        Assert.Equal(1, effectiveNotifications);
        Assert.Collection(
            reports,
            report => AssertReport(report, [1], RemoteConfigStatusCode.Applying),
            report => AssertReport(report, [1], RemoteConfigStatusCode.Applied),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applying),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applied));
    }

    [Theory]
    [InlineData(RemoteConfiguration.RemoteConfigContentType, RemoteConfigStatusCode.Applied, null)]
    [InlineData("text/plain", RemoteConfigStatusCode.Failed, null)]
    [InlineData(RemoteConfiguration.RemoteConfigContentType, RemoteConfigStatusCode.Applied, 35)]
    [InlineData(RemoteConfiguration.RemoteConfigContentType, RemoteConfigStatusCode.Applied, 67)]
    [InlineData(RemoteConfiguration.RemoteConfigContentType, RemoteConfigStatusCode.Applied, 0)]
    public void HandleRemoteConfiguration_AdmitsOffersAtTheIntervalFromReceipt(
        string contentType,
        RemoteConfigStatusCode expectedStatus,
        int? intervalMilliseconds)
    {
        var reports = new List<RemoteConfigStatusReport>();
        var parsedConfigurations = new List<string>();
        var applicationCount = 0;
        var effectiveNotifications = 0;
        var logger = Substitute.For<ILogger>();
        var timestamp = 0L;
        var intervalTicks = (((intervalMilliseconds ?? 60_000) * Stopwatch.Frequency) + 999) / 1000;
        var dispatcher = new TestRemoteConfigDispatcher();
        var listener = new OpAmpRemoteConfigurationListener(
            () => effectiveNotifications++,
            reports.Add,
            _ =>
            {
                applicationCount++;
                return true;
            },
            getTimestamp: () => timestamp,
            parseYaml: yaml =>
            {
                parsedConfigurations.Add(yaml);
                return new YamlRoot();
            },
            queueProcessing: dispatcher.Queue,
            throttleInterval: intervalMilliseconds is int milliseconds ? TimeSpan.FromMilliseconds(milliseconds) : null,
            logger: logger);
        listener.StartProcessing();

        const string updatedYaml = "distribution: {}";
        var updatedBody = Encoding.UTF8.GetBytes(updatedYaml);
        listener.HandleRemoteConfiguration([1], contentType, Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration));
        if (intervalTicks > 0)
        {
            listener.HandleRemoteConfiguration([2], contentType, updatedBody);
        }

        Assert.Empty(reports);
        Assert.Empty(parsedConfigurations);
        Assert.Equal(0, effectiveNotifications);

        timestamp = intervalTicks / 2;
        dispatcher.RunNext();
        var expectedError = expectedStatus == RemoteConfigStatusCode.Failed ? "Unsupported content type" : null;
        Assert.Collection(
            reports,
            report => AssertReport(report, [1], RemoteConfigStatusCode.Applying),
            report => AssertReport(report, [1], expectedStatus, expectedError));

        if (intervalTicks > 0)
        {
            timestamp = intervalTicks - 1;
            listener.HandleRemoteConfiguration([2], contentType, updatedBody);
            logger.Received(2).Warning("Discarding an OpAMP remote configuration update received before the throttle interval elapsed.");
        }

        var firstApplicationCount = expectedStatus == RemoteConfigStatusCode.Applied ? 1 : 0;
        timestamp = intervalTicks;
        Assert.False(dispatcher.HasQueuedWork);
        Assert.Equal(2, reports.Count);
        Assert.Equal(firstApplicationCount, effectiveNotifications);
        listener.HandleRemoteConfiguration([2], contentType, updatedBody);
        dispatcher.RunNext();

        Assert.Collection(
            reports.Skip(2),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applying),
            report => AssertReport(report, [2], expectedStatus, expectedError));
        Assert.Equal(firstApplicationCount * 2, applicationCount);
        Assert.Equal(firstApplicationCount * 2, effectiveNotifications);
        Assert.Equal(firstApplicationCount == 1 ? new[] { CpuProfilerRemoteConfiguration, updatedYaml } : Array.Empty<string>(), parsedConfigurations);
    }

    [Fact]
    public void HandleRemoteConfiguration_KeepsPendingPayloadForBodylessRepeatOfSameHash()
    {
        byte[] pendingHash = [1];
        var reports = new List<RemoteConfigStatusReport>();
        var configuration = new YamlRoot();
        var appliedConfigurations = new List<YamlRoot?>();
        var notifications = 0;
        var dispatcher = new TestRemoteConfigDispatcher();
        var listener = new OpAmpRemoteConfigurationListener(
            () => notifications++,
            reports.Add,
            parsedConfiguration =>
            {
                appliedConfigurations.Add(parsedConfiguration);
                return true;
            },
            parseYaml: _ => configuration,
            queueProcessing: dispatcher.Queue,
            throttleInterval: TimeSpan.Zero);
        listener.StartProcessing();

        listener.HandleRemoteConfiguration(pendingHash, RemoteConfiguration.RemoteConfigContentType, Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration));
        listener.HandleRemoteConfiguration(pendingHash, contentType: null, body: null);
        dispatcher.RunNext();

        Assert.Same(configuration, Assert.Single(appliedConfigurations));
        Assert.Equal(1, notifications);
        Assert.Collection(
            reports,
            report => AssertReport(report, pendingHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, pendingHash, RemoteConfigStatusCode.Applied));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleRemoteConfiguration_KeepsTheNewestOfferWhileTheWorkerIsQueued(bool stopBeforeProcessing)
    {
        var reports = new List<RemoteConfigStatusReport>();
        var effectiveNotifications = 0;
        var dispatcher = new TestRemoteConfigDispatcher();
        var listener = new OpAmpRemoteConfigurationListener(
            () => effectiveNotifications++,
            reports.Add,
            _ => true,
            parseYaml: _ => new YamlRoot(),
            queueProcessing: dispatcher.Queue,
            throttleInterval: TimeSpan.Zero);
        listener.StartProcessing();
        listener.HandleRemoteConfiguration([1], RemoteConfiguration.RemoteConfigContentType, Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration));

        var updatedBody = Encoding.UTF8.GetBytes("distribution: {}");
        try
        {
            await CompletesAsync(Task.Run(() => listener.HandleRemoteConfiguration([2], RemoteConfiguration.RemoteConfigContentType, updatedBody)));
            Assert.Empty(reports);
            if (stopBeforeProcessing)
            {
                listener.StopProcessing();
            }

            dispatcher.RunNext();
            Assert.Equal(stopBeforeProcessing ? 0 : 1, effectiveNotifications);

            if (stopBeforeProcessing)
            {
                Assert.Empty(reports);
                return;
            }

            Assert.Collection(
                reports,
                report => AssertReport(report, [2], RemoteConfigStatusCode.Applying),
                report => AssertReport(report, [2], RemoteConfigStatusCode.Applied));
        }
        finally
        {
            listener.StopProcessing();
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void HandleRemoteConfiguration_CancelsPendingChangeOnlyForEligibleRollback(bool intervalElapsed, bool differentHash)
    {
        var reports = new List<RemoteConfigStatusReport>();
        var timestamp = 0L;
        var dispatcher = new TestRemoteConfigDispatcher();
        var listener = new OpAmpRemoteConfigurationListener(
            () => { },
            reports.Add,
            _ => true,
            getTimestamp: () => timestamp,
            parseYaml: _ => new YamlRoot(),
            queueProcessing: dispatcher.Queue);
        listener.StartProcessing();

        var firstBody = Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration);
        var secondBody = Encoding.UTF8.GetBytes("distribution: {}");
        listener.HandleRemoteConfiguration([1], RemoteConfiguration.RemoteConfigContentType, firstBody);
        dispatcher.RunNext();

        timestamp = 60 * Stopwatch.Frequency;
        listener.HandleRemoteConfiguration([2], RemoteConfiguration.RemoteConfigContentType, secondBody);
        timestamp = (intervalElapsed ? 120 : 119) * Stopwatch.Frequency;
        byte[] rollbackHash = differentHash ? [3] : [1];
        listener.HandleRemoteConfiguration(rollbackHash, RemoteConfiguration.RemoteConfigContentType, firstBody);
        dispatcher.RunNext();

        if (intervalElapsed)
        {
            Assert.Equal(2, reports.Count);
            listener.HandleRemoteConfiguration([2], RemoteConfiguration.RemoteConfigContentType, secondBody);
            dispatcher.RunNext();
        }

        Assert.Collection(
            reports,
            report => AssertReport(report, [1], RemoteConfigStatusCode.Applying),
            report => AssertReport(report, [1], RemoteConfigStatusCode.Applied),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applying),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applied));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleRemoteConfiguration_KeepsLatestRollbackWhileAnotherOfferApplies(bool updateFails)
    {
        var reports = new List<RemoteConfigStatusReport>();
        var enteredApplication = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseApplication = new ManualResetEventSlim();
        var applicationCount = 0;
        var dispatcher = new TestRemoteConfigDispatcher();
        var listener = new OpAmpRemoteConfigurationListener(
            () => { },
            reports.Add,
            _ =>
            {
                if (++applicationCount == 2)
                {
                    enteredApplication.SetResult(true);
                    if (!releaseApplication.Wait(TimeSpan.FromSeconds(10)))
                    {
                        throw new TimeoutException("Timed out waiting to finish the active attempt.");
                    }

                    if (updateFails)
                    {
                        throw new InvalidOperationException("Application failed.");
                    }
                }

                return true;
            },
            parseYaml: _ => new YamlRoot(),
            queueProcessing: dispatcher.Queue,
            throttleInterval: TimeSpan.Zero);
        listener.StartProcessing();

        var firstBody = Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration);
        var secondBody = Encoding.UTF8.GetBytes("distribution: {}");
        var supersededBody = Encoding.UTF8.GetBytes("distribution:\n  splunk: {}");
        listener.HandleRemoteConfiguration([1], RemoteConfiguration.RemoteConfigContentType, firstBody);
        dispatcher.RunNext();
        listener.HandleRemoteConfiguration([2], RemoteConfiguration.RemoteConfigContentType, secondBody);

        try
        {
            var activeAttempt = Task.Run(dispatcher.RunNext);
            try
            {
                await CompletesAsync(enteredApplication.Task);
                await CompletesAsync(Task.Run(() =>
                {
                    listener.HandleRemoteConfiguration([3], RemoteConfiguration.RemoteConfigContentType, supersededBody);
                    listener.HandleRemoteConfiguration([1], RemoteConfiguration.RemoteConfigContentType, firstBody);
                }));
                Assert.False(dispatcher.HasQueuedWork);
            }
            finally
            {
                releaseApplication.Set();
                await CompletesAsync(activeAttempt);
            }

            dispatcher.RunNext();
            Assert.Collection(
                reports.Take(4),
                report => AssertReport(report, [1], RemoteConfigStatusCode.Applying),
                report => AssertReport(report, [1], RemoteConfigStatusCode.Applied),
                report => AssertReport(report, [2], RemoteConfigStatusCode.Applying),
                report => AssertReport(
                    report,
                    [2],
                    updateFails ? RemoteConfigStatusCode.Failed : RemoteConfigStatusCode.Applied,
                    updateFails ? "Application failed." : null));

            if (updateFails)
            {
                Assert.Equal(4, reports.Count);
            }
            else
            {
                Assert.Collection(
                    reports.Skip(4),
                    report => AssertReport(report, [1], RemoteConfigStatusCode.Applying),
                    report => AssertReport(report, [1], RemoteConfigStatusCode.Applied));
            }

            Assert.Equal(updateFails ? 2 : 3, applicationCount);
            Assert.False(dispatcher.HasQueuedWork);
        }
        finally
        {
            listener.StopProcessing();
        }
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(60, 119, false)]
    [InlineData(60, 120, true)]
    public void HandleRemoteConfiguration_EligibleInFlightRepeatCancelsPendingOffer(
        int intervalSeconds,
        int repeatAtSeconds,
        bool cancelsPending)
    {
        var reports = new List<RemoteConfigStatusReport>();
        var timestamp = 0L;
        var firstBody = Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration);
        var secondBody = Encoding.UTF8.GetBytes("distribution: {}");
        var applicationCount = 0;
        var dispatcher = new TestRemoteConfigDispatcher();
        OpAmpRemoteConfigurationListener? listener = null;
        listener = new OpAmpRemoteConfigurationListener(
            () => { },
            reports.Add,
            _ =>
            {
                if (++applicationCount == 1)
                {
                    timestamp = intervalSeconds * Stopwatch.Frequency;
                    listener!.HandleRemoteConfiguration([2], RemoteConfiguration.RemoteConfigContentType, secondBody);
                    timestamp = repeatAtSeconds * Stopwatch.Frequency;
                    listener.HandleRemoteConfiguration([1], RemoteConfiguration.RemoteConfigContentType, firstBody);
                }

                return true;
            },
            getTimestamp: () => timestamp,
            parseYaml: _ => new YamlRoot(),
            queueProcessing: dispatcher.Queue,
            throttleInterval: TimeSpan.FromSeconds(intervalSeconds));
        listener.StartProcessing();
        listener.HandleRemoteConfiguration([1], RemoteConfiguration.RemoteConfigContentType, firstBody);
        dispatcher.RunNext();

        Assert.Equal(!cancelsPending, dispatcher.HasQueuedWork);
        if (cancelsPending)
        {
            listener.HandleRemoteConfiguration([2], RemoteConfiguration.RemoteConfigContentType, secondBody);
        }

        dispatcher.RunNext();
        Assert.Equal(2, applicationCount);
        Assert.False(dispatcher.HasQueuedWork);
        Assert.Collection(
            reports,
            report => AssertReport(report, [1], RemoteConfigStatusCode.Applying),
            report => AssertReport(report, [1], RemoteConfigStatusCode.Applied),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applying),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applied));
    }

    [Theory]
    [InlineData(RemoteConfiguration.RemoteConfigContentType, "Application failed.", false)]
    [InlineData("text/plain", "Unsupported content type", false)]
    [InlineData(RemoteConfiguration.RemoteConfigContentType, "Invalid profiler settings.", true)]
    public void HandleRemoteConfiguration_DoesNotCancelPendingWorkWhenFailedHashIsReoffered(
        string failedContentType,
        string expectedError,
        bool isProfilerValidationFailure)
    {
        byte[] failedHash = [1];
        var failedBody = Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration);
        var secondBody = Encoding.UTF8.GetBytes("distribution: {}");
        var failedConfiguration = new YamlRoot();
        var reports = new List<RemoteConfigStatusReport>();
        var dispatcher = new TestRemoteConfigDispatcher();
        OpAmpRemoteConfigurationListener? listener = null;
        listener = new OpAmpRemoteConfigurationListener(
            () => { },
            report =>
            {
                reports.Add(report);
                if (report.LastRemoteConfigHash.Span.SequenceEqual(failedHash))
                {
                    if (report.Status == RemoteConfigStatusCode.Applying)
                    {
                        listener!.HandleRemoteConfiguration([2], RemoteConfiguration.RemoteConfigContentType, secondBody);
                    }
                    else if (report.Status == RemoteConfigStatusCode.Failed)
                    {
                        listener!.HandleRemoteConfiguration(failedHash, failedContentType, failedBody);
                    }
                }
            },
            configuration =>
            {
                if (ReferenceEquals(configuration, failedConfiguration))
                {
                    if (isProfilerValidationFailure)
                    {
                        throw new ProfilerRemoteConfigState.ValidationException(expectedError);
                    }

                    throw new InvalidOperationException(expectedError);
                }

                return true;
            },
            getTimestamp: () => 0,
            parseYaml: yaml => yaml == CpuProfilerRemoteConfiguration ? failedConfiguration : new YamlRoot(),
            queueProcessing: dispatcher.Queue,
            throttleInterval: TimeSpan.Zero);
        listener.StartProcessing();
        listener.HandleRemoteConfiguration(failedHash, failedContentType, failedBody);
        dispatcher.RunNext();
        dispatcher.RunNext();

        Assert.False(dispatcher.HasQueuedWork);
        Assert.Collection(
            reports,
            report => AssertReport(report, failedHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, failedHash, RemoteConfigStatusCode.Failed, expectedError),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applying),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applied));
    }

    [Fact]
    public void HandleRemoteConfiguration_AlreadyAppliedOffersLeaveTheIntervalUnchangedAfterAFailure()
    {
        var reports = new List<RemoteConfigStatusReport>();
        var timestamp = 0L;
        var logger = Substitute.For<ILogger>();
        var process = CreateProcessor(
            reports,
            getTimestamp: () => timestamp,
            throttleInterval: TimeSpan.FromSeconds(60),
            logger: logger);
        var originalBody = Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration);
        process([1], RemoteConfiguration.RemoteConfigContentType, originalBody);
        timestamp = 60 * Stopwatch.Frequency;
        process([2], "text/plain", originalBody);
        AssertReport(reports.Last(), [2], RemoteConfigStatusCode.Failed, "Unsupported content type");
        logger.ClearReceivedCalls();

        timestamp = 119 * Stopwatch.Frequency;
        process([1], RemoteConfiguration.RemoteConfigContentType, originalBody);
        process([3], RemoteConfiguration.RemoteConfigContentType, originalBody);
        Assert.Empty(logger.ReceivedCalls());
        Assert.Equal(4, reports.Count);

        timestamp = 120 * Stopwatch.Frequency;
        process([1], RemoteConfiguration.RemoteConfigContentType, originalBody);
        process([3], RemoteConfiguration.RemoteConfigContentType, originalBody);
        process([4], RemoteConfiguration.RemoteConfigContentType, Encoding.UTF8.GetBytes("distribution: {}"));
        Assert.Collection(
            reports.Skip(4),
            report => AssertReport(report, [4], RemoteConfigStatusCode.Applying),
            report => AssertReport(report, [4], RemoteConfigStatusCode.Applied));
    }

    [Fact]
    public void HandleRemoteConfiguration_AnAcceptedOfferRetainsItsReceiptIfItMatchesAtProcessingTime()
    {
        var reports = new List<RemoteConfigStatusReport>();
        var timestamp = 0L;
        var initialBody = Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration);
        var changedBody = Encoding.UTF8.GetBytes("distribution: {}");
        var appliedCount = 0;
        var dispatcher = new TestRemoteConfigDispatcher();
        OpAmpRemoteConfigurationListener? listener = null;
        listener = new OpAmpRemoteConfigurationListener(
            () => { },
            reports.Add,
            _ =>
            {
                if (++appliedCount == 1)
                {
                    timestamp = 60 * Stopwatch.Frequency;
                    listener!.HandleRemoteConfiguration([2], RemoteConfiguration.RemoteConfigContentType, initialBody);
                }

                return true;
            },
            getTimestamp: () => timestamp,
            parseYaml: _ => new YamlRoot(),
            queueProcessing: dispatcher.Queue);
        listener.StartProcessing();
        listener.HandleRemoteConfiguration([1], RemoteConfiguration.RemoteConfigContentType, initialBody);
        dispatcher.RunNext();
        dispatcher.RunNext();
        Assert.Equal(1, appliedCount);
        Assert.Equal(2, reports.Count);

        timestamp++;
        listener.HandleRemoteConfiguration([3], RemoteConfiguration.RemoteConfigContentType, changedBody);
        Assert.False(dispatcher.HasQueuedWork);

        timestamp = 120 * Stopwatch.Frequency;
        listener.HandleRemoteConfiguration([3], RemoteConfiguration.RemoteConfigContentType, changedBody);
        dispatcher.RunNext();
        Assert.Equal(2, appliedCount);
        AssertReport(reports.Last(), [3], RemoteConfigStatusCode.Applied);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HandleRemoteConfiguration_IgnoresConfigurationWhenHashIsEmpty(bool enableCpuProfiler)
    {
        var reports = new List<RemoteConfigStatusReport>();
        var appliedCount = 0;
        YamlRoot? appliedConfiguration = null;
        var process = CreateProcessor(reports, () => appliedCount++, configuration => appliedConfiguration = configuration);
        var yaml = enableCpuProfiler
            ? CpuProfilerRemoteConfiguration
            : "distribution:\n  splunk:\n    profiling: {}\n";

        process(
            Array.Empty<byte>(),
            RemoteConfiguration.RemoteConfigContentType,
            Encoding.UTF8.GetBytes(yaml));

        Assert.Null(appliedConfiguration);
        Assert.Equal(0, appliedCount);
        Assert.Empty(reports);
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("")]
    [InlineData(null)]
    public void HandleRemoteConfiguration_DoesNotRetryWhenContentTypeIsUnsupported(string? contentType)
    {
        var configHash = new byte[] { 4, 5, 6 };
        var reports = new List<RemoteConfigStatusReport>();
        var appliedCount = 0;
        var parseAttempts = 0;
        var applicationAttempts = 0;
        var timestamp = 0L;
        var process = CreateProcessor(
            reports,
            () => appliedCount++,
            _ => applicationAttempts++,
            () => timestamp,
            _ =>
            {
                parseAttempts++;
                return new YamlRoot();
            });

        foreach (var nextTimestamp in new[] { 0L, 30 * Stopwatch.Frequency, 60 * Stopwatch.Frequency, 3600 * Stopwatch.Frequency })
        {
            timestamp = nextTimestamp;
            process(configHash.ToArray(), contentType, Encoding.UTF8.GetBytes("{}"));
        }

        Assert.Equal(0, appliedCount);
        Assert.Equal(0, parseAttempts);
        Assert.Equal(0, applicationAttempts);
        Assert.Collection(
            reports,
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Failed, $"Unsupported content type '{contentType}'"));
    }

    [Fact]
    public void HandleRemoteConfiguration_DoesNotRetryWhenUtf8IsInvalid()
    {
        var configHash = new byte[] { 1, 2, 3 };
        var reports = new List<RemoteConfigStatusReport>();
        var appliedCount = 0;
        var parseAttempts = 0;
        var applicationAttempts = 0;
        var timestamp = 0L;
        var process = CreateProcessor(
            reports,
            () => appliedCount++,
            _ => applicationAttempts++,
            () => timestamp,
            _ =>
            {
                parseAttempts++;
                return new YamlRoot();
            });

        foreach (var nextTimestamp in new[] { 0L, 30 * Stopwatch.Frequency, 60 * Stopwatch.Frequency, 3600 * Stopwatch.Frequency })
        {
            timestamp = nextTimestamp;
            process(configHash.ToArray(), RemoteConfiguration.RemoteConfigContentType, [0xFF]);
        }

        Assert.Equal(0, appliedCount);
        Assert.Equal(0, parseAttempts);
        Assert.Equal(0, applicationAttempts);
        Assert.Collection(
            reports,
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Failed, string.Empty));
        Assert.False(string.IsNullOrEmpty(reports[1].ErrorMessage));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HandleRemoteConfiguration_DoesNotRetryWhenYamlParsingFails(bool previousConfigFailedTransiently)
    {
        var configHash = new byte[] { 4, 5, 6 };
        var body = Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration);
        var reports = new List<RemoteConfigStatusReport>();
        var appliedCount = 0;
        var parseAttempts = 0;
        var applicationAttempts = 0;
        var timestamp = 0L;
        var failValidation = false;
        var process = CreateProcessor(
            reports,
            () => appliedCount++,
            _ =>
            {
                applicationAttempts++;
                throw new InvalidOperationException("Temporary application failure.");
            },
            () => timestamp,
            _ =>
            {
                parseAttempts++;
                if (failValidation)
                {
                    throw new FormatException("Invalid YAML.");
                }

                return new YamlRoot();
            });

        if (previousConfigFailedTransiently)
        {
            process([1, 2, 3], RemoteConfiguration.RemoteConfigContentType, body);
        }

        var previousReportCount = reports.Count;
        failValidation = true;
        foreach (var nextTimestamp in new[] { 0L, 30 * Stopwatch.Frequency, 60 * Stopwatch.Frequency, 3600 * Stopwatch.Frequency })
        {
            timestamp = nextTimestamp;
            process(configHash.ToArray(), RemoteConfiguration.RemoteConfigContentType, body);
        }

        Assert.Equal(previousConfigFailedTransiently ? 2 : 1, parseAttempts);
        Assert.Equal(previousConfigFailedTransiently ? 1 : 0, applicationAttempts);
        Assert.Equal(0, appliedCount);
        Assert.Collection(
            reports.Skip(previousReportCount),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Failed, "Invalid YAML."));

        var nextConfigHash = new byte[] { 7, 8, 9 };
        failValidation = false;
        process(nextConfigHash, RemoteConfiguration.RemoteConfigContentType, body);
        timestamp += 30 * Stopwatch.Frequency;
        process(nextConfigHash, RemoteConfiguration.RemoteConfigContentType, body);

        Assert.Equal(previousConfigFailedTransiently ? 4 : 3, parseAttempts);
        Assert.Equal(previousConfigFailedTransiently ? 3 : 2, applicationAttempts);
        Assert.Collection(
            reports.Skip(previousReportCount + 2),
            report => AssertReport(report, nextConfigHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, nextConfigHash, RemoteConfigStatusCode.Failed, "Temporary application failure."),
            report => AssertReport(report, nextConfigHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, nextConfigHash, RemoteConfigStatusCode.Failed, "Temporary application failure."));
    }

    [Fact]
    public void HandleRemoteConfiguration_WaitsForTheSplunkConfigFileOnRetry()
    {
        var reports = new List<RemoteConfigStatusReport>();
        var timestamp = 0L;
        var appliedCount = 0;
        var process = CreateProcessor(
            reports,
            () => appliedCount++,
            getTimestamp: () => timestamp,
            throttleInterval: TimeSpan.FromSeconds(60));
        var updatedBody = Encoding.UTF8.GetBytes("distribution: {}");

        process([1], RemoteConfiguration.RemoteConfigContentType, Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration));
        timestamp = 10 * Stopwatch.Frequency;
        process([2], RemoteConfiguration.RemoteConfigContentType, updatedBody);
        timestamp = 60 * Stopwatch.Frequency;
        process([2], null, null);

        Assert.Equal(1, appliedCount);
        Assert.Equal(2, reports.Count);

        process([2], RemoteConfiguration.RemoteConfigContentType, updatedBody);

        Assert.Equal(2, appliedCount);
        Assert.Collection(
            reports.Skip(2),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applying),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applied));
    }

    [Theory]
    [InlineData(true, 60)]
    [InlineData(false, 5)]
    public void HandleRemoteConfiguration_SkippedFailureReplayDoesNotRestartTheThrottle(bool unsupportedContentType, int intervalSeconds)
    {
        var reports = new List<RemoteConfigStatusReport>();
        var timestamp = 0L;
        var failApplication = true;
        var process = CreateProcessor(
            reports,
            applyConfiguration: _ =>
            {
                if (failApplication)
                {
                    throw new InvalidOperationException("Temporary application failure.");
                }
            },
            getTimestamp: () => timestamp,
            throttleInterval: TimeSpan.FromSeconds(intervalSeconds));
        var contentType = unsupportedContentType ? "text/plain" : RemoteConfiguration.RemoteConfigContentType;
        var originalBody = Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration);

        process([1], contentType, originalBody);
        timestamp = intervalSeconds * Stopwatch.Frequency;
        process([1], contentType, originalBody);
        Assert.Equal(2, reports.Count);
        Assert.Equal(RemoteConfigStatusCode.Failed, reports.Last().Status);

        failApplication = false;
        process([2], RemoteConfiguration.RemoteConfigContentType, Encoding.UTF8.GetBytes("distribution: {}"));

        Assert.Collection(
            reports.Skip(2),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applying),
            report => AssertReport(report, [2], RemoteConfigStatusCode.Applied));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HandleRemoteConfiguration_DoesNotReportStatusAgainForAppliedConfigHash(bool repeatIncludesConfigFile)
    {
        var configHash = new byte[] { 10, 11, 12 };
        var reports = new List<RemoteConfigStatusReport>();
        var applicationAttempts = 0;
        var appliedCount = 0;
        var timestamp = 0L;
        var body = Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration);
        var process = CreateProcessor(
            reports,
            () => appliedCount++,
            _ => applicationAttempts++,
            () => timestamp);

        process(configHash, RemoteConfiguration.RemoteConfigContentType, body);

        foreach (var nextTimestamp in new[] { 0L, (30 * Stopwatch.Frequency) - 1, 30 * Stopwatch.Frequency, 60 * Stopwatch.Frequency, 3600 * Stopwatch.Frequency })
        {
            timestamp = nextTimestamp;
            process(configHash.ToArray(), RemoteConfiguration.RemoteConfigContentType, repeatIncludesConfigFile ? body : null);
        }

        Assert.Equal(1, applicationAttempts);
        Assert.Equal(1, appliedCount);
        Assert.Collection(
            reports,
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applied));
    }

    [Fact]
    public void HandleRemoteConfiguration_RetriesFailedConfigurationAtThirtySecondBoundary()
    {
        var configHash = new byte[] { 1, 2, 3 };
        var body = Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration);
        var reports = new List<RemoteConfigStatusReport>();
        var applicationAttempts = 0;
        var appliedCount = 0;
        var timestamp = 0L;
        var process = CreateProcessor(
            reports,
            () => appliedCount++,
            _ =>
            {
                if (++applicationAttempts == 1)
                {
                    timestamp = 10 * Stopwatch.Frequency;
                    throw new InvalidOperationException("Temporary application failure.");
                }
            },
            () => timestamp);

        process(configHash, RemoteConfiguration.RemoteConfigContentType, body);
        var earliestRetry = timestamp + (30 * Stopwatch.Frequency);
        process(configHash, RemoteConfiguration.RemoteConfigContentType, body);
        timestamp = earliestRetry - 1;
        process(configHash, RemoteConfiguration.RemoteConfigContentType, body);

        Assert.Equal(1, applicationAttempts);
        Assert.Equal(0, appliedCount);
        Assert.Collection(
            reports,
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Failed, "Temporary application failure."));

        timestamp = earliestRetry;
        process(configHash, null, null);
        Assert.Equal(2, reports.Count);
        process(configHash, RemoteConfiguration.RemoteConfigContentType, body);

        Assert.Equal(2, applicationAttempts);
        Assert.Equal(1, appliedCount);
        Assert.Collection(
            reports,
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Failed, "Temporary application failure."),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applied));
    }

    [Fact]
    public void HandleRemoteConfiguration_StopsAfterThreeFailedApplicationsWithoutReplayingStatus()
    {
        var configHash = new byte[] { 4, 5, 6 };
        var body = Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration);
        var reports = new List<RemoteConfigStatusReport>();
        var applicationAttempts = 0;
        var appliedCount = 0;
        var timestamp = 0L;
        var process = CreateProcessor(
            reports,
            () => appliedCount++,
            _ =>
            {
                applicationAttempts++;
                throw new InvalidOperationException("Application failure.");
            },
            () => timestamp);

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            process(configHash, RemoteConfiguration.RemoteConfigContentType, body);
            Assert.Equal(attempt, applicationAttempts);
            timestamp += 30 * Stopwatch.Frequency;
        }

        foreach (var nextTimestamp in new[] { timestamp, timestamp + (30 * Stopwatch.Frequency), 3600 * Stopwatch.Frequency })
        {
            timestamp = nextTimestamp;
            process(configHash, RemoteConfiguration.RemoteConfigContentType, body);
        }

        Assert.Equal(3, applicationAttempts);
        Assert.Equal(0, appliedCount);
        Assert.Collection(
            reports,
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Failed, "Application failure."),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Failed, "Application failure."),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Failed, "Application failure."));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HandleRemoteConfiguration_ResetsRetryStateWhenConfigHashChanges(bool previousConfigApplied)
    {
        var previousConfigHash = new byte[] { 7, 8, 9 };
        var configHash = new byte[] { 10, 11, 12 };
        var body = Encoding.UTF8.GetBytes(CpuProfilerRemoteConfiguration);
        var reports = new List<RemoteConfigStatusReport>();
        var applicationAttempts = 0;
        var applySuccessfully = previousConfigApplied;
        var timestamp = 0L;
        var process = CreateProcessor(
            reports,
            applyConfiguration: _ =>
            {
                applicationAttempts++;
                if (!applySuccessfully)
                {
                    throw new InvalidOperationException("Application failure.");
                }
            },
            getTimestamp: () => timestamp);

        var previousApplicationAttempts = previousConfigApplied ? 1 : 3;
        for (var attempt = 0; attempt < previousApplicationAttempts; attempt++)
        {
            timestamp = attempt * 30 * Stopwatch.Frequency;
            process(previousConfigHash, RemoteConfiguration.RemoteConfigContentType, body);
        }

        Assert.Equal(previousApplicationAttempts, applicationAttempts);
        var previousReportCount = reports.Count;
        applySuccessfully = false;
        var updatedBody = Encoding.UTF8.GetBytes("distribution: {}");

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            process(configHash, RemoteConfiguration.RemoteConfigContentType, updatedBody);
            Assert.Equal(previousApplicationAttempts + attempt, applicationAttempts);
            timestamp += 30 * Stopwatch.Frequency;
        }

        process(configHash, RemoteConfiguration.RemoteConfigContentType, updatedBody);

        Assert.Equal(previousApplicationAttempts + 3, applicationAttempts);
        Assert.Collection(
            reports.Skip(previousReportCount),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Failed, "Application failure."),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Failed, "Application failure."),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Applying),
            report => AssertReport(report, configHash, RemoteConfigStatusCode.Failed, "Application failure."));
    }

    private static Action<byte[], string?, byte[]?> CreateProcessor(
        List<RemoteConfigStatusReport> reports,
        Action? onApplied = null,
        Action<YamlRoot?>? applyConfiguration = null,
        Func<long>? getTimestamp = null,
        Func<string, YamlRoot?>? parseYaml = null,
        TimeSpan throttleInterval = default,
        ILogger? logger = null)
    {
        var dispatcher = new TestRemoteConfigDispatcher();
        var listener = new OpAmpRemoteConfigurationListener(
            onApplied ?? (() => { }),
            reports.Add,
            configuration =>
            {
                applyConfiguration?.Invoke(configuration);
                return true;
            },
            getTimestamp,
            parseYaml ?? (_ => new YamlRoot()),
            dispatcher.Queue,
            throttleInterval,
            logger);
        listener.StartProcessing();

        return (configHash, contentType, body) =>
        {
            listener.HandleRemoteConfiguration(configHash, contentType, body);
            if (dispatcher.HasQueuedWork)
            {
                dispatcher.RunNext();
            }
        };
    }

    private static async Task CompletesAsync(Task task)
    {
        Assert.Same(task, await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(5))));
        await task;
    }

    private static void AssertReport(
        RemoteConfigStatusReport report,
        byte[] expectedConfigHash,
        RemoteConfigStatusCode expectedStatus,
        string? expectedErrorMessage = null)
    {
        Assert.Equal(expectedConfigHash, report.LastRemoteConfigHash.ToArray());
        Assert.Equal(expectedStatus, report.Status);
        if (expectedErrorMessage == null)
        {
            Assert.Null(report.ErrorMessage);
        }
        else
        {
            Assert.Contains(expectedErrorMessage, report.ErrorMessage, StringComparison.Ordinal);
        }
    }
}
