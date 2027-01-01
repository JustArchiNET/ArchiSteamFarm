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

using System;
using System.Text.Json.Serialization;
using ArchiSteamFarm.Steam.Data;

namespace ArchiSteamFarm.OfficialPlugins.ItemsMatcher.Data;

internal sealed class AssetForListing : AssetInInventory {
	[JsonInclude]
	[JsonPropertyName("i")]
	[JsonRequired]
	internal uint Index { get; private init; }

	[JsonInclude]
	[JsonPropertyName("l")]
	[JsonRequired]
	internal ulong PreviousAssetID { get; private init; }

	internal AssetForListing(Asset asset, uint index, ulong previousAssetID) : base(asset) {
		ArgumentNullException.ThrowIfNull(asset);

		Index = index;
		PreviousAssetID = previousAssetID;
	}

	[JsonConstructor]
	private AssetForListing() { }

	internal bool IsSameBackendEntry(AssetForListing other) {
		ArgumentNullException.ThrowIfNull(other);

		return IsSameBackendEntry(other, Amount);
	}

	internal bool IsSameBackendEntry(AssetForListing other, uint announcedAmount) {
		ArgumentNullException.ThrowIfNull(other);

		return (Index == other.Index) &&
			(PreviousAssetID == other.PreviousAssetID) &&
			(AssetID == other.AssetID) &&
			(ClassID == other.ClassID) &&
			(Rarity == other.Rarity) &&
			(RealAppID == other.RealAppID) &&
			(Tradable == other.Tradable) &&
			(Type == other.Type) &&
			(announcedAmount == other.Amount);
	}

	internal bool RequiresBackendVerification(AssetForListing other) {
		ArgumentNullException.ThrowIfNull(other);

		return (ClassID != other.ClassID) ||
			(Rarity != other.Rarity) ||
			(RealAppID != other.RealAppID) ||
			(Tradable && !other.Tradable) ||
			(Type != other.Type);
	}
}
