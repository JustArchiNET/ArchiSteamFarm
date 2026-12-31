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
using System.Threading.Tasks;
using ArchiSteamFarm.Helpers.Json;
using ArchiSteamFarm.IPC.Controllers.Api;
using ArchiSteamFarm.IPC.Requests;
using ArchiSteamFarm.IPC.Responses;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchiSteamFarm.Tests;

#pragma warning disable CA1812 // False positive, the class is used during MSTest
[TestClass]
internal sealed class BotControllerTests : TestBase {
	[UsedImplicitly]
	public BotControllerTests(TestContext testContext) : base(testContext) => ArgumentNullException.ThrowIfNull(testContext);

	[DataRow("""{ "Apps": [ 730, 0 ] }""")]
	[DataRow("""{ "Packages": [ 0 ] }""")]
	[TestMethod]
	internal async Task AddLicenseRejectsInvalidIDs(string json) {
		BotAddLicenseRequest request = json.ToJsonObject<BotAddLicenseRequest>() ?? throw new InvalidOperationException(nameof(request));

		ActionResult<GenericResponse> response = await new BotController().AddLicensePost("Test", request, CancellationToken).ConfigureAwait(false);

		Assert.IsInstanceOfType<BadRequestObjectResult>(response.Result);
	}

	[TestMethod]
	internal async Task RedeemPointsRejectsInvalidDefinitionID() {
		ActionResult<GenericResponse> response = await new BotController().RedeemPointsPost("Test", 0, cancellationToken: CancellationToken).ConfigureAwait(false);

		Assert.IsInstanceOfType<BadRequestObjectResult>(response.Result);
	}

	[DataRow("""{ "Apps": [ 730, 0 ] }""")]
	[DataRow("""{ "Packages": [ 0 ] }""")]
	[TestMethod]
	internal async Task RemoveLicenseRejectsInvalidIDs(string json) {
		BotRemoveLicenseRequest request = json.ToJsonObject<BotRemoveLicenseRequest>() ?? throw new InvalidOperationException(nameof(request));

		ActionResult<GenericResponse> response = await new BotController().RemoveLicensePost("Test", request, CancellationToken).ConfigureAwait(false);

		Assert.IsInstanceOfType<BadRequestObjectResult>(response.Result);
	}
}
#pragma warning restore CA1812
