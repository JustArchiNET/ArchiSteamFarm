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

using System.ComponentModel;
using System.Net;
using ArchiSteamFarm.IPC.Controllers.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ArchiSteamFarm.OfficialPlugins.SteamTokenDumper;

[Description("Describes global config properties added by the plugins, which belong to the same config as those of ASF")]
[Route("Api/SteamTokenDumperPlugin")]
[Tags(nameof(GlobalConfigExtension))]
public sealed class SteamTokenDumperController : ArchiController {
	[EndpointDescription("This endpoint exists only for describing the properties, response always includes their default values, and not those from the config")]
	[EndpointSummary("Fetches global config properties added by the plugin")]
	[HttpGet(nameof(GlobalConfigExtension))]
	[ProducesResponseType<GlobalConfigExtension>((int) HttpStatusCode.OK)]
	public ActionResult<GlobalConfigExtension> Get() => Ok(new GlobalConfigExtension());
}
