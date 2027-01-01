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
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using ArchiSteamFarm.Steam.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchiSteamFarm.Tests;

#pragma warning disable CA1812 // False positive, the class is used internally by MSTest
[TestClass]
internal sealed class ItemsMatcherListingTests : TestBase {
	private static readonly Assembly ItemsMatcherAssembly = Assembly.Load($"{nameof(ArchiSteamFarm)}.{nameof(OfficialPlugins)}.ItemsMatcher");
	private static readonly Type AssetForListingType = ItemsMatcherAssembly.GetType($"{nameof(ArchiSteamFarm)}.{nameof(OfficialPlugins)}.ItemsMatcher.Data.AssetForListing", true) ?? throw new InvalidOperationException(nameof(AssetForListingType));
	private static readonly Type BotCacheType = ItemsMatcherAssembly.GetType($"{nameof(ArchiSteamFarm)}.{nameof(OfficialPlugins)}.ItemsMatcher.BotCache", true) ?? throw new InvalidOperationException(nameof(BotCacheType));

	private static readonly Type RemoteCommunicationType = ItemsMatcherAssembly.GetType($"{nameof(ArchiSteamFarm)}.{nameof(OfficialPlugins)}.ItemsMatcher.RemoteCommunication", true) ?? throw new InvalidOperationException(nameof(RemoteCommunicationType));
	private static readonly MethodInfo GetDeduplicatedAssetsForListingMethod = GetMethod(RemoteCommunicationType, "GetDeduplicatedAssetsForListing");
	private static readonly MethodInfo IsAnnouncementUpToDateMethod = GetMethod(RemoteCommunicationType, "IsAnnouncementUpToDate");

	public ItemsMatcherListingTests(TestContext testContext) : base(testContext) => ArgumentNullException.ThrowIfNull(testContext);

	[TestMethod]
	internal void AnnouncementIsNotUpToDateWithoutKnownConfig() {
		// Cache created by previous ASF version
		object botCache = Activator.CreateInstance(BotCacheType, true) ?? throw new InvalidOperationException(nameof(botCache));

		SetProperty(botCache, "LastAnnouncedTradeToken", "abcdefgh");
		SetProperty(botCache, "LastRequestAt", DateTime.UtcNow);

		Assert.IsFalse(InvokeMethod<bool>(IsAnnouncementUpToDateMethod, null, botCache, new HashSet<EAssetType> { EAssetType.TradingCard }, false, (byte) 15, "abcdefgh"));
	}

	[DataRow(0, EAssetType.TradingCard, false, (byte) 15, "abcdefgh", true, DisplayName = "Nothing changed")]
	[DataRow(14, EAssetType.TradingCard, false, (byte) 15, "abcdefgh", false, DisplayName = "Announced too long ago")]
	[DataRow(0, EAssetType.Emoticon, false, (byte) 15, "abcdefgh", false, DisplayName = "MatchableTypes changed")]
	[DataRow(0, EAssetType.TradingCard, true, (byte) 15, "abcdefgh", false, DisplayName = "MatchEverything changed")]
	[DataRow(0, EAssetType.TradingCard, false, (byte) 0, "abcdefgh", false, DisplayName = "MaxTradeHoldDuration changed")]
	[DataRow(0, EAssetType.TradingCard, false, (byte) 15, "hgfedcba", false, DisplayName = "Trade token changed")]
	[TestMethod]
	internal void AnnouncementIsUpToDateOnlyWithUnchangedConfig(int daysSinceLastRequest, EAssetType matchableType, bool matchEverything, byte maxTradeHoldDuration, string tradeToken, bool expected) {
		object botCache = Activator.CreateInstance(BotCacheType, true) ?? throw new InvalidOperationException(nameof(botCache));

		SetProperty(botCache, "LastAnnouncedMatchableTypes", ImmutableHashSet.Create(EAssetType.TradingCard));
		SetProperty(botCache, "LastAnnouncedMatchEverything", false);
		SetProperty(botCache, "LastAnnouncedMaxTradeHoldDuration", (byte) 15);
		SetProperty(botCache, "LastAnnouncedTradeToken", "abcdefgh");
		SetProperty(botCache, "LastRequestAt", DateTime.UtcNow.AddDays(-daysSinceLastRequest));

		Assert.AreEqual(expected, InvokeMethod<bool>(IsAnnouncementUpToDateMethod, null, botCache, new HashSet<EAssetType> { matchableType }, matchEverything, maxTradeHoldDuration, tradeToken));
	}

