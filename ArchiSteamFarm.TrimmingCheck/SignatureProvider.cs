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
using System.Reflection.Metadata;

namespace ArchiSteamFarm.TrimmingCheck;

// Converts signatures to text, which allows us to compare members between different assemblies
internal sealed class SignatureProvider : ISignatureTypeProvider<string, object?> {
	internal const char NestedTypeSeparator = '/';

	private static readonly SignatureProvider Instance = new();

	private SignatureProvider() { }

	public string GetArrayType(string elementType, ArrayShape shape) => $"{elementType}[{new string(',', shape.Rank - 1)}]";
	public string GetByReferenceType(string elementType) => $"{elementType}&";
	public string GetFunctionPointerType(MethodSignature<string> signature) => $"delegate*<{string.Join(", ", signature.ParameterTypes)}, {signature.ReturnType}>";
	public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => $"{genericType}<{string.Join(", ", typeArguments)}>";
	public string GetGenericMethodParameter(object? genericContext, int index) => $"!!{index}";
	public string GetGenericTypeParameter(object? genericContext, int index) => $"!{index}";
	public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => $"{unmodifiedType} {(isRequired ? "modreq" : "modopt")}({modifier})";
	public string GetPinnedType(string elementType) => elementType;
	public string GetPointerType(string elementType) => $"{elementType}*";
	public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();
	public string GetSZArrayType(string elementType) => $"{elementType}[]";
	public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => GetTypeName(reader, handle);
	public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => GetTypeName(reader, handle);

	public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) {
		ArgumentNullException.ThrowIfNull(reader);

		return reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
	}

	internal static string GetMemberName(MetadataReader reader, FieldDefinition field) {
		ArgumentNullException.ThrowIfNull(reader);

		return GetMemberName(reader.GetString(field.Name), field.DecodeSignature(Instance, null));
	}

	internal static string GetMemberName(MetadataReader reader, MemberReference member) {
		ArgumentNullException.ThrowIfNull(reader);

		string name = reader.GetString(member.Name);

		return member.GetKind() switch {
			MemberReferenceKind.Field => GetMemberName(name, member.DecodeFieldSignature(Instance, null)),
			MemberReferenceKind.Method => GetMemberName(name, member.DecodeMethodSignature(Instance, null)),
			_ => throw new InvalidOperationException(nameof(member))
		};
	}

	internal static string GetMemberName(MetadataReader reader, MethodDefinition method) {
		ArgumentNullException.ThrowIfNull(reader);

		return GetMemberName(reader.GetString(method.Name), method.DecodeSignature(Instance, null));
	}

	internal static string GetTypeName(MetadataReader reader, TypeDefinitionHandle handle) {
		ArgumentNullException.ThrowIfNull(reader);

		TypeDefinition type = reader.GetTypeDefinition(handle);
		TypeDefinitionHandle declaringType = type.GetDeclaringType();

		return declaringType.IsNil ? GetTypeName(reader, type.Namespace, type.Name) : $"{GetTypeName(reader, declaringType)}{NestedTypeSeparator}{reader.GetString(type.Name)}";
	}

	internal static string GetTypeName(MetadataReader reader, TypeReferenceHandle handle) {
		ArgumentNullException.ThrowIfNull(reader);

		TypeReference type = reader.GetTypeReference(handle);

		return type.ResolutionScope.Kind != HandleKind.TypeReference ? GetTypeName(reader, type.Namespace, type.Name) : $"{GetTypeName(reader, (TypeReferenceHandle) type.ResolutionScope)}{NestedTypeSeparator}{reader.GetString(type.Name)}";
	}

	internal static string GetTypeName(MetadataReader reader, StringHandle typeNamespace, StringHandle name) {
		ArgumentNullException.ThrowIfNull(reader);

		return typeNamespace.IsNil ? reader.GetString(name) : $"{reader.GetString(typeNamespace)}.{reader.GetString(name)}";
	}

	private static string GetMemberName(string name, string fieldType) {
		ArgumentException.ThrowIfNullOrEmpty(name);
		ArgumentException.ThrowIfNullOrEmpty(fieldType);

		return $"{name} : {fieldType}";
	}

	private static string GetMemberName(string name, MethodSignature<string> signature) {
		ArgumentException.ThrowIfNullOrEmpty(name);

		string genericParameters = signature.GenericParameterCount > 0 ? $"`{signature.GenericParameterCount}" : "";

		return $"{name}{genericParameters}({string.Join(", ", signature.ParameterTypes)}) : {signature.ReturnType}";
	}
}
