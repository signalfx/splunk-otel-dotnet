// <copyright file="OpAmpRemoteConfigurationListener.cs" company="Splunk Inc.">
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
using OpenTelemetry.OpAmp.Client.Listeners;
using OpenTelemetry.OpAmp.Client.Messages;
using Splunk.OpenTelemetry.AutoInstrumentation.Configuration.FileBasedConfiguration;
using Splunk.OpenTelemetry.AutoInstrumentation.Logging;

namespace Splunk.OpenTelemetry.AutoInstrumentation.RemoteConfig;

internal sealed class OpAmpRemoteConfigurationListener : IOpAmpListener<RemoteConfigMessage>
{
    private const int MaxApplicationAttempts = 3;

    private static readonly long RetryIntervalTicks = 30 * Stopwatch.Frequency;
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    private readonly Action _onEffectiveConfigChanged;
    private readonly Action<RemoteConfigStatusReport> _reportStatus;
    private readonly Func<YamlRoot?, bool> _applyConfiguration;
    private readonly Func<string, YamlRoot?> _parseYaml;
    private readonly Func<long> _getTimestamp;
    private readonly Action<Action> _queueProcessing;
    private readonly long _throttleIntervalTicks;
    private readonly ILogger _log;
    private readonly object _processingLock = new();
    private ConfigurationOffer? _pendingConfiguration;
    private ConfigurationOffer? _appliedConfiguration;
    private long? _lastAcceptedReceiptTimestamp;
    private ProcessingState _processingState;

    // The active attempt and retry history are protected by _processingLock.
    private bool _attemptInProgress;
    private byte[] _lastConfigHash = [];
    private int _applicationAttempts;
    private long? _lastRetryableFailureTimestamp;

    internal OpAmpRemoteConfigurationListener(
        Action onEffectiveConfigChanged,
        Action<RemoteConfigStatusReport> reportStatus,
        Func<YamlRoot?, bool>? applyConfiguration = null,
        Func<long>? getTimestamp = null,
        Func<string, YamlRoot?>? parseYaml = null,
        Action<Action>? queueProcessing = null,
        TimeSpan? throttleInterval = null,
        ILogger? logger = null)
    {
        _onEffectiveConfigChanged = onEffectiveConfigChanged;
        _reportStatus = reportStatus;
        _applyConfiguration = applyConfiguration ?? ProfilerRuntimeConfiguration.Apply;
        _parseYaml = parseYaml ?? RemoteConfiguration.ParseYaml;
        _getTimestamp = getTimestamp ?? Stopwatch.GetTimestamp;
        _queueProcessing = queueProcessing ?? (static callback => _ = Task.Run(callback));
        var interval = throttleInterval ?? TimeSpan.FromMilliseconds(Constants.DefaultOpAmpRemoteConfigThrottleIntervalMilliseconds);
        _throttleIntervalTicks = (long)decimal.Ceiling(interval.Ticks * (decimal)Stopwatch.Frequency / TimeSpan.TicksPerSecond);
        _log = logger ?? new Logger();
    }

    private enum ProcessingState
    {
        NotStarted,
        Idle,
        Scheduled,
        Processing,
        Stopped
    }

    public void StartProcessing()
    {
        lock (_processingLock)
        {
            if (_processingState == ProcessingState.NotStarted)
            {
                _processingState = ProcessingState.Idle;
            }
        }
    }

    public void StopProcessing()
    {
        lock (_processingLock)
        {
            _processingState = ProcessingState.Stopped;
            _pendingConfiguration = null;
        }
    }

    public void HandleMessage(RemoteConfigMessage message)
    {
        var receivedAt = _getTimestamp();
        message.AgentConfigMap.TryGetValue(RemoteConfiguration.RemoteConfigFileName, out var configFile);
        HandleRemoteConfiguration(message.ConfigHash.ToArray(), configFile?.ContentType, configFile?.Body.ToArray(), receivedAt);
    }

    internal void HandleRemoteConfiguration(byte[] configHash, string? contentType, byte[]? body)
        => HandleRemoteConfiguration(configHash, contentType, body, _getTimestamp());

