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
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.IPC.Integration;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Mvc.Infrastructure;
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
		ApplyPolymorphism(schema, context.JsonTypeInfo);
		ApplyRequiredProperties(schema, context.JsonTypeInfo);
		ApplyUniqueItems(schema, context);
		ApplyValidValuesOutsideLimits(schema);

		return Task.CompletedTask;
	}

	private static void ApplyCustomAttributes(OpenApiSchema schema, OpenApiSchemaTransformerContext context) {
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentNullException.ThrowIfNull(context);

		ICustomAttributeProvider? attributeProvider = context.JsonPropertyInfo != null ? context.JsonPropertyInfo.AttributeProvider : GetParameterInfo(context);

		if (attributeProvider == null) {
			return;
		}

		foreach (CustomSwaggerAttribute customSwaggerAttribute in attributeProvider.GetCustomAttributes(typeof(CustomSwaggerAttribute), true)) {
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

		switch (defaultValue) {
			case null when schema.Type is { } type && !type.HasFlag(JsonSchemaType.Null):
				// A null default is valid only where the schema accepts null. A non-nullable string doesn't, and neither does the shared schema of the object type of a nullable property, which the property only wraps with null.
				return;
			case JsonObject { Count: 0 }:
				// OpenAPI.NET omits empty JsonObjects from Default, so add the keyword directly to preserve the empty object.
				schema.Extensions ??= new Dictionary<string, IOpenApiExtension>(1, StringComparer.Ordinal);
				schema.Extensions["default"] = new JsonNodeExtension(defaultValue.DeepClone());

				break;
			default:
				schema.Default = defaultValue?.DeepClone() ?? JsonNullSentinel.JsonNull;

				break;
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

		// Flags enums accept any combination of their values, which a list of the values would reject
		if (enumType.IsDefined(typeof(FlagsAttribute), false)) {
			schema.Format = "flags";
		} else {
			ApplyEnumValues(schema, enumType, definition);
		}
	}

	private static void ApplyEnumValues(OpenApiSchema schema, Type enumType, JsonObject definition) {
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentNullException.ThrowIfNull(enumType);
		ArgumentNullException.ThrowIfNull(definition);

		// Describe integer enums with their values and format too, so that generic OpenAPI tools see an enum and not just an integer
		if (schema.Type is not { } type || !type.HasFlag(JsonSchemaType.Integer) || schema.Enum is { Count: > 0 }) {
			return;
		}

		List<JsonNode> values = new(definition.Count + 1);

		foreach ((_, JsonNode? value) in definition) {
			// Values that don't fit into a JSON number are written as strings, and an integer schema can't list them
			if ((value == null) || (value.GetValueKind() != JsonValueKind.Number)) {
				return;
			}

			values.Add(value.DeepClone());
		}

		// The schema of a nullable enum, when inlined, accepts null too
		if (type.HasFlag(JsonSchemaType.Null)) {
			values.Add(JsonNullSentinel.JsonNull);
		}

		schema.Enum = values;

		// Names of the values in the same order, null has none. It's not a part of the specification, but a convention which generic tools use for naming the values
		schema.AddExtension("x-enum-varnames", new JsonNodeExtension(new JsonArray([.. definition.Select(static member => JsonValue.Create(member.Key))])));

		schema.Format ??= GetIntegerFormat(Enum.GetUnderlyingType(enumType));
	}

	private static void ApplyPolymorphism(OpenApiSchema schema, JsonTypeInfo jsonTypeInfo) {
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentNullException.ThrowIfNull(jsonTypeInfo);

		// Derived types declared without a type discriminator are serialized without it, so the schema can't refer to it either
		if ((schema.Discriminator != null) && (jsonTypeInfo.PolymorphismOptions?.DerivedTypes.Any(static derivedType => derivedType.TypeDiscriminator != null) != true)) {
			schema.Discriminator = null;
		}
	}

	private static void ApplyRequiredProperties(OpenApiSchema schema, JsonTypeInfo jsonTypeInfo) {
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentNullException.ThrowIfNull(jsonTypeInfo);

		// Properties with ShouldSerialize() might be missing in our responses, even if we require them when reading the same type
		schema.Required?.ExceptWith(jsonTypeInfo.Properties.Where(IsSerializedConditionally).Select(static property => property.Name));

		if (schema.Properties == null) {
			return;
		}

		// Those without a setter exist only in our responses, which always include them. The serializer doesn't allow marking them as required, as it's not able to set them
		foreach (JsonPropertyInfo property in jsonTypeInfo.Properties.Where(property => property is { AssociatedParameter: null, Get: not null, IsGetNullable: false, Set: null } && !IsSerializedConditionally(property) && schema.Properties.ContainsKey(property.Name))) {
			schema.Required ??= new HashSet<string>(StringComparer.Ordinal);
			schema.Required.Add(property.Name);
		}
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

	private static void ApplyValidValuesOutsideLimits(OpenApiSchema schema) {
		ArgumentNullException.ThrowIfNull(schema);

		// Valid values of a collection restrict its elements, but those of a single value with limits are additional to them, e.g. 0 for a steam identifier that is not set
		// The limits alone would reject such values, including our own defaults, so we need to accept either of the two
		if ((schema.Items != null) || (schema.AnyOf?.Count > 0) || ((schema.Minimum == null) && (schema.Maximum == null) && (schema.MinLength == null) && (schema.MaxLength == null))) {
			return;
		}

		if ((schema.Extensions == null) || !schema.Extensions.TryGetValue(SwaggerValidValuesAttribute.ExtensionName, out IOpenApiExtension? extension) || extension is not JsonNodeExtension { Node: JsonArray { Count: > 0 } validValues }) {
			return;
		}

		schema.AnyOf = [
			new OpenApiSchema {
				Maximum = schema.Maximum,
				MaxLength = schema.MaxLength,
				Minimum = schema.Minimum,
				MinLength = schema.MinLength
			},
			new OpenApiSchema {
				Enum = [.. validValues.OfType<JsonNode>().Select(static value => value.DeepClone())]
			}
		];

		schema.Maximum = schema.Minimum = null;
		schema.MaxLength = schema.MinLength = null;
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

	private static string? GetIntegerFormat(Type underlyingType) {
		ArgumentNullException.ThrowIfNull(underlyingType);

		// OpenAPI integer formats are signed, so neither covers the whole range of unsigned 64-bit or native integers
		return underlyingType switch {
			_ when (underlyingType == typeof(sbyte)) || (underlyingType == typeof(byte)) || (underlyingType == typeof(short)) || (underlyingType == typeof(ushort)) || (underlyingType == typeof(int)) => "int32",
			_ when (underlyingType == typeof(uint)) || (underlyingType == typeof(long)) => "int64",
			_ => null
		};
	}

	private static ParameterInfo? GetParameterInfo(OpenApiSchemaTransformerContext context) {
		ArgumentNullException.ThrowIfNull(context);

		if (context.ParameterDescription?.ParameterDescriptor is not IParameterInfoParameterDescriptor { ParameterInfo: { } parameterInfo }) {
			return null;
		}

		// The same parameter is also provided for schemas nested in its own one, such as elements of a collection
		return getUnderlyingType(parameterInfo.ParameterType) == getUnderlyingType(context.JsonTypeInfo.Type) ? parameterInfo : null;

		static Type getUnderlyingType(Type type) => Nullable.GetUnderlyingType(type) ?? type;
	}

	private static bool IsSerializedConditionally(JsonPropertyInfo property) {
		ArgumentNullException.ThrowIfNull(property);

		// The serializer implements JsonIgnoreCondition.Never as a condition too, one that is always met
		return (property.ShouldSerialize != null) && (property.AttributeProvider?.GetCustomAttributes(typeof(JsonIgnoreAttribute), true).OfType<JsonIgnoreAttribute>().Any(static attribute => attribute.Condition == JsonIgnoreCondition.Never) != true);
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
