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
using My.Custom.Test.Namespace;

ActivitySource activitySource = new("TestApplication.ContinuousProfiler", "1.0.0");
var stopRequested = Environment.GetEnvironmentVariable("STOP_ON_STDIN_CLOSE") == "true"
    ? Task.Run(Console.ReadLine)
    : null;

do
{
    using var activity = activitySource.StartActivity();
    ClassA.MethodA();
}
while (stopRequested is null ? Environment.GetEnvironmentVariable("LONG_RUNNING") == "true" : !stopRequested.IsCompleted);
