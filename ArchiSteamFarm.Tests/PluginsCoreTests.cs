// ----------------------------------------------------------------------------------------------
//     _                _      _  ____   _                           _____
//    / \    _ __  ___ | |__  (_)/ ___| | |_  ___   __ _  _ __ ___  |  ___|__ _  _ __  _ __ ___
//   / _ \  | '__|/ __|| '_ \ | |\___ \ | __|/ _ \ / _` || '_ ` _ \ | |_  / _` || '__|| '_ ` _ \
//  / ___ \ | |  | (__ | | | || | ___) || |_|  __/| (_| || | | | | ||  _|| (_| || |   | | | | | |
// /_/   \_\|_|   \___||_| |_||_||____/  \__|\___| \__,_||_| |_| |_||_|   \__,_||_|   |_| |_| |_|
// ----------------------------------------------------------------------------------------------
// |
// Copyright 2015-2027 Łukasz "JustArchi" Domeradzki
// Contact: JustArchi@JustArchi.net
// |
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
// |
// http://www.apache.org/licenses/LICENSE-2.0
// |
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using System;
using System.Collections.Frozen;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.Core;
using ArchiSteamFarm.Localization;
using ArchiSteamFarm.NLog;
using ArchiSteamFarm.Plugins;
using ArchiSteamFarm.Plugins.Interfaces;
using ArchiSteamFarm.Steam.Interaction;
using ArchiSteamFarm.Storage;
using ArchiSteamFarm.Web;
using JetBrains.Annotations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchiSteamFarm.Tests;

#pragma warning disable CA1812 // False positive, the class is used during MSTest
[DoNotParallelize]
[TestClass]
internal sealed class PluginsCoreTests : TestBase {
	[UsedImplicitly]
	public PluginsCoreTests(TestContext testContext) : base(testContext) => ArgumentNullException.ThrowIfNull(testContext);

	[TestMethod]
	internal async Task FailedUpdateIsNotReportedAsSuccess() {
		(bool success, string? message) = await UpdatePlugin(new TestPlugin(static () => throw new InvalidOperationException(nameof(FailedUpdateIsNotReportedAsSuccess)))).ConfigureAwait(false);

		Assert.IsFalse(success);
		Assert.AreEqual(Strings.WarningFailed, message);
	}

	[TestMethod]
	internal void PluginInPluginsDirectoryDoesNotHaveItsOwnDirectory() {
		foreach (string pluginsDirectory in from directory in (string[]) [SharedInfo.HomeDirectory, Directory.GetCurrentDirectory()] select Path.Combine(directory, SharedInfo.PluginsDirectory)) {
			Assert.IsFalse(PluginsCore.HasOwnDirectory(pluginsDirectory));
			Assert.IsFalse(PluginsCore.HasOwnDirectory($"{pluginsDirectory}{Path.DirectorySeparatorChar}"));
			Assert.IsTrue(PluginsCore.HasOwnDirectory(Path.Combine(pluginsDirectory, nameof(TestPlugin))));
		}
	}

	[TestMethod]
	internal async Task PluginWithoutNewVersionIsReportedAsSuccess() {
		(bool success, string? message) = await UpdatePlugin(new TestPlugin(static () => Task.CompletedTask)).ConfigureAwait(false);

		Assert.IsTrue(success);
		Assert.AreEqual(Strings.NothingFound, message);
	}

	[TestMethod]
	internal async Task UpdatesDoNotRunAtTheSameTime() {
		int running = 0;
		int maxRunning = 0;

		await UpdatePlugin(
			new TestPlugin(async () => {
					maxRunning = Math.Max(maxRunning, Interlocked.Increment(ref running));

					await Task.Delay(100, CancellationToken).ConfigureAwait(false);

					Interlocked.Decrement(ref running);
				}
			), 3
		).ConfigureAwait(false);

		Assert.AreEqual(1, maxRunning);
	}

	private async Task<(bool Success, string? Message)> UpdatePlugin(IPlugin plugin, byte requests = 1) {
		ArgumentNullException.ThrowIfNull(plugin);
		ArgumentOutOfRangeException.ThrowIfZero(requests);

		PropertyInfo activePluginsProperty = typeof(PluginsCore).GetProperty(nameof(PluginsCore.ActivePlugins), BindingFlags.Static | BindingFlags.NonPublic) ?? throw new InvalidOperationException(nameof(PluginsCore.ActivePlugins));
		PropertyInfo webBrowserProperty = typeof(ASF).GetProperty(nameof(ASF.WebBrowser), BindingFlags.Static | BindingFlags.Public) ?? throw new InvalidOperationException(nameof(ASF.WebBrowser));

		FrozenSet<IPlugin> previousActivePlugins = PluginsCore.ActivePlugins;
		WebBrowser? previousWebBrowser = ASF.WebBrowser;

		// Our plugins never provide any URL to update from, therefore the web browser is required, but it doesn't send any requests
		using WebBrowser webBrowser = new(new ArchiLogger("Test"));

		activePluginsProperty.SetValue(null, new[] { plugin }.ToFrozenSet());
		webBrowserProperty.SetValue(null, webBrowser);

		try {
			string assemblyName = plugin.AssemblyName ?? throw new InvalidOperationException(nameof(IPlugin.AssemblyName));

			Task<(bool Success, string? Message)>[] updates = new Task<(bool Success, string? Message)>[requests];

			for (byte i = 0; i < requests; i++) {
				updates[i] = Actions.UpdatePlugins(EUpdateChannel.Stable, [assemblyName], cancellationToken: CancellationToken);
			}

			return (await Task.WhenAll(updates).ConfigureAwait(false))[0];
		} finally {
			activePluginsProperty.SetValue(null, previousActivePlugins);
			webBrowserProperty.SetValue(null, previousWebBrowser);
		}
	}

	private sealed class TestPlugin : IPluginUpdates {
		public string Name => nameof(TestPlugin);
		public Version Version => new(1, 0);

		private readonly Func<Task> OnUpdateCheck;

		internal TestPlugin(Func<Task> onUpdateCheck) {
			ArgumentNullException.ThrowIfNull(onUpdateCheck);

			OnUpdateCheck = onUpdateCheck;
		}

		public async Task<Uri?> GetTargetReleaseURL(Version asfVersion, string asfVariant, bool asfUpdate, EUpdateChannel updateChannel, bool forced, CancellationToken cancellationToken = default) {
			await OnUpdateCheck().ConfigureAwait(false);

			return null;
		}

		public Task OnLoaded(CancellationToken cancellationToken = default) => Task.CompletedTask;
	}
}
#pragma warning restore CA1812 // False positive, the class is used during MSTest
