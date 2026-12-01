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
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.IPC.Integration;
using JetBrains.Annotations;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ArchiSteamFarm.IPC.OpenApi;

[UsedImplicitly]
internal sealed class SchemaTransformer : IOpenApiSchemaTransformer {
	public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken) {
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentNullException.ThrowIfNull(context);

		ApplyCustomAttributes(schema, context);
		ApplyDefaultValue(schema, context);
		ApplyDictionaryKeyType(schema, context);
		ApplyEnumDefinition(schema, context);
		ApplyUniqueItems(schema, context);

		return Task.CompletedTask;
	}

	private static void ApplyCustomAttributes(OpenApiSchema schema, OpenApiSchemaTransformerContext context) {
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentNullException.ThrowIfNull(context);

		if (context.JsonPropertyInfo?.AttributeProvider == null) {
			return;
		}

		foreach (CustomSwaggerAttribute customSwaggerAttribute in context.JsonPropertyInfo.AttributeProvider.GetCustomAttributes(typeof(CustomSwaggerAttribute), true)) {
			customSwaggerAttribute.Apply(schema);
		}
	}

	private static void ApplyDefaultValue(OpenApiSchema schema, OpenApiSchemaTransformerContext context) {
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentNullException.ThrowIfNull(context);

		if (schema.Default != null) {
			return;
		}

		JsonPropertyInfo? jsonPropertyInfo = context.JsonPropertyInfo;

		if ((jsonPropertyInfo == null) || !OpenApiSchemaReferenceIdProvider.TryGetDefaultValue(jsonPropertyInfo, out JsonNode? defaultValue)) {
			return;
		}

		if (defaultValue is JsonObject { Count: 0 }) {
			// OpenAPI.NET omits empty JsonObjects from Default, so add the keyword directly to preserve the empty object.
			schema.Extensions ??= new Dictionary<string, IOpenApiExtension>(1, StringComparer.Ordinal);
			schema.Extensions["default"] = new JsonNodeExtension(defaultValue.DeepClone());
		} else {
			schema.Default = defaultValue?.DeepClone() ?? JsonNullSentinel.JsonNull;
		}
	}

	private static void ApplyDictionaryKeyType(OpenApiSchema schema, OpenApiSchemaTransformerContext context) {
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentNullException.ThrowIfNull(context);

		if ((schema.AdditionalProperties == null) || context.JsonTypeInfo.KeyType is not { } keyType) {
			return;
		}

		schema.AddExtension("x-key-type", new JsonNodeExtension(JsonValue.Create(keyType.ToString())));

		schema.PropertyNames ??= GetDictionaryKeyNamesSchema(keyType);
	}

	private static void ApplyEnumDefinition(OpenApiSchema schema, OpenApiSchemaTransformerContext context) {
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentNullException.ThrowIfNull(context);

		// Nullable enums are described by their underlying enum
		Type enumType = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;

		if (!enumType.IsEnum) {
			return;
		}

		if (enumType.IsDefined(typeof(FlagsAttribute), false)) {
			schema.Format = "flags";
		}

		JsonObject definition = new();

		foreach (object? enumValue in enumType.GetEnumValuesAsUnderlyingType()) {
			if (enumValue == null) {
				throw new InvalidOperationException(nameof(enumValue));
			}

			string? enumName = Enum.GetName(enumType, enumValue);

			if (string.IsNullOrEmpty(enumName)) {
				// Fallback
				enumName = enumValue.ToString();

				if (string.IsNullOrEmpty(enumName)) {
					throw new InvalidOperationException(nameof(enumName));
				}
			}

			if (definition.ContainsKey(enumName)) {
				// This is possible if we have multiple names for the same enum value, we'll ignore additional ones
				continue;
			}

			// OpenApi seems to support only int and long from underlying enum types: https://learn.microsoft.com/dotnet/csharp/language-reference/builtin-types/integral-numeric-types
			definition[enumName] = enumValue switch {
				sbyte value => JsonValue.Create((int) value),
				byte value => JsonValue.Create((int) value),
				short value => JsonValue.Create((int) value),
				ushort value => JsonValue.Create((int) value),
				int value => JsonValue.Create(value),
				uint value => JsonValue.Create((long) value),
				long value => JsonValue.Create(value),
				ulong value => JsonValue.Create(value.ToString(CultureInfo.InvariantCulture)),
				nint value when nint.Size <= 4 => JsonValue.Create((int) value),
				nint value when nint.Size <= 8 => JsonValue.Create((long) value),
				nint value => JsonValue.Create(value.ToString(CultureInfo.InvariantCulture)),
				nuint value when nuint.Size <= 4 => JsonValue.Create((long) value),
				nuint value => JsonValue.Create(value.ToString(CultureInfo.InvariantCulture)),
				_ => throw new InvalidOperationException(nameof(enumValue))
			};
		}

		schema.AddExtension("x-definition", new JsonNodeExtension(definition));
	}

	[UnconditionalSuppressMessage("AssemblyLoadTrimming", "IL2075", Justification = "OpenAPI only considers types already used by its JSON metadata")]
	private static void ApplyUniqueItems(OpenApiSchema schema, OpenApiSchemaTransformerContext context) {
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentNullException.ThrowIfNull(context);

		if ((schema.UniqueItems == true) || (schema.Items == null)) {
			return;
		}

		Type type = context.JsonTypeInfo.Type;

		if (IsSetInterface(type) || type.GetInterfaces().Any(IsSetInterface)) {
			schema.UniqueItems = true;
		}
	}

	private static OpenApiSchema? GetDictionaryKeyNamesSchema(Type keyType) {
		ArgumentNullException.ThrowIfNull(keyType);

		int maximumDigits = keyType switch {
			_ when keyType == typeof(byte) => 3,
			_ when keyType == typeof(sbyte) => 3,
			_ when keyType == typeof(ushort) => 5,
			_ when keyType == typeof(short) => 5,
			_ when keyType == typeof(uint) => 10,
			_ when keyType == typeof(int) => 10,
			_ when keyType == typeof(ulong) => 20,
			_ when keyType == typeof(long) => 19,
			_ when keyType == typeof(nuint) => nuint.Size <= 4 ? 10 : 20,
			_ when keyType == typeof(nint) => nint.Size <= 4 ? 10 : 19,
			_ when keyType == typeof(UInt128) => 39,
			_ when keyType == typeof(Int128) => 39,
			_ => 0
		};

		if (maximumDigits == 0) {
			return null;
		}

		bool signed = (keyType == typeof(sbyte)) || (keyType == typeof(short)) || (keyType == typeof(int)) || (keyType == typeof(long)) || (keyType == typeof(nint)) || (keyType == typeof(Int128));

		return new OpenApiSchema {
			MaxLength = maximumDigits + (signed ? 1 : 0),
			MinLength = 1,
			Pattern = signed ? "^-?[0-9]+$" : "^[0-9]+$",
			Type = JsonSchemaType.String
		};
	}

	private static bool IsSetInterface(Type type) {
		ArgumentNullException.ThrowIfNull(type);

		if (!type.IsGenericType) {
			return false;
		}

		Type genericTypeDefinition = type.GetGenericTypeDefinition();

		return (genericTypeDefinition == typeof(ISet<>)) || (genericTypeDefinition == typeof(IReadOnlySet<>)) || (genericTypeDefinition == typeof(IImmutableSet<>));
	}
}
