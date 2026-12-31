// ----------------------------------------------------------------------------------------------
//     _                _      _  ____   _                           _____
//    / \    _ __  ___ | |__  (_)/ ___| | |_  ___   __ _  _ __ ___  |  ___|__ _  _ __  _ __ ___
//   / _ \  | '__|/ __|| '_ \ | |\___ \ | __|/ _ \ / _` || '_ ` _ \ | |_  / _` || '__|| '_ ` _ \
//  / ___ \ | |  | (__ | | | || | ___) || |_|  __/| (_| || | | | | ||  _|| (_| || |   | | | | | |
// /_/   \_\|_|   \___||_| |_||_||____/  \__|\___| \__,_||_| |_| |_||_|   \__,_||_|   |_| |_| |_|
// ----------------------------------------------------------------------------------------------
// |
// Copyright 2015-2026 Łukasz "JustArchi" Domeradzki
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

using System.Collections.Immutable;
using System.ComponentModel;
using System.Text.Json.Serialization;
using ArchiSteamFarm.Helpers.Json;
using ArchiSteamFarm.IPC.Integration;
using SteamKit2;

namespace ArchiSteamFarm.OfficialPlugins.SteamTokenDumper;

public sealed class SteamTokenDumperConfig {
	[Description($"Specifies whether the plugin should be enabled, acts the same as {nameof(GlobalConfigExtension.SteamTokenDumperPluginEnabled)}")]
	[JsonInclude]
	public bool Enabled { get; internal set; }

	[Description("A collection (set) of apps (appIDs) that the plugin won't resolve or submit tokens for")]
	[JsonDisallowNull]
	[JsonInclude]
	[SwaggerItemsMinMax(MinimumUint = 1, MaximumUint = uint.MaxValue)]
	public ImmutableHashSet<uint> SecretAppIDs { get; private init; } = [];

	[Description("A collection (set) of depots (depotIDs) that the plugin won't resolve or submit keys for")]
	[JsonDisallowNull]
	[JsonInclude]
	[SwaggerItemsMinMax(MinimumUint = 1, MaximumUint = uint.MaxValue)]
	public ImmutableHashSet<uint> SecretDepotIDs { get; private init; } = [];

	[Description("A collection (set) of packages (subIDs) that the plugin won't resolve or submit tokens for")]
	[JsonDisallowNull]
	[JsonInclude]
	[SwaggerItemsMinMax(MinimumUint = 1, MaximumUint = uint.MaxValue)]
	public ImmutableHashSet<uint> SecretPackageIDs { get; private init; } = [];

	[Description($"Specifies whether the plugin should skip resolving packages with {nameof(EPaymentMethod.AutoGrant)} payment method, which Steam grants automatically to the accounts of developers")]
	[JsonInclude]
	public bool SkipAutoGrantPackages { get; private init; } = true;

	[JsonConstructor]
	internal SteamTokenDumperConfig() { }
}