	[TestMethod]
	internal void DeduplicationAvoidsRemovingAnUnchangedRowToChangeAnother() {
		object firstPrevious = CreateAsset(1, 0, 0, 5);
		object secondPrevious = CreateAsset(2, 1, 1, 10);

		object first = CreateAsset(1, 0, 0, 5);
		object second = CreateAsset(2, 10, 9, 10);

		ulong[] selectedAssetIDs = Deduplicate((object[]) [first, second], (object[]) [firstPrevious, secondPrevious], 10);

		Assert.AreSequenceEqual(new ulong[] { 1, 2 }, selectedAssetIDs);
	}

	[TestMethod]
	internal void DeduplicationAvoidsUnnecessaryBackendVerification() {
		object stablePrevious = CreateAsset(1, 0, 0, 10);
		object changedPrevious = CreateAsset(2, 1, 1, 1);
		SetProperty(changedPrevious, "ClassID", 2UL);

		object stableCurrent = CreateAsset(1, 5, 0, 10);
		object changedCurrent = CreateAsset(2, 10, 1, 1);

		ulong[] selectedAssetIDs = Deduplicate((object[]) [stableCurrent, changedCurrent], (object[]) [stablePrevious, changedPrevious], 10);

		Assert.AreSequenceEqual(new ulong[] { 1 }, selectedAssetIDs);
	}

	[TestMethod]
	internal void DeduplicationCanPreservePreviousAmountAfterStackGrowth() {
		object stablePrevious = CreateAsset(1, 0, 0, 5);
		object changedPrevious = CreateAsset(2, 1, 1, 20);
		SetProperty(changedPrevious, "ClassID", 2UL);

		object stableCurrent = CreateAsset(1, 5, 0, 10);
		object changedCurrent = CreateAsset(2, 10, 1, 20);

		ulong[] selectedAssetIDs = Deduplicate((object[]) [stableCurrent, changedCurrent], (object[]) [stablePrevious, changedPrevious], 5);

		Assert.AreSequenceEqual(new ulong[] { 1 }, selectedAssetIDs);
	}

	[TestMethod]
	internal void DeduplicationKeepsPartiallyAnnouncedStackUnchanged() {
		object fullPrevious = CreateAsset(1, 0, 0, 3);
		object partialPrevious = CreateAsset(2, 1, 1, 4);
		object movedPrevious = CreateAsset(3, 5, 9, 3);

		object full = CreateAsset(1, 0, 0, 3);
		object partial = CreateAsset(2, 1, 1, 10);
		object moved = CreateAsset(3, 4, 9, 3);

		ulong[] selectedAssetIDs = Deduplicate((object[]) [full, partial, moved], (object[]) [fullPrevious, partialPrevious, movedPrevious], 7);

		Assert.AreSequenceEqual(new ulong[] { 1, 2 }, selectedAssetIDs);
		Assert.AreEqual(4U, GetProperty(partial, "Amount").GetValue(partial));
	}

	[TestMethod]
	internal void DeduplicationPrefersPreviouslyAnnouncedRepresentative() {
		object previous = CreateAsset(1, 0, 0, 10);
		object first = CreateAsset(1, 5, 0, 10);
		object second = CreateAsset(2, 10, 1, 10);

		ulong[] selectedAssetIDs = Deduplicate((object[]) [first, second], (object[]) [previous], 10);

		Assert.AreSequenceEqual(new ulong[] { 1 }, selectedAssetIDs);
	}

	[TestMethod]
	internal void DeduplicationPreservesMaximumUnchangedBackendRows() {
		object firstPrevious = CreateAsset(1, 0, 0, 5);
		object secondPrevious = CreateAsset(2, 1, 1, 10);

		object first = CreateAsset(1, 0, 0, 5);
		object second = CreateAsset(2, 10, 9, 10);

		ulong[] selectedAssetIDs = Deduplicate((object[]) [first, second], (object[]) [firstPrevious, secondPrevious], 5);

		Assert.AreSequenceEqual(new ulong[] { 1 }, selectedAssetIDs);
	}

	[TestMethod]
	internal void DeduplicationPreservesTradableRepresentativePreference() {
		object previous = CreateAsset(1, 0, 0, 10, false);
		object first = CreateAsset(1, 0, 0, 10, false);
		object second = CreateAsset(2, 10, 1, 10);

		ulong[] selectedAssetIDs = Deduplicate((object[]) [first, second], (object[]) [previous], 10);

		Assert.AreSequenceEqual(new ulong[] { 2 }, selectedAssetIDs);
	}

	[TestMethod]
	internal void DeduplicationPreservesUnitStacksAcrossIndexChurn() {
		object firstPrevious = CreateAsset(1, 0, 0, 1);
		object secondPrevious = CreateAsset(2, 1, 1, 1);

		object inserted = CreateAsset(3, 0, 0, 1);
		object first = CreateAsset(1, 1, 3, 1);
		object second = CreateAsset(2, 2, 1, 1);

		ulong[] selectedAssetIDs = Deduplicate((object[]) [inserted, first, second], (object[]) [firstPrevious, secondPrevious], 2);

		Assert.AreSequenceEqual(new ulong[] { 1, 2 }, selectedAssetIDs);
	}

