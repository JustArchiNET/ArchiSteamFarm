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

namespace ArchiSteamFarm.TrimmingCheck;

internal sealed class AssemblyResolver : IDisposable {
	// Emitted by the compiler due to AllowUnsafeBlocks, those are never loaded in the runtime
	private const string IgnoredNamespace = "System.Security.Permissions.";

	private readonly Dictionary<string, AssemblyMetadata?> Assemblies = new(StringComparer.OrdinalIgnoreCase);
	private readonly string[] Directories;

	internal AssemblyResolver(params string[] directories) {
		if ((directories == null) || (directories.Length == 0)) {
			throw new ArgumentNullException(nameof(directories));
		}

		Directories = directories;
	}

	public void Dispose() {
		foreach (AssemblyMetadata? assembly in Assemblies.Values) {
			assembly?.Dispose();
		}
	}

	internal IReadOnlyCollection<string> GetMissingReferences(string assemblyName) {
		ArgumentException.ThrowIfNullOrEmpty(assemblyName);

		MetadataReader reader = GetAssembly(assemblyName)?.Reader ?? throw new FileNotFoundException(assemblyName);

		SortedSet<string> result = new(StringComparer.Ordinal);

		foreach (string typeName in from handle in reader.TypeReferences let typeName = SignatureProvider.GetTypeName(reader, handle) where !typeName.StartsWith(IgnoredNamespace, StringComparison.Ordinal) && (ResolveType(reader, handle) == null) select typeName) {
			result.Add(typeName);
		}

		foreach (MemberReference member in reader.MemberReferences.Select(reader.GetMemberReference)) {
			// Members of missing types were already reported above, and those of arrays are provided by the runtime
			if (ResolveType(reader, member.Parent) is not (var assembly, var type)) {
				continue;
			}

			MemberReferenceKind kind = member.GetKind();

			string memberName = SignatureProvider.GetMemberName(reader, member);

			if (!HasMember(assembly, type, kind, memberName)) {
				result.Add($"{SignatureProvider.GetTypeName(assembly.Reader, type)}::{memberName}");
			}
		}

		return result;
	}

	private AssemblyMetadata? GetAssembly(string assemblyName) {
		ArgumentException.ThrowIfNullOrEmpty(assemblyName);

		if (Assemblies.TryGetValue(assemblyName, out AssemblyMetadata? assembly)) {
			return assembly;
		}

		string? path = Directories.Select(directory => Path.Combine(directory, $"{assemblyName}.dll")).FirstOrDefault(File.Exists);

		assembly = !string.IsNullOrEmpty(path) ? new AssemblyMetadata(path) : null;

		Assemblies[assemblyName] = assembly;

		return assembly;
	}

	private bool HasMember(AssemblyMetadata assembly, TypeDefinitionHandle handle, MemberReferenceKind kind, string memberName) {
		ArgumentNullException.ThrowIfNull(assembly);
		ArgumentException.ThrowIfNullOrEmpty(memberName);

		MetadataReader reader = assembly.Reader;
		TypeDefinition type = reader.GetTypeDefinition(handle);

		IEnumerable<string> memberNames = kind switch {
			MemberReferenceKind.Field => type.GetFields().Select(field => SignatureProvider.GetMemberName(reader, reader.GetFieldDefinition(field))),
			MemberReferenceKind.Method => type.GetMethods().Select(method => SignatureProvider.GetMemberName(reader, reader.GetMethodDefinition(method))),
			_ => throw new InvalidOperationException(nameof(kind))
		};

		if (memberNames.Contains(memberName, StringComparer.Ordinal)) {
			return true;
		}

		// The member might be also inherited
		return ResolveType(reader, type.BaseType) is (var baseAssembly, var baseType) && HasMember(baseAssembly, baseType, kind, memberName);
	}

	private (AssemblyMetadata Assembly, TypeDefinitionHandle Type)? ResolveType(MetadataReader reader, EntityHandle handle) {
		while (true) {
			ArgumentNullException.ThrowIfNull(reader);

			if (handle.IsNil) {
				return null;
			}

			switch (handle.Kind) {
				case HandleKind.TypeDefinition:
					AssemblyMetadata? currentAssembly = GetAssembly(reader.GetString(reader.GetAssemblyDefinition().Name));

					return currentAssembly != null ? (currentAssembly, (TypeDefinitionHandle) handle) : null;
				case HandleKind.TypeReference:
					EntityHandle scope = handle;

					// Nested types point at their declaring types
					while (scope.Kind == HandleKind.TypeReference) {
						scope = reader.GetTypeReference((TypeReferenceHandle) scope).ResolutionScope;
					}

					return scope.Kind != HandleKind.AssemblyReference ? null : ResolveType(reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle) scope).Name), SignatureProvider.GetTypeName(reader, (TypeReferenceHandle) handle));

				case HandleKind.TypeSpecification:
					BlobReader signature = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle) handle).Signature);

					if (signature.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) {
						return null;
					}

					// Skip over class/valuetype, we're interested only in the generic type itself
					signature.ReadCompressedInteger();

					handle = signature.ReadTypeHandle();

					continue;
				default:
					return null;
			}
		}
	}

	private (AssemblyMetadata Assembly, TypeDefinitionHandle Type)? ResolveType(string assemblyName, string typeName) {
		while (true) {
			ArgumentException.ThrowIfNullOrEmpty(assemblyName);
			ArgumentException.ThrowIfNullOrEmpty(typeName);

			AssemblyMetadata? assembly = GetAssembly(assemblyName);

			if (assembly == null) {
				return null;
			}

			if (assembly.Types.TryGetValue(typeName, out TypeDefinitionHandle type)) {
				return (assembly, type);
			}

			// Only top-level types are forwarded, nested ones follow them
			string topLevelTypeName = typeName.Split(SignatureProvider.NestedTypeSeparator, 2)[0];

			if (assembly.ForwardedTypes.TryGetValue(topLevelTypeName, out string? forwardedAssemblyName)) {
				assemblyName = forwardedAssemblyName;

				continue;
			}

			return null;
		}
	}
}
