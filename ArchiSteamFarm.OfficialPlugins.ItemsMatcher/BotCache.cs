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
using System.IO;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.Collections;
using ArchiSteamFarm.Core;
using ArchiSteamFarm.Helpers;
using ArchiSteamFarm.Helpers.Json;
using ArchiSteamFarm.Localization;
using ArchiSteamFarm.OfficialPlugins.ItemsMatcher.Data;
using ArchiSteamFarm.Steam.Data;
using JetBrains.Annotations;

namespace ArchiSteamFarm.OfficialPlugins.ItemsMatcher;

internal sealed class BotCache : SerializableFile {
	[JsonDisallowNull]
	[JsonInclude]
	[JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
	internal ConcurrentList<AssetForListing> LastAnnouncedAssetsForListing { get; private init; } = [];

	[JsonInclude]
	internal bool? LastAnnouncedMatchEverything {
		get;

		set {
			if (field == value) {
				return;
			}

			field = value;
			Utilities.InBackground(() => Save());
		}
	}

	[JsonInclude]
	internal ImmutableHashSet<EAssetType>? LastAnnouncedMatchableTypes {
		get;

		set {
			if (field == value) {
				return;
			}

			field = value;
			Utilities.InBackground(() => Save());
		}
	}

	[JsonInclude]
	internal byte? LastAnnouncedMaxTradeHoldDuration {
		get;

		set {
			if (field == value) {
				return;
			}

			field = value;
			Utilities.InBackground(() => Save());
		}
	}

	[JsonInclude]
	[JsonPropertyName("BackingLastAnnouncedTradeToken")]
	internal string? LastAnnouncedTradeToken {
		get;

		set {
			if (field == value) {
				return;
			}

			field = value;
			Utilities.InBackground(() => Save());
		}
	}

	[JsonInclude]
	[JsonPropertyName("BackingLastInventoryChecksumBeforeDeduplication")]
	internal string? LastInventoryChecksumBeforeDeduplication {
		get;

		set {
			if (field == value) {
				return;
			}

			field = value;
			Utilities.InBackground(() => Save());
		}
	}

	[JsonInclude]
	[JsonPropertyName("BackingLastRequestAt")]
	internal DateTime? LastRequestAt {
		get;

		set {
			if (field == value) {
				return;
			}

			field = value;
			Utilities.InBackground(() => Save());
		}
	}

	private BotCache(string filePath) : this() {
		ArgumentException.ThrowIfNullOrEmpty(filePath);

		FilePath = filePath;
	}

	[JsonConstructor]
	private BotCache() => LastAnnouncedAssetsForListing.OnModified += OnObjectModified;

	[UsedImplicitly]
	public bool ShouldSerializeLastAnnouncedAssetsForListing() => LastAnnouncedAssetsForListing.Count > 0;

	[UsedImplicitly]
	public bool ShouldSerializeLastAnnouncedMatchEverything() => LastAnnouncedMatchEverything.HasValue;

	[UsedImplicitly]
	public bool ShouldSerializeLastAnnouncedMatchableTypes() => LastAnnouncedMatchableTypes?.IsEmpty == false;

	[UsedImplicitly]
	public bool ShouldSerializeLastAnnouncedMaxTradeHoldDuration() => LastAnnouncedMaxTradeHoldDuration.HasValue;

	[UsedImplicitly]
	public bool ShouldSerializeLastAnnouncedTradeToken() => !string.IsNullOrEmpty(LastAnnouncedTradeToken);

	[UsedImplicitly]
	public bool ShouldSerializeLastInventoryChecksumBeforeDeduplication() => !string.IsNullOrEmpty(LastInventoryChecksumBeforeDeduplication);

	[UsedImplicitly]
	public bool ShouldSerializeLastRequestAt() => LastRequestAt.HasValue;

	protected override void Dispose(bool disposing) {
		if (disposing) {
			// Events we registered
			LastAnnouncedAssetsForListing.OnModified -= OnObjectModified;
		}

		// Base dispose
		base.Dispose(disposing);
	}

	protected override Task Save(CancellationToken cancellationToken = default) => Save(this, cancellationToken);

	internal static async Task<BotCache> CreateOrLoad(string filePath, CancellationToken cancellationToken = default) {
		ArgumentException.ThrowIfNullOrEmpty(filePath);

		if (!File.Exists(filePath)) {
			return new BotCache(filePath);
		}

		BotCache? botCache;

		try {
			string json = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);

			if (string.IsNullOrEmpty(json)) {
				ASF.ArchiLogger.LogGenericError(Strings.FormatErrorIsEmpty(nameof(json)));

				return new BotCache(filePath);
			}

			botCache = json.ToJsonObject<BotCache>();
		} catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
			throw;
		} catch (Exception e) {
			ASF.ArchiLogger.LogGenericException(e);

			return new BotCache(filePath);
		}

		if (botCache == null) {
			ASF.ArchiLogger.LogNullError(botCache);

			return new BotCache(filePath);
		}

		botCache.FilePath = filePath;

		return botCache;
	}

	private async void OnObjectModified(object? sender, EventArgs e) {
		if (string.IsNullOrEmpty(FilePath)) {
			return;
		}

		await Save().ConfigureAwait(false);
	}
}
