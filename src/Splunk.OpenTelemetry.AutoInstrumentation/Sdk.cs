// <copyright file="Sdk.cs" company="Splunk Inc.">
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

using System.Collections;
using System.Reflection;
using Splunk.OpenTelemetry.AutoInstrumentation.Configuration;
using Splunk.OpenTelemetry.AutoInstrumentation.EffectiveConfig.Resolvers;
using Splunk.OpenTelemetry.AutoInstrumentation.Logging;

namespace Splunk.OpenTelemetry.AutoInstrumentation;

internal class Sdk
{
    private readonly ILogger _log = new Logger();

    public void Initializing(bool isRealmConfigured)
    {
        if (isRealmConfigured)
        {
            DisableLogBridges();
            _log.Warning($"Log bridges and profiling are disabled because {ConfigurationKeys.Splunk.Realm} is set.");
        }

        ServiceNameWarning.Instance.SendOnMissingServiceName(_log);
        SdkLimitOptionsConfigurator.Configure();
    }

    private static void DisableLogBridges()
    {
        // Disabled logs already suppress the bridges. Keep the upstream log settings lazy.
        if (new EnvironmentConfigurationSource().GetBool(ConfigurationKeys.OpenTelemetry.LogsEnabled) == false)
        {
            return;
        }

        // The plugin initializes before OpenTelemetry registers the bridges.
        var instrumentationType = UpstreamInstrumentationResolver.GetInstrumentationType();
        var logSettingsFactory = instrumentationType
            .GetProperty("LogSettings", BindingFlags.Static | BindingFlags.NonPublic)
            ?.GetValue(null)
            ?? throw new MissingMemberException(instrumentationType.FullName, "LogSettings");
        var logSettings = logSettingsFactory.GetType()
            .GetProperty(nameof(Lazy<object>.Value))
            ?.GetValue(logSettingsFactory)
            ?? throw new MissingMemberException(logSettingsFactory.GetType().FullName, nameof(Lazy<object>.Value));
        var logSettingsType = logSettings.GetType();

        GetLogSetting("EnableLog4NetBridge").SetValue(logSettings, false);
        GetLogSetting("EnableNLogBridge").SetValue(logSettings, false);

        // The ILogger integration is itself a bridge. NLog and log4net also inject trace context.
        var instrumentationsProperty = GetLogSetting("EnabledInstrumentations");
        var enabledInstrumentations = (IEnumerable)instrumentationsProperty.GetValue(logSettings)!;
        var remainingInstrumentations = enabledInstrumentations.Cast<object>()
            .Where(instrumentation => instrumentation.ToString() != "ILogger")
            .ToArray();
        var instrumentationElementType = instrumentationsProperty.PropertyType.GetGenericArguments()[0];
        var filteredInstrumentations = Array.CreateInstance(instrumentationElementType, remainingInstrumentations.Length);
        Array.Copy(remainingInstrumentations, filteredInstrumentations, remainingInstrumentations.Length);
        instrumentationsProperty.SetValue(logSettings, filteredInstrumentations);

        PropertyInfo GetLogSetting(string name)
        {
            return logSettingsType.GetProperty(name) ?? throw new MissingMemberException(logSettingsType.FullName, name);
        }
    }
}
