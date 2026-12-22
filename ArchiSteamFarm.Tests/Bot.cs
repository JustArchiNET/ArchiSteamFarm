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
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using ArchiSteamFarm.Core;
using ArchiSteamFarm.Helpers.Json;
using ArchiSteamFarm.Steam;
using ArchiSteamFarm.Steam.Data;
using ArchiSteamFarm.Steam.Storage;
using ArchiSteamFarm.Storage;
using JetBrains.Annotations;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static ArchiSteamFarm.Steam.Bot;

namespace ArchiSteamFarm.Tests;

#pragma warning disable CA1812 // False positive, the class is used during MSTest
[TestClass]
internal sealed class Bot : TestBase {
	[UsedImplicitly]
	public Bot(TestContext testContext) : base(testContext) => ArgumentNullException.ThrowIfNull(testContext);

	internal static Steam.Bot GenerateBot(string botName = "Test") {
		ArgumentException.ThrowIfNullOrEmpty(botName);

		ConstructorInfo? constructor = typeof(Steam.Bot).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, [typeof(string), typeof(BotConfig), typeof(BotDatabase)]);

		if (constructor == null) {
			throw new InvalidOperationException(nameof(constructor));
		}

		JsonObject emptyObject = new();

		BotConfig? botConfig = emptyObject.ToJsonObject<BotConfig>();

		if (botConfig == null) {
			throw new InvalidOperationException(nameof(botConfig));
		}

		BotDatabase? botDatabase = emptyObject.ToJsonObject<BotDatabase>();

		if (botDatabase == null) {
			throw new InvalidOperationException(nameof(botDatabase));
		}

		Core.ASF.GlobalDatabase ??= emptyObject.ToJsonObject<GlobalDatabase>();

