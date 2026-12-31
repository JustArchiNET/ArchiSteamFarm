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
using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.Storage;
using JetBrains.Annotations;

namespace ArchiSteamFarm.Plugins.Interfaces;

/// <summary>
///     Implementing this interface allows you to register your plugin in ASF, in turn providing you a way to implement your own custom logic.
/// </summary>
[JsonDerivedType(typeof(IPlugin))] // Describes plugins which don't implement any of the other interfaces
[JsonDerivedType(typeof(IWebInterface))]
[JsonPolymorphic(UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FallBackToNearestAncestor)]
[PublicAPI]
public interface IPlugin {
	/// <summary>
	///     ASF uses this property for identifying your plugin wherever the user selects it, such as update requests and <see cref="GlobalConfig.PluginsUpdateList" />.
	/// </summary>
	/// <returns>Name of the assembly that your plugin comes from.</returns>
	[Description($"Name of the assembly that the plugin comes from. Identifies the plugin in update requests and in {nameof(GlobalConfig.PluginsUpdateList)}")]
	[JsonInclude]
	public sealed string? AssemblyName => GetType().Assembly.GetName().Name;

	/// <summary>
	///     ASF will use this property as general plugin identifier for the user.
	/// </summary>
	/// <returns>String that will be used as the name of this plugin.</returns>
	[Description("Name of the plugin")]
	[JsonInclude]
	public string Name { get; }

	/// <summary>
	///     ASF uses this property for telling the user whether your plugin can be updated, that is, whether it implements <see cref="IPluginUpdates" />.
	/// </summary>
	/// <returns>Boolean value specifying whether your plugin supports updates. This does not tell whether there is any new version available.</returns>
	[Description("Specifies if the plugin supports being updated by ASF. This does not tell whether there is any new version available")]
	[JsonInclude]
	public sealed bool SupportsUpdates => this is IPluginUpdates;

	/// <summary>
	///     ASF will use this property as version indicator of your plugin to the user.
	///     You have a freedom in deciding what versioning you want to use, this is for identification purposes only.
	/// </summary>
	/// <returns>Version that will be shown to the user when plugin is loaded.</returns>
	[Description("Version of the plugin")]
	[JsonInclude]
	public Version Version { get; }

	/// <summary>
	///     ASF will call this method right after plugin initialization.
	/// </summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	public Task OnLoaded(CancellationToken cancellationToken = default);
}
