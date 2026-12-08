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

using Splunk.OpenTelemetry.AutoInstrumentation.Configuration;
using Splunk.OpenTelemetry.AutoInstrumentation.Logging;

namespace Splunk.OpenTelemetry.AutoInstrumentation;

internal class Sdk
{
    private readonly ILogger _log = new Logger();

    public void Initializing(bool isRealmConfigured)
    {
        if (isRealmConfigured)
        {
            UpstreamLogBridgeConfigurator.Disable();
            _log.Warning($"Log bridges and profiling are disabled because {ConfigurationKeys.Splunk.Realm} is set.");
        }

        ServiceNameWarning.Instance.SendOnMissingServiceName(_log);
        SdkLimitOptionsConfigurator.Configure();
    }
}
