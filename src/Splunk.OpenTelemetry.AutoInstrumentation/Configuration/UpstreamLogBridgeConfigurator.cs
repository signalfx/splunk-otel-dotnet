// <copyright file="UpstreamLogBridgeConfigurator.cs" company="Splunk Inc.">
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
using Splunk.OpenTelemetry.AutoInstrumentation.EffectiveConfig.Resolvers;

namespace Splunk.OpenTelemetry.AutoInstrumentation.Configuration;

internal static class UpstreamLogBridgeConfigurator
{
    private const BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;

    public static void Disable()
    {
        var instrumentationType = UpstreamInstrumentationResolver.GetInstrumentationType();
        var logSettings = instrumentationType.GetProperty("LogSettings", StaticNonPublic)?.GetValue(null)
            ?? throw new MissingMemberException(instrumentationType.FullName, "LogSettings");
        var lazyType = logSettings.GetType();
        if (!lazyType.IsGenericType || lazyType.GetGenericTypeDefinition() != typeof(Lazy<>))
        {
            throw new InvalidOperationException("The pinned upstream LogSettings property is no longer a Lazy<T>.");
        }

        typeof(UpstreamLogBridgeConfigurator).GetMethod(nameof(DisableWhenLoaded), StaticNonPublic)!
            .MakeGenericMethod(lazyType.GetGenericArguments())
            .Invoke(null, [logSettings]);
    }

    private static void DisableWhenLoaded<T>(Lazy<T> logSettings)
        where T : class
    {
        // Upstream v1.20.0 has no log-settings hook before bridge registration.
        // Decorate the existing factory to keep exporter parsing lazy and local to this instrumentation instance.
#if NETFRAMEWORK
        const string syncFieldName = "m_threadSafeObj";
        const string factoryFieldName = "m_valueFactory";
#else
        const string syncFieldName = "_state";
        const string factoryFieldName = "_factory";
#endif
        // Upstream uses ExecutionAndPublication. On .NET, the state is null once the value has been published.
        var sync = GetLazyField(syncFieldName).GetValue(logSettings) ?? logSettings;
        lock (sync)
        {
            if (logSettings.IsValueCreated)
            {
                DisableBridges(logSettings.Value);
                return;
            }

            var factoryField = GetLazyField(factoryFieldName);
            var originalFactory = factoryField.GetValue(logSettings) as Func<T>
                ?? throw new InvalidOperationException("The pinned upstream lazy log settings have no value factory.");
            factoryField.SetValue(logSettings, (Func<T>)LoadRestrictedSettings);

            T LoadRestrictedSettings()
            {
                var settings = originalFactory();
                DisableBridges(settings);
                return settings;
            }
        }

        static FieldInfo GetLazyField(string name) =>
            typeof(Lazy<T>).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(Lazy<T>).FullName, name);
    }

    private static void DisableBridges(object logSettings)
    {
        var settingsType = logSettings.GetType();
        var log4NetBridge = GetLogSetting("EnableLog4NetBridge");
        var nLogBridge = GetLogSetting("EnableNLogBridge");
        var instrumentations = GetLogSetting("EnabledInstrumentations");

        // Keep the remaining log4net and NLog instrumentations for trace context injection.
        var instrumentationType = instrumentations.PropertyType.GetGenericArguments()[0];
        var iLogger = Enum.Parse(instrumentationType, "ILogger");
        var enabled = (IEnumerable)instrumentations.GetValue(logSettings)!;
        var remaining = enabled.Cast<object>().Where(instrumentation => !instrumentation.Equals(iLogger)).ToArray();
        var filtered = Array.CreateInstance(instrumentationType, remaining.Length);
        Array.Copy(remaining, filtered, remaining.Length);

        log4NetBridge.SetValue(logSettings, false);
        nLogBridge.SetValue(logSettings, false);
        instrumentations.SetValue(logSettings, filtered);

        PropertyInfo GetLogSetting(string name) => settingsType.GetProperty(name)
            ?? throw new MissingMemberException(settingsType.FullName, name);
    }
}
