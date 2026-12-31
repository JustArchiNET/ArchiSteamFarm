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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.Helpers.Json;
using ArchiSteamFarm.Plugins.Interfaces;
using ArchiSteamFarm.Storage;
using JetBrains.Annotations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchiSteamFarm.Tests;

#pragma warning disable CA1812 // False positive, the class is used during MSTest
[TestClass]
internal sealed class PluginTests : TestBase {
	private const string PluginAssemblyName = $"{nameof(ArchiSteamFarm)}.{nameof(Tests)}";

	[UsedImplicitly]
	public PluginTests(TestContext testContext) : base(testContext) => ArgumentNullException.ThrowIfNull(testContext);

	[TestMethod]
	internal void PluginCantOverrideItsIdentity() => AssertIsDescribed(new MisleadingPlugin(), false);

	[TestMethod]
	internal void PluginWithUpdatesAndWebInterfaceIsDescribed() {
		JsonElement json = AssertIsDescribed(new TestUpdatesWebInterfacePlugin(), true);

		Assert.AreEqual("/", json.GetProperty(nameof(IWebInterface.WebPath)).GetString());
	}

	[TestMethod]
	internal void PluginWithUpdatesIsDescribed() => AssertIsDescribed(new TestUpdatesPlugin(), true);

	[TestMethod]
	internal void PluginWithoutUpdatesIsDescribed() => AssertIsDescribed(new TestPlugin(), false);

	private static JsonElement AssertIsDescribed(IPlugin plugin, bool supportsUpdates) {
		ArgumentNullException.ThrowIfNull(plugin);

		// We're interested in what the clients of our API receive, therefore we're verifying serialized plugin
		JsonElement json = plugin.ToJsonElement();

		Assert.AreEqual(PluginAssemblyName, json.GetProperty(nameof(IPlugin.AssemblyName)).GetString());
		Assert.AreEqual(plugin.Name, json.GetProperty(nameof(IPlugin.Name)).GetString());
		Assert.AreEqual(supportsUpdates, json.GetProperty(nameof(IPlugin.SupportsUpdates)).GetBoolean());

		return json;
	}

	private sealed class MisleadingPlugin : TestPlugin {
		[UsedImplicitly]
		public string AssemblyName { get; } = nameof(MisleadingPlugin);

		[UsedImplicitly]
		public bool SupportsUpdates { get; } = true;
	}

	private class TestPlugin : IPlugin {
		public string Name => GetType().Name;
		public Version Version => new(1, 0);

		public Task OnLoaded(CancellationToken cancellationToken = default) => Task.CompletedTask;
	}

	private class TestUpdatesPlugin : TestPlugin, IPluginUpdates {
		public Task<Uri?> GetTargetReleaseURL(Version asfVersion, string asfVariant, bool asfUpdate, EUpdateChannel updateChannel, bool forced, CancellationToken cancellationToken = default) => Task.FromResult<Uri?>(null);
	}

	private sealed class TestUpdatesWebInterfacePlugin : TestUpdatesPlugin, IWebInterface;
}
#pragma warning restore CA1812 // False positive, the class is used during MSTest
