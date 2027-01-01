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
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ArchiSteamFarm.TrimmingCheck;

// Bundled plugins are published separately from the core, so the trimmer needs to be told about them, otherwise it removes what only they use
// This tool resolves everything that the plugins reference against already trimmed assemblies, and fails if anything is missing
file static class Program {
	private static bool CheckPlugin(string trimmedDirectory, string pluginDirectory) {
		ArgumentException.ThrowIfNullOrEmpty(trimmedDirectory);
		ArgumentException.ThrowIfNullOrEmpty(pluginDirectory);

		string pluginName = Path.GetFileName(pluginDirectory);

		using AssemblyResolver assemblyResolver = new(trimmedDirectory, pluginDirectory);

		IReadOnlyCollection<string> missingReferences = assemblyResolver.GetMissingReferences(pluginName);

		if (missingReferences.Count == 0) {
			Console.WriteLine($"{pluginName}: OK");

			return true;
		}

		foreach (string missingReference in missingReferences) {
			Console.Error.WriteLine($"{pluginName}: missing {missingReference}");
		}

		return false;
	}

	private static int Main(string[] args) {
		ArgumentNullException.ThrowIfNull(args);

		if (args.Length != 3) {
			Console.Error.WriteLine($"Usage: {nameof(TrimmingCheck)} <core intermediate directory> <variant> <plugins directory>");

			return 1;
		}

		string intermediateDirectory = args[0];
		string variant = args[1];
		string pluginsDirectory = args[2];

		if (!Directory.Exists(intermediateDirectory) || !Directory.Exists(pluginsDirectory)) {
			Console.Error.WriteLine($"Both {intermediateDirectory} and {pluginsDirectory} must exist, publish the core and the plugins first");

			return 1;
		}

		string[] trimmedDirectories = [.. Directory.EnumerateDirectories(intermediateDirectory, "linked", SearchOption.AllDirectories).Where(directory => Path.GetFileName(Path.GetDirectoryName(directory)) == variant)];

		if (trimmedDirectories.Length != 1) {
			Console.Error.WriteLine($"Expected exactly one directory with trimmed assemblies for {variant} in {intermediateDirectory}, found {trimmedDirectories.Length}");

			return 1;
		}

		string[] pluginDirectories = [.. Directory.EnumerateDirectories(pluginsDirectory).Order(StringComparer.Ordinal)];

		if (pluginDirectories.Length == 0) {
			Console.Error.WriteLine($"No plugins found in {pluginsDirectory}");

			return 1;
		}

		bool success = true;

		foreach (string _ in pluginDirectories.Where(pluginDirectory => !CheckPlugin(trimmedDirectories[0], pluginDirectory))) {
			success = false;
		}

		if (!success) {
			Console.Error.WriteLine("Ensure that the plugins are published before the core, and that it's published with BundledPluginsDirectory property pointing at them");

			return 1;
		}

		return 0;
	}
}
