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
using JetBrains.Annotations;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static ArchiSteamFarm.Core.ASF;

namespace ArchiSteamFarm.Tests;

#pragma warning disable CA1812 // False positive, the class is used during MSTest
[TestClass]
internal sealed class ASFTests : TestBase {
	[UsedImplicitly]
	public ASFTests(TestContext testContext) : base(testContext) => ArgumentNullException.ThrowIfNull(testContext);

	[DataRow("Test")]
	[DataRow("Test Bot")]
	[DataRow("Test.Bot")]
	[TestMethod]
	internal void AcceptsValidBotNames(string botName) {
		ArgumentException.ThrowIfNullOrEmpty(botName);

		Assert.IsTrue(IsValidBotName(botName));
	}

	[DataRow(".hidden")]
	[DataRow("..")]
	[DataRow("ASF")]
	[DataRow("asf")]
	[DataRow("subdir/bot")]
	[DataRow(@"subdir\bot")]
	[DataRow("subdir/../bot")]
	[DataRow("/tmp/bot")]
	[DataRow(@"D:\ASF\bot")]
	[DataRow(@"\\server\share\bot")]
	[DataRow(@"\\?\C:\ASF\bot")]
	[DataRow(@"\\.\C:\ASF\bot")]
	[TestMethod]
	internal void RejectsInvalidBotNames(string botName) {
		ArgumentException.ThrowIfNullOrEmpty(botName);

		Assert.IsFalse(IsValidBotName(botName));
	}

	[OSCondition(OperatingSystems.Windows)]
	[TestMethod]
	internal void RejectsWindowsDriveRelativeBotNames() => Assert.IsFalse(IsValidBotName("D:bot"));
}
#pragma warning restore CA1812 // False positive, the class is used during MSTest
