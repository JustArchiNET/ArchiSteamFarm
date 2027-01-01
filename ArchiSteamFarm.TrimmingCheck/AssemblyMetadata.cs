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
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace ArchiSteamFarm.TrimmingCheck;

internal sealed class AssemblyMetadata : IDisposable {
	internal readonly Dictionary<string, string> ForwardedTypes = new(StringComparer.Ordinal);
	internal readonly MetadataReader Reader;
	internal readonly Dictionary<string, TypeDefinitionHandle> Types = new(StringComparer.Ordinal);

	private readonly PEReader PeReader;

	internal AssemblyMetadata(string path) {
		ArgumentException.ThrowIfNullOrEmpty(path);

		PeReader = new PEReader(File.OpenRead(path));
		Reader = PeReader.GetMetadataReader();

		foreach (TypeDefinitionHandle handle in Reader.TypeDefinitions) {
			Types[SignatureProvider.GetTypeName(Reader, handle)] = handle;
		}

		foreach (ExportedType type in Reader.ExportedTypes.Select(Reader.GetExportedType).Where(static type => type.Implementation.Kind == HandleKind.AssemblyReference)) {
			ForwardedTypes[SignatureProvider.GetTypeName(Reader, type.Namespace, type.Name)] = Reader.GetString(Reader.GetAssemblyReference((AssemblyReferenceHandle) type.Implementation).Name);
		}
	}

	public void Dispose() => PeReader.Dispose();
}