	[TestMethod]
	internal void DeduplicationTreatsDecreasedTradabilityAsConservative() {
		object previous = CreateAsset(1, 0, 0, 10);
		object current = CreateAsset(1, 0, 0, 10, false);

		bool result = InvokeMethod<bool>(GetMethod(AssetForListingType, "RequiresBackendVerification"), current, previous);

		Assert.IsFalse(result);
	}

	[TestMethod]
	internal void DeduplicationUsesFewestStableFallbackRepresentatives() {
		object first = CreateAsset(1, 20, 0, 5);
		object second = CreateAsset(2, 0, 0, 15);

		ulong[] selectedAssetIDs = Deduplicate((object[]) [first, second], (object[]) [], 15);

		Assert.AreSequenceEqual(new ulong[] { 2 }, selectedAssetIDs);
	}

	[TestMethod]
	internal void DeduplicationUsesHigherIndexAsFallback() {
		object first = CreateAsset(1, 0, 0, 1);
		object second = CreateAsset(2, 1, 1, 1);

		ulong[] selectedAssetIDs = Deduplicate((object[]) [first, second], (object[]) [], 1);

		Assert.AreSequenceEqual(new ulong[] { 2 }, selectedAssetIDs);
	}

	[TestMethod]
	internal void DeduplicationUsesHigherIndexBetweenCachedCandidates() {
		object firstPrevious = CreateAsset(1, 0, 0, 1);
		object secondPrevious = CreateAsset(2, 1, 1, 1);
		object first = CreateAsset(1, 0, 0, 1);
		object second = CreateAsset(2, 1, 1, 1);

		ulong[] selectedAssetIDs = Deduplicate((object[]) [first, second], (object[]) [firstPrevious, secondPrevious], 1);

		Assert.AreSequenceEqual(new ulong[] { 2 }, selectedAssetIDs);
	}

	private static object CreateAsset(ulong assetID, uint index, ulong previousAssetID, uint amount, bool tradable = true) {
		object asset = Activator.CreateInstance(AssetForListingType, true) ?? throw new InvalidOperationException(nameof(asset));

		SetProperty(asset, "Amount", amount);
		SetProperty(asset, "AssetID", assetID);
		SetProperty(asset, "ClassID", 1UL);
		SetProperty(asset, "Index", index);
		SetProperty(asset, "PreviousAssetID", previousAssetID);
		SetProperty(asset, "Rarity", EAssetRarity.Common);
		SetProperty(asset, "RealAppID", 1U);
		SetProperty(asset, "Tradable", tradable);
		SetProperty(asset, "Type", EAssetType.TradingCard);

		return asset;
	}

	private static ulong[] Deduplicate(IEnumerable<object> assets, IEnumerable<object> previouslyAnnouncedAssets, uint targetAmount) {
		Type listType = typeof(List<>).MakeGenericType(AssetForListingType);
		object assetList = Activator.CreateInstance(listType) ?? throw new InvalidOperationException(nameof(assetList));
		object previousList = Activator.CreateInstance(listType) ?? throw new InvalidOperationException(nameof(previousList));

		foreach (object asset in assets) {
			((IList) assetList).Add(asset);
		}

		foreach (object asset in previouslyAnnouncedAssets) {
			((IList) previousList).Add(asset);
		}

		Type keyType = typeof(ValueTuple<uint, ulong, uint, EAssetType, EAssetRarity>);
		Type setType = typeof(Dictionary<ulong, uint>);
		Type stateType = typeof(Dictionary<,>).MakeGenericType(keyType, setType);
		object state = Activator.CreateInstance(stateType) ?? throw new InvalidOperationException(nameof(state));
		object set = Activator.CreateInstance(setType) ?? throw new InvalidOperationException(nameof(set));

		((IDictionary) set).Add(1UL, targetAmount);
		((IDictionary) state).Add((Asset.SteamAppID, Asset.SteamCommunityContextID, 1U, EAssetType.TradingCard, EAssetRarity.Common), set);

		IEnumerable selectedAssets = InvokeMethod<IEnumerable>(GetDeduplicatedAssetsForListingMethod, null, assetList, state, previousList);

		List<ulong> selectedAssetIDs = [
			.. from object selectedAsset in selectedAssets select (ulong) GetProperty(selectedAsset, "AssetID").GetValue(selectedAsset)!
		];

		selectedAssetIDs.Sort();

		return [.. selectedAssetIDs];
	}
}
#pragma warning restore CA1812 // False positive, the class is used internally by MSTest
