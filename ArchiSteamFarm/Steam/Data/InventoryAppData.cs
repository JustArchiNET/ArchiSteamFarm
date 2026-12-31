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
using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using ArchiSteamFarm.Helpers.Json;

namespace ArchiSteamFarm.Steam.Data;

[SuppressMessage("ReSharper", "ClassCannotBeInstantiated")]
public sealed class InventoryAppData {
	[Description("AppID that the inventory belongs to")]
	[JsonInclude]
	[JsonPropertyName("appid")]
	[JsonRequired]
	public uint AppID { get; private init; }

	[Description("Number of assets in all contexts of the inventory")]
	[JsonInclude]
	[JsonPropertyName("asset_count")]
	[JsonRequired]
	public uint AssetsCount { get; private init; }

	[Description("A map that maps each contextID of the inventory to its information")]
	[JsonInclude]
	[JsonPropertyName("rgContexts")]
	[JsonRequired]
	public ImmutableDictionary<ulong, InventoryContextData> Contexts { get; private init; } = ImmutableDictionary<ulong, InventoryContextData>.Empty;

	[Description("URL of the app's icon")]
	[JsonInclude]
	[JsonPropertyName("icon")]
	[JsonRequired]
	public Uri Icon { get; private init; } = null!;

	[Description("URL of the logo shown together with the inventory, if available")]
	[JsonInclude]
	[JsonPropertyName("inventory_logo")]
	public Uri? InventoryLogo { get; private init; }

	[Description("URL of the app's page")]
	[JsonInclude]
	[JsonPropertyName("link")]
	[JsonRequired]
	public Uri Link { get; private init; } = null!;

	// This seems to be rendered as number always, but who knows, better treat it like other brain damages in this response
	[Description("Boolean value specifying whether Steam has failed to load the inventory")]
	[JsonConverter(typeof(BooleanNormalizationConverter))]
	[JsonInclude]
	[JsonPropertyName("load_failed")]
	[JsonRequired]
	public bool LoadFailed { get; private init; }

	[Description("Name of the app")]
	[JsonInclude]
	[JsonPropertyName("name")]
	[JsonRequired]
	public string Name { get; private init; } = "";

	// Steam renders this sometimes as a number, sometimes as a boolean, because fuck you, that's why
	[Description("Boolean value specifying whether Steam has marked the inventory as owner-only")]
	[JsonConverter(typeof(BooleanNormalizationConverter))]
	[JsonInclude]
	[JsonPropertyName("owner_only")]
	[JsonRequired]
	public bool OwnerOnly { get; private init; }

	// Steam renders this sometimes as a string, sometimes as a boolean, because fuck you, that's why
	[Description("Boolean value specifying whether the app is already established on Steam. Steam advises caution when receiving items from the apps that are not, as they're new")]
	[JsonConverter(typeof(BooleanNormalizationConverter))]
	[JsonInclude]
	[JsonPropertyName("store_vetted")]
	[JsonRequired]
	public bool StoreVetted { get; private init; }

	[Description("Specifies what can be done with the items in trades - FULL, SENDONLY, SENDONLY_FULLINVENTORY (the inventory is full) or RECEIVEONLY. Any other value allows neither sending nor receiving")]
	[JsonInclude]
	[JsonPropertyName("trade_permissions")]
	[JsonRequired]
	public string TradePermissions { get; private init; } = "";

	[JsonConstructor]
	private InventoryAppData() { }
}