		return constructor.Invoke([botName, botConfig, botDatabase]) is Steam.Bot result ? result : throw new InvalidOperationException(nameof(result));
	}

	[DataRow(" ")]
	[DataRow("\t")]
	[DataRow("\r\n")]
	[TestMethod]
	internal async Task IgnoresCommandPrefixFollowedByWhitespace(string whitespace) {
		ArgumentNullException.ThrowIfNull(whitespace);

		const ulong steamID = 76561197960265729;

		string? commandPrefix = Core.ASF.GlobalConfig != null ? Core.ASF.GlobalConfig.CommandPrefix : GlobalConfig.DefaultCommandPrefix;
		string message = $"{commandPrefix}{whitespace}";

		Steam.Bot bot = GenerateBot();

		await bot.Commands.HandleMessage(steamID, message, CancellationToken).ConfigureAwait(false);
		await bot.Commands.HandleMessage(1, 1, steamID, message, CancellationToken).ConfigureAwait(false);
	}

	[TestMethod]
	internal void MaxItemsBarelyEnoughForOneSet() {
		const uint relevantAppID = 42;

		Dictionary<uint, byte> itemsPerSet = new() {
			{ relevantAppID, MinCardsPerBadge },
			{ 43, MinCardsPerBadge + 1 }
		};

		HashSet<Asset> items = [];

		foreach ((uint appID, byte cards) in itemsPerSet) {
			for (byte i = 1; i <= cards; i++) {
				items.Add(CreateCard(i, realAppID: appID));
			}
		}

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, itemsPerSet, MinCardsPerBadge);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = items.Where(static item => item.RealAppID == relevantAppID).GroupBy(static item => (item.AppID, item.ContextID, item.ClassID, item.RealAppID, item.Type, item.Rarity)).ToDictionary(static group => group.Key, static group => (uint) group.Sum(static item => item.Amount));

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void MaxItemsTooSmall() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID),
			CreateCard(2, realAppID: appID)
		];

		Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => GetItemsForFullBadge(items, 2, appID, MinCardsPerBadge - 1));
	}

	[TestMethod]
	internal void MoreCardsThanNeeded() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID),
			CreateCard(1, realAppID: appID),
			CreateCard(2, realAppID: appID),
			CreateCard(3, realAppID: appID)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 3, appID);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new() {
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID, EAssetType.TradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 2, appID, EAssetType.TradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 3, appID, EAssetType.TradingCard, EAssetRarity.Common), 1 }
		};

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void MultipleSets() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID),
			CreateCard(1, realAppID: appID),
			CreateCard(2, realAppID: appID),
			CreateCard(2, realAppID: appID)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 2, appID);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new() {
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID, EAssetType.TradingCard, EAssetRarity.Common), 2 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 2, appID, EAssetType.TradingCard, EAssetRarity.Common), 2 }
		};

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void MultipleSetsDifferentAmount() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, amount: 2, realAppID: appID),
			CreateCard(2, realAppID: appID),
			CreateCard(2, realAppID: appID)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 2, appID);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new() {
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID, EAssetType.TradingCard, EAssetRarity.Common), 2 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 2, appID, EAssetType.TradingCard, EAssetRarity.Common), 2 }
		};

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void MutliRarityAndType() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID, type: EAssetType.TradingCard, rarity: EAssetRarity.Common),
			CreateCard(2, realAppID: appID, type: EAssetType.TradingCard, rarity: EAssetRarity.Common),

			CreateCard(1, realAppID: appID, type: EAssetType.FoilTradingCard, rarity: EAssetRarity.Uncommon),
			CreateCard(2, realAppID: appID, type: EAssetType.FoilTradingCard, rarity: EAssetRarity.Uncommon),

			CreateCard(1, realAppID: appID, type: EAssetType.FoilTradingCard, rarity: EAssetRarity.Rare),
			CreateCard(2, realAppID: appID, type: EAssetType.FoilTradingCard, rarity: EAssetRarity.Rare),

			// for better readability and easier verification when thinking about this test the items that shall be selected for sending are the ones below this comment
			CreateCard(1, realAppID: appID, type: EAssetType.TradingCard, rarity: EAssetRarity.Uncommon),
			CreateCard(2, realAppID: appID, type: EAssetType.TradingCard, rarity: EAssetRarity.Uncommon),
			CreateCard(3, realAppID: appID, type: EAssetType.TradingCard, rarity: EAssetRarity.Uncommon),

			CreateCard(1, realAppID: appID, type: EAssetType.FoilTradingCard, rarity: EAssetRarity.Common),
			CreateCard(3, realAppID: appID, type: EAssetType.FoilTradingCard, rarity: EAssetRarity.Common),
			CreateCard(7, realAppID: appID, type: EAssetType.FoilTradingCard, rarity: EAssetRarity.Common),

			CreateCard(2, realAppID: appID, type: EAssetType.Unknown, rarity: EAssetRarity.Rare),
			CreateCard(3, realAppID: appID, type: EAssetType.Unknown, rarity: EAssetRarity.Rare),
			CreateCard(4, realAppID: appID, type: EAssetType.Unknown, rarity: EAssetRarity.Rare)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 3, appID);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new() {
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID, EAssetType.TradingCard, EAssetRarity.Uncommon), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 2, appID, EAssetType.TradingCard, EAssetRarity.Uncommon), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 3, appID, EAssetType.TradingCard, EAssetRarity.Uncommon), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID, EAssetType.FoilTradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 3, appID, EAssetType.FoilTradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 7, appID, EAssetType.FoilTradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 2, appID, EAssetType.Unknown, EAssetRarity.Rare), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 3, appID, EAssetType.Unknown, EAssetRarity.Rare), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 4, appID, EAssetType.Unknown, EAssetRarity.Rare), 1 }
		};

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void NotAllCardsPresent() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID),
			CreateCard(2, realAppID: appID)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 3, appID);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new(0);
		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void OneSet() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID),
			CreateCard(2, realAppID: appID)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 2, appID);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new() {
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID, EAssetType.TradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 2, appID, EAssetType.TradingCard, EAssetRarity.Common), 1 }
		};

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void OtherAppIDFullSets() {
		const uint appID0 = 42;
		const uint appID1 = 43;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID0),
			CreateCard(1, realAppID: appID1)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(
			items, new Dictionary<uint, byte> {
				{ appID0, 1 },
				{ appID1, 1 }
			}
		);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new() {
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID0, EAssetType.TradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID1, EAssetType.TradingCard, EAssetRarity.Common), 1 }
		};

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void OtherAppIDNoSets() {
		const uint appID0 = 42;
		const uint appID1 = 43;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID0),
			CreateCard(1, realAppID: appID1)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(
			items, new Dictionary<uint, byte> {
				{ appID0, 2 },
				{ appID1, 2 }
			}
		);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new(0);

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void OtherAppIDOneSet() {
		const uint appID0 = 42;
		const uint appID1 = 43;
		const uint appID2 = 44;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID0),
			CreateCard(2, realAppID: appID0),

			CreateCard(1, realAppID: appID1),
			CreateCard(2, realAppID: appID1),
			CreateCard(3, realAppID: appID1)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(
			items, new Dictionary<uint, byte> {
				{ appID0, 3 },
				{ appID1, 3 },
				{ appID2, 3 }
			}
		);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new() {
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID1, EAssetType.TradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 2, appID1, EAssetType.TradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 3, appID1, EAssetType.TradingCard, EAssetRarity.Common), 1 }
		};

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void OtherRarityFullSets() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID, rarity: EAssetRarity.Common),
			CreateCard(1, realAppID: appID, rarity: EAssetRarity.Rare)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 1, appID);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new() {
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID, EAssetType.TradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID, EAssetType.TradingCard, EAssetRarity.Rare), 1 }
		};

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void OtherRarityNoSets() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID, rarity: EAssetRarity.Common),
			CreateCard(1, realAppID: appID, rarity: EAssetRarity.Rare)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 2, appID);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new(0);

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void OtherRarityOneSet() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID, rarity: EAssetRarity.Common),
			CreateCard(2, realAppID: appID, rarity: EAssetRarity.Common),
			CreateCard(1, realAppID: appID, rarity: EAssetRarity.Uncommon),
			CreateCard(2, realAppID: appID, rarity: EAssetRarity.Uncommon),
			CreateCard(3, realAppID: appID, rarity: EAssetRarity.Uncommon)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 3, appID);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new() {
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID, EAssetType.TradingCard, EAssetRarity.Uncommon), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 2, appID, EAssetType.TradingCard, EAssetRarity.Uncommon), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 3, appID, EAssetType.TradingCard, EAssetRarity.Uncommon), 1 }
		};

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void OtherTypeFullSets() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID, type: EAssetType.TradingCard),
			CreateCard(1, realAppID: appID, type: EAssetType.FoilTradingCard)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 1, appID);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new() {
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID, EAssetType.TradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID, EAssetType.FoilTradingCard, EAssetRarity.Common), 1 }
		};

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void OtherTypeNoSets() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID, type: EAssetType.TradingCard),
			CreateCard(1, realAppID: appID, type: EAssetType.FoilTradingCard)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 2, appID);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new(0);

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void OtherTypeOneSet() {
		const uint appID = 42;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID, type: EAssetType.TradingCard),
			CreateCard(2, realAppID: appID, type: EAssetType.TradingCard),
			CreateCard(1, realAppID: appID, type: EAssetType.FoilTradingCard),
			CreateCard(2, realAppID: appID, type: EAssetType.FoilTradingCard),
			CreateCard(3, realAppID: appID, type: EAssetType.FoilTradingCard)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 3, appID);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new() {
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID, EAssetType.FoilTradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 2, appID, EAssetType.FoilTradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 3, appID, EAssetType.FoilTradingCard, EAssetRarity.Common), 1 }
		};

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void RejectsInvalidBotNamesInGetFilePath() {
		string[] invalidBotNames = ["subdir/bot", @"subdir\bot", @"D:\ASF\bot", @"\\server\share\bot"];

		foreach (string botName in invalidBotNames) {
			foreach (EBotFileType fileType in Enum.GetValues<EBotFileType>()) {
				Assert.ThrowsExactly<ArgumentException>(() => GetFilePath(botName, fileType));
			}
		}
	}

	[DataRow(" ")]
	[DataRow("\t")]
	[DataRow("\r\n")]
	[TestMethod]
	internal async Task ResponseIgnoresWhitespaceOnlyCommands(string message) {
		ArgumentNullException.ThrowIfNull(message);

		Steam.Bot bot = GenerateBot();

		Assert.IsNull(await bot.Commands.Response(EBotUserAccess.Owner, message, cancellationToken: CancellationToken).ConfigureAwait(false));
	}

	[TestMethod]
	internal void ReturnsBotFilesDirectlyInConfigDirectory() {
		string configDirectory = Path.GetFullPath(SharedInfo.ConfigDirectory);

		foreach (string directory in Enum.GetValues<EBotFileType>().Select(static fileType => Path.GetDirectoryName(GetFilePath("Test", fileType)) ?? throw new InvalidOperationException())) {
			Assert.AreEqual(configDirectory, Path.GetFullPath(directory));
		}
	}

	[TestMethod]
	internal void SetUserInputAcceptsQrCodeLoginChoice() {
		Steam.Bot bot = GenerateBot();

		Assert.IsTrue(bot.SetUserInput(EUserInputType.QrCodeLogin, "Y"));
		Assert.IsTrue(bot.SetUserInput(EUserInputType.QrCodeLogin, "n"));
		Assert.IsFalse(bot.SetUserInput(EUserInputType.QrCodeLogin, "maybe"));
	}

	[TestMethod]
	internal void TooHighAmount() {
		const uint appID0 = 42;

		HashSet<Asset> items = [
			CreateCard(1, amount: 2, realAppID: appID0),
			CreateCard(2, realAppID: appID0)
		];

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 2, appID0);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult = new() {
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 1, appID0, EAssetType.TradingCard, EAssetRarity.Common), 1 },
			{ (Asset.SteamAppID, Asset.SteamCommunityContextID, 2, appID0, EAssetType.TradingCard, EAssetRarity.Common), 1 }
		};

		AssertResultMatchesExpectation(expectedResult, itemsToSend);
	}

	[TestMethod]
	internal void TooManyCardsForSingleTrade() {
		const uint appID = 42;

		HashSet<Asset> items = [];

		for (byte i = 0; i < Steam.Exchange.Trading.MaxItemsPerTrade; i++) {
			items.Add(CreateCard(1, realAppID: appID));
			items.Add(CreateCard(2, realAppID: appID));
		}

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, 2, appID);

		Assert.IsLessThanOrEqualTo(Steam.Exchange.Trading.MaxItemsPerTrade, itemsToSend.Count);
	}

	[TestMethod]
	internal void TooManyCardsForSingleTradeMultipleAppIDs() {
		const uint appID0 = 42;
		const uint appID1 = 43;

		HashSet<Asset> items = [];

		for (byte i = 0; i < 100; i++) {
			items.Add(CreateCard(1, realAppID: appID0));
			items.Add(CreateCard(2, realAppID: appID0));
			items.Add(CreateCard(1, realAppID: appID1));
			items.Add(CreateCard(2, realAppID: appID1));
		}

		Dictionary<uint, byte> itemsPerSet = new() {
			{ appID0, 2 },
			{ appID1, 2 }
		};

		HashSet<Asset> itemsToSend = GetItemsForFullBadge(items, itemsPerSet);

		Assert.IsLessThanOrEqualTo(Steam.Exchange.Trading.MaxItemsPerTrade, itemsToSend.Count);
	}

	[TestMethod]
	internal void TooManyCardsPerSet() {
		const uint appID0 = 42;
		const uint appID1 = 43;
		const uint appID2 = 44;

		HashSet<Asset> items = [
			CreateCard(1, realAppID: appID0),
			CreateCard(2, realAppID: appID0),
			CreateCard(3, realAppID: appID0),
			CreateCard(4, realAppID: appID0)
		];

		Assert.ThrowsExactly<InvalidOperationException>(() => GetItemsForFullBadge(
				items, new Dictionary<uint, byte> {
					{ appID0, 3 },
					{ appID1, 3 },
					{ appID2, 3 }
				}
			)
		);
	}

	private static void AssertResultMatchesExpectation(Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), uint> expectedResult, IReadOnlyCollection<Asset> itemsToSend) {
		ArgumentNullException.ThrowIfNull(expectedResult);
		ArgumentNullException.ThrowIfNull(itemsToSend);

		Dictionary<(uint AppID, ulong ContextID, ulong ClassID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), long> realResult = itemsToSend.GroupBy(static asset => (asset.AppID, asset.ContextID, asset.ClassID, asset.RealAppID, asset.Type, asset.Rarity)).ToDictionary(static group => group.Key, static group => group.Sum(static asset => asset.Amount));
		Assert.HasCount(expectedResult.Count, realResult);
		Assert.IsTrue(expectedResult.All(expectation => realResult.TryGetValue(expectation.Key, out long reality) && (expectation.Value == reality)));
	}

	private static Asset CreateCard(ulong classID, ulong instanceID = 0, uint amount = 1, bool marketable = false, bool tradable = false, uint realAppID = Asset.SteamAppID, EAssetType type = EAssetType.TradingCard, EAssetRarity rarity = EAssetRarity.Common) => new(Asset.SteamAppID, Asset.SteamCommunityContextID, classID, amount, new InventoryDescription(Asset.SteamAppID, classID, instanceID, marketable, tradable, realAppID, type, rarity));

	private static HashSet<Asset> GetItemsForFullBadge(IReadOnlyCollection<Asset> inventory, byte cardsPerSet, uint appID, ushort maxItems = Steam.Exchange.Trading.MaxItemsPerTrade) => GetItemsForFullBadge(inventory, new Dictionary<uint, byte> { { appID, cardsPerSet } }, maxItems);

	private static HashSet<Asset> GetItemsForFullBadge(IReadOnlyCollection<Asset> inventory, [SuppressMessage("ReSharper", "SuggestBaseTypeForParameter")] Dictionary<uint, byte> cardsPerSet, ushort maxItems = Steam.Exchange.Trading.MaxItemsPerTrade) {
		Dictionary<(uint AppID, ulong ContextID, uint RealAppID, EAssetType Type, EAssetRarity Rarity), List<uint>> inventorySets = Steam.Exchange.Trading.GetInventorySets(inventory);

		return [.. GetItemsForFullSets(inventory, inventorySets.ToDictionary(static kv => kv.Key, kv => (SetsToExtract: inventorySets[kv.Key][0], cardsPerSet[kv.Key.RealAppID])), maxItems)];
	}
}
#pragma warning restore CA1812 // False positive, the class is used during MSTest