    private static bool IsYamlContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var mediaType = contentType!.Split(';')[0].Trim();
        return mediaType.Equals(RemoteConfiguration.RemoteConfigContentType, StringComparison.OrdinalIgnoreCase);
    }

    // A new OpAMP map hash can carry the same Splunk config file.
    private static bool MatchesConfiguration(ConfigurationOffer applied, byte[] configHash, string? contentType, byte[] body)
    {
        return configHash.AsSpan().SequenceEqual(applied.Hash) ||
               (IsYamlContentType(contentType) && body.AsSpan().SequenceEqual(applied.Body));
    }

    private void HandleRemoteConfiguration(byte[] configHash, string? contentType, byte[]? body, long receivedAt)
    {
        if (configHash.Length == 0)
        {
            _log.Warning("Ignoring OpAMP remote configuration because the remote configuration hash is empty.");
            return;
        }

        if (body == null)
        {
            return;
        }

        lock (_processingLock)
        {
            if (_processingState is ProcessingState.NotStarted or ProcessingState.Stopped)
            {
                return;
            }

            // A reoffer of the in-flight configuration can withdraw pending work.
            var matchesCurrentConfiguration = _attemptInProgress
                ? configHash.AsSpan().SequenceEqual(_lastConfigHash)
                : _appliedConfiguration is { } applied && MatchesConfiguration(applied, configHash, contentType, body);
            if (matchesCurrentConfiguration && _pendingConfiguration == null)
            {
                return;
            }

            if (_throttleIntervalTicks > 0 && _lastAcceptedReceiptTimestamp is long lastReceipt &&
                receivedAt - lastReceipt < _throttleIntervalTicks)
            {
                _log.Warning("Discarding an OpAMP remote configuration update received before the throttle interval elapsed.");
                return;
            }

            if (matchesCurrentConfiguration)
            {
                _pendingConfiguration = null;
                return;
            }

            if ((_pendingConfiguration is { } pending && configHash.AsSpan().SequenceEqual(pending.Hash)) ||
                !CanAttempt(configHash, receivedAt))
            {
                return;
            }

            _lastAcceptedReceiptTimestamp = receivedAt;
            _pendingConfiguration = new ConfigurationOffer(configHash, contentType, body);
            if (_processingState == ProcessingState.Idle)
            {
                ScheduleProcessing();
            }
        }
    }

    // Called under _processingLock. A repeat can retry a transient failure after the retry delay.
    private bool CanAttempt(byte[] configHash, long receivedAt)
    {
        return !configHash.AsSpan().SequenceEqual(_lastConfigHash) ||
               (_applicationAttempts < MaxApplicationAttempts && _lastRetryableFailureTimestamp is long failedAt &&
                receivedAt - failedAt >= RetryIntervalTicks);
    }

    // Called under _processingLock. The dispatcher must queue the callback without running it inline.
    private void ScheduleProcessing()
    {
        _processingState = ProcessingState.Scheduled;
        _queueProcessing(ProcessPendingConfiguration);
    }

    private void ProcessPendingConfiguration()
    {
        ConfigurationOffer configuration;
        lock (_processingLock)
        {
            if (_processingState != ProcessingState.Scheduled)
            {
                return;
            }

            var pending = _pendingConfiguration;
            _pendingConfiguration = null;

            if (pending == null ||
                (_appliedConfiguration is { } applied && MatchesConfiguration(applied, pending.Hash, pending.ContentType, pending.Body)))
            {
                _processingState = ProcessingState.Idle;
                return;
            }

            configuration = pending;
            _processingState = ProcessingState.Processing;
            if (!configuration.Hash.AsSpan().SequenceEqual(_lastConfigHash))
            {
                // Keep the retry key independent of the hash buffers used for status reporting.
                _lastConfigHash = configuration.Hash.ToArray();
                _applicationAttempts = 0;
            }

            _applicationAttempts++;
            _lastRetryableFailureTimestamp = null;
            _attemptInProgress = true;
        }

        try
        {
            ApplyConfiguration(configuration);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "An unexpected error occurred while processing OpAMP remote configuration.");
        }
        finally
        {
            lock (_processingLock)
            {
                _attemptInProgress = false;
                if (_processingState == ProcessingState.Processing)
                {
                    if (_pendingConfiguration == null)
                    {
                        _processingState = ProcessingState.Idle;
                    }
                    else
                    {
                        ScheduleProcessing();
                    }
                }
            }
        }
    }

    private void ApplyConfiguration(ConfigurationOffer offer)
    {
        var configurationValidated = false;
        try
        {
            ReportStatus(offer.Hash, RemoteConfigStatusCode.Applying);

            if (!IsYamlContentType(offer.ContentType))
            {
                RecordApplicationFailure(retryable: false);
                var errorMessage = $"Unsupported content type '{offer.ContentType}' for OpAMP remote configuration '{RemoteConfiguration.RemoteConfigFileName}'.";
                _log.Warning(errorMessage);
                ReportStatus(offer.Hash, RemoteConfigStatusCode.Failed, errorMessage);
                return;
            }

            var configuration = _parseYaml(StrictUtf8.GetString(offer.Body));
            configurationValidated = true;
            var effectiveConfigChanged = _applyConfiguration(configuration);
            lock (_processingLock)
            {
                _appliedConfiguration = new ConfigurationOffer(_lastConfigHash, offer.ContentType, offer.Body);
                _attemptInProgress = false;
            }

            if (effectiveConfigChanged)
            {
                _onEffectiveConfigChanged();
            }

            ReportStatus(offer.Hash, RemoteConfigStatusCode.Applied);
        }
        catch (ProfilerRemoteConfigState.ValidationException ex)
        {
            RecordApplicationFailure(retryable: false);
            _log.Error($"Invalid OpAMP remote configuration. {ex.Message}");
            ReportStatus(offer.Hash, RemoteConfigStatusCode.Failed, ex.Message);
        }
        catch (Exception ex)
        {
            RecordApplicationFailure(retryable: configurationValidated);
            _log.Error(ex, "Failed to apply OpAMP remote configuration.");
            ReportStatus(offer.Hash, RemoteConfigStatusCode.Failed, ex.Message);
        }
    }

    private void RecordApplicationFailure(bool retryable)
    {
        lock (_processingLock)
        {
            _attemptInProgress = false;
            if (retryable)
            {
                _lastRetryableFailureTimestamp = _getTimestamp();
            }
        }
    }

    private void ReportStatus(byte[] configHash, RemoteConfigStatusCode status, string? errorMessage = null)
    {
        try
        {
            _reportStatus(new RemoteConfigStatusReport(configHash, status, errorMessage));
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Failed to notify the OpAMP client of a remote configuration status change.");
        }
    }

    private sealed class ConfigurationOffer(byte[] hash, string? contentType, byte[] body)
    {
        public byte[] Hash { get; } = hash;

        public string? ContentType { get; } = contentType;

        public byte[] Body { get; } = body;
    }
}
