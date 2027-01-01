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
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Mime;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.Helpers.Json;
using ArchiSteamFarm.IPC;
using ArchiSteamFarm.IPC.Controllers.Api;
using ArchiSteamFarm.IPC.Integration;
using ArchiSteamFarm.IPC.OpenApi;
using ArchiSteamFarm.IPC.Requests;
using ArchiSteamFarm.IPC.Responses;
using ArchiSteamFarm.Plugins.Interfaces;
using ArchiSteamFarm.Steam;
using ArchiSteamFarm.Steam.Data;
using ArchiSteamFarm.Steam.Security;
using ArchiSteamFarm.Steam.Storage;
using ArchiSteamFarm.Storage;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Reader;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SteamKit2;

namespace ArchiSteamFarm.Tests;

#pragma warning disable CA1812 // False positive, the class is used during MSTest
[TestClass]
internal sealed class OpenApiTests : TestBase {
	private const string DocumentKey = "asf"; // ASP.NET registers the services of a document under its lowercase name
	private const string TestTag = "CustomTag";
	private const string TestTagDescription = "Section of the plugin";

	[UsedImplicitly]
	public OpenApiTests(TestContext testContext) : base(testContext) => ArgumentNullException.ThrowIfNull(testContext);

	[TestMethod]
	internal void ConditionallySerializedPropertiesAreNotRequired() {
		JsonTypeInfo<TestSerializationConditions> jsonTypeInfo = JsonUtilities.DefaultJsonSerializerOptions.GetTypeInfo<TestSerializationConditions>();

		OpenApiSchema schema = new() {
			Properties = jsonTypeInfo.Properties.ToDictionary(static property => property.Name, static IOpenApiSchema (_) => new OpenApiSchema(), StringComparer.Ordinal),
			Required = new HashSet<string>([nameof(TestSerializationConditions.NeverIgnored), nameof(TestSerializationConditions.IgnoredWhenNull)], StringComparer.Ordinal),
			Type = JsonSchemaType.Object
		};

		GetMethod(typeof(SchemaTransformer), "ApplyRequiredProperties").Invoke(null, [schema, jsonTypeInfo]);

		Assert.AreSequenceEqual([nameof(TestSerializationConditions.Computed), nameof(TestSerializationConditions.ComputedNeverIgnored), nameof(TestSerializationConditions.NeverIgnored)], schema.Required.Order(StringComparer.Ordinal));
	}

	[DoNotParallelize]
	[TestMethod]
	internal async Task CustomAttributesDescribeActionsOfPlugins() {
		OpenApiDocument document = await GenerateDocument(CancellationToken, typeof(TestController)).ConfigureAwait(false);

		IList<IOpenApiParameter>? parameters = document.Paths["/Api/Test/Parameters"].Operations?[HttpMethod.Get].Parameters;

		Assert.IsNotNull(parameters);

		IOpenApiSchema? steamID = parameters.Single(static parameter => parameter.Name == "steamID").Schema;

		Assert.IsNotNull(steamID);
		Assert.HasCount(2, steamID.AnyOf ?? []);

		// Both use the same type, but only one of them has the attribute
		IOpenApiSchema? described = parameters.Single(static parameter => parameter.Name == "described").Schema;
		IOpenApiSchema? plain = parameters.Single(static parameter => parameter.Name == "plain").Schema;

		Assert.IsNotNull(described);
		Assert.IsNotNull(plain);
		Assert.IsTrue(HasExtension(described, "x-valid-values"));
		Assert.IsFalse(HasExtension(plain, "x-valid-values"));

		IOpenApiSchema? ids = parameters.Single(static parameter => parameter.Name == "ids").Schema;

		Assert.IsNotNull(ids);
		Assert.IsNotNull(ids.Items);
		Assert.IsNull(ids.Minimum);
		Assert.AreEqual("1", ids.Items.Minimum);

		IOpenApiSchema? nullableStrings = GetResultValues(document, "/Api/Test/NullableStrings");

		Assert.IsNotNull(nullableStrings);
		Assert.AreEqual(JsonSchemaType.Null | JsonSchemaType.String, nullableStrings.Type);

		// Values of any type accept null already
		Assert.IsNull(GetResultValues(document, "/Api/Test/NullableElements")?.Type);

		// The controller describes its own tag, even if it's not named after it
		Assert.IsNotNull(document.Tags);
		Assert.AreEqual(TestTagDescription, document.Tags.Single(static tag => tag.Name == TestTag).Description);
	}

	[DataRow(typeof(Dictionary<int, string>), "^-?[0-9]+$")]
	[DataRow(typeof(Dictionary<string, string>), null)]
	[DataRow(typeof(Dictionary<ulong, string>), "^[0-9]+$")]
	[TestMethod]
	internal void DictionariesDescribeTheirKeys(Type type, string? expectedPattern) {
		ArgumentNullException.ThrowIfNull(type);

		OpenApiSchema schema = new() {
			AdditionalProperties = new OpenApiSchema { Type = JsonSchemaType.String },
			Type = JsonSchemaType.Object
		};

		ApplyToSchema("ApplyDictionaryKeyType", schema, type);

		Assert.IsNotNull(schema.Extensions);
		Assert.IsTrue(schema.Extensions.ContainsKey("x-key-type"));

		string? pattern = schema.PropertyNames?.Pattern;

		Assert.AreEqual(expectedPattern, pattern);
	}

	[DataRow(typeof(IPlugin), false)]
	[DataRow(typeof(TestPolymorphicBase), true)]
	[TestMethod]
	internal void DiscriminatorIsDescribedOnlyWhenSerialized(Type type, bool expected) {
		ArgumentNullException.ThrowIfNull(type);

		OpenApiSchema schema = new() {
			Discriminator = new OpenApiDiscriminator { PropertyName = "$type" },
			Type = JsonSchemaType.Object
		};

		GetMethod(typeof(SchemaTransformer), "ApplyPolymorphism").Invoke(null, [schema, JsonUtilities.DefaultJsonSerializerOptions.GetTypeInfo(type)]);

		Assert.AreEqual(expected, schema.Discriminator != null);
	}

	[DoNotParallelize]
	[TestMethod]
	internal async Task DocumentDescribesEverything() {
		OpenApiDocument document = await GenerateDocument(CancellationToken).ConfigureAwait(false);

		Assert.IsFalse(string.IsNullOrEmpty(document.Info.Description));
		Assert.IsNotNull(document.Tags);
		Assert.IsNotEmpty(document.Tags);

		foreach (OpenApiTag tag in document.Tags) {
			Assert.IsFalse(string.IsNullOrEmpty(tag.Description), tag.Name);
		}

		foreach ((string path, IOpenApiPathItem pathItem) in document.Paths) {
			foreach ((HttpMethod method, OpenApiOperation operation) in pathItem.Operations?.AsEnumerable() ?? []) {
				Assert.IsFalse(string.IsNullOrEmpty(operation.Summary), $"{method} {path}");

				foreach (IOpenApiParameter parameter in operation.Parameters ?? []) {
					Assert.IsFalse(string.IsNullOrEmpty(parameter.Description), $"{method} {path}: {parameter.Name}");
				}
			}
		}

		IDictionary<string, IOpenApiSchema>? components = document.Components?.Schemas;

		Assert.IsNotNull(components);

		// We can't describe properties of third-party types
		HashSet<string> typeNames = typeof(SharedInfo).Assembly.GetTypes().Select(static type => type.Name).ToHashSet(StringComparer.Ordinal);

		foreach ((string name, IOpenApiSchema component) in components.Where(component => typeNames.Contains(component.Key))) {
			AssertPropertiesAreDescribed(name, component);
		}
	}

	[DoNotParallelize]
	[TestMethod]
	internal async Task DocumentIsValidAndDescribesOnlyIntendedProperties() {
		OpenApiDocument document = await GenerateDocument(CancellationToken).ConfigureAwait(false);

		IDictionary<string, IOpenApiSchema>? components = document.Components?.Schemas;

		Assert.IsNotNull(components);

		// Components are shared, so nothing that describes a single property can end up there
		foreach ((string name, IOpenApiSchema component) in components) {
			Assert.IsFalse(HasExtension(component, "x-security-critical"), name);
			Assert.IsFalse(HasExtension(component, "x-valid-values"), name);
			Assert.IsNull(component.Maximum, name);
			Assert.IsNull(component.Minimum, name);
		}

		IDictionary<string, IOpenApiSchema>? botConfig = components[nameof(BotRequest)].Properties?[nameof(BotRequest.BotConfig)].Properties;

		Assert.IsNotNull(botConfig);
		Assert.IsTrue(HasExtension(botConfig[nameof(BotConfig.CompleteTypesToSend)], "x-valid-values"));
		Assert.IsFalse(HasExtension(botConfig[nameof(BotConfig.LootableTypes)], "x-valid-values"));

		foreach ((string path, IOpenApiPathItem pathItem) in document.Paths) {
			// Responses either describe their body, or don't have any
			foreach ((string statusCode, IOpenApiResponse response) in (pathItem.Operations?.Values.AsEnumerable() ?? []).SelectMany(static operation => operation.Responses?.AsEnumerable() ?? [])) {
				Assert.DoesNotContain(static mediaType => mediaType.Schema == null, response.Content?.Values.AsEnumerable() ?? [], $"{path}: {statusCode}");
			}
		}

		// Secrets are accepted, but never returned
		Assert.IsTrue(botConfig[nameof(BotConfig.SteamPassword)].WriteOnly);
		Assert.IsFalse(botConfig[nameof(BotConfig.CustomGamePlayedWhileIdle)].WriteOnly);

		IOpenApiSchema confirmation = components[nameof(Confirmation)];

		Assert.IsNotNull(confirmation.Properties);
		Assert.IsNotNull(confirmation.Required);
		Assert.IsTrue(confirmation.Properties["nonce"].WriteOnly);
		Assert.DoesNotContain("nonce", confirmation.Required);
		Assert.Contains("id", confirmation.Required);

		IDictionary<string, IOpenApiSchema>? authenticator = components[nameof(MobileAuthenticator)].Properties;

		Assert.IsNotNull(authenticator);
		Assert.IsTrue(authenticator["identity_secret"].WriteOnly);
		Assert.IsTrue(authenticator["shared_secret"].WriteOnly);

		// Properties without a setter are always included, but they might be null
		ISet<string>? botProperties = components[nameof(Bot)].Required;

		Assert.IsNotNull(botProperties);
		Assert.Contains(nameof(Bot.BotName), botProperties);
		Assert.Contains(nameof(Bot.IsConnectedAndLoggedOn), botProperties);
		Assert.DoesNotContain(nameof(Bot.PublicIP), botProperties);

		// Only plugins with web interface have its path
		IList<IOpenApiSchema>? plugins = components[nameof(IPlugin)].AnyOf;

		Assert.IsNotNull(plugins);
		Assert.HasCount(2, plugins);
		Assert.ContainsSingle(static plugin => plugin.Required?.Contains(nameof(IWebInterface.WebPath)) == true, plugins);

		// Every value of the enum has its name
		IOpenApiSchema assetType = components[nameof(EAssetType)];
		JsonNodeExtension? names = assetType.Extensions?["x-enum-varnames"] as JsonNodeExtension;

		Assert.IsNotNull(names);
		Assert.IsTrue(JsonNode.DeepEquals(new JsonArray([.. Enum.GetNames<EAssetType>().Select(static name => JsonValue.Create(name))]), names.Node));
		Assert.HasCount(Enum.GetValues<EAssetType>().Length, assetType.Enum ?? []);

		// This one is described manually
		OpenApiResponses? logResponses = document.Paths["/Api/NLog"].Operations?[HttpMethod.Get].Responses;

		Assert.IsNotNull(logResponses);

		foreach (string statusCode in (string[]) ["400", "401", "403"]) {
			Assert.IsNotNull(logResponses[statusCode].Content?[MediaTypeNames.Application.Json].Schema?.Properties, statusCode);
		}

		// Bots that aren't connected have no information about their inventories, and don't redeem any keys
		IOpenApiSchema? inventories = document.Paths["/Api/Bot/{botNames}/Inventory"].Operations?[HttpMethod.Get].Responses?["200"].Content?[MediaTypeNames.Application.Json].Schema?.Properties?["Result"].AdditionalProperties;

		Assert.IsNotNull(inventories);
		Assert.AreEqual(JsonSchemaType.Null | JsonSchemaType.Object, inventories.Type);

		IOpenApiSchema? redeemedKeys = document.Paths["/Api/Bot/{botNames}/Redeem"].Operations?[HttpMethod.Post].Responses?["200"].Content?[MediaTypeNames.Application.Json].Schema?.Properties?["Result"].AdditionalProperties;

		Assert.IsNotNull(redeemedKeys);
		Assert.AreEqual(JsonSchemaType.Object, redeemedKeys.Type);
		Assert.Contains(static schema => schema.Type == JsonSchemaType.Null, redeemedKeys.AdditionalProperties?.OneOf ?? []);

		// Requests rejected before reaching our actions have a different response, while those without any parameters can't be rejected
		IDictionary<string, IOpenApiMediaType>? invalidRequestContent = document.Paths["/Api/ASF"].Operations?[HttpMethod.Post].Responses?["400"].Content;

		Assert.IsNotNull(invalidRequestContent);
		Assert.AreSequenceEqual([MediaTypeNames.Application.Json, MediaTypeNames.Application.ProblemJson], invalidRequestContent.Keys.Order(StringComparer.Ordinal));

		// Strings in the path can be rejected as well, when they're blank
		invalidRequestContent = document.Paths["/Api/Bot/{botNames}"].Operations?[HttpMethod.Get].Responses?["400"].Content;

		Assert.IsNotNull(invalidRequestContent);
		Assert.AreSequenceEqual([MediaTypeNames.Application.Json, MediaTypeNames.Application.ProblemJson], invalidRequestContent.Keys.Order(StringComparer.Ordinal));

		invalidRequestContent = document.Paths["/Api/ASF"].Operations?[HttpMethod.Get].Responses?["400"].Content;

		Assert.IsNotNull(invalidRequestContent);
		Assert.AreSequenceEqual([MediaTypeNames.Application.Json], invalidRequestContent.Keys);

		// The default value of 0 is outside of the limits, so they can't be unconditional
		IOpenApiSchema? steamOwnerID = components[nameof(ASFRequest)].Properties?[nameof(ASFRequest.GlobalConfig)].Properties?[nameof(GlobalConfig.SteamOwnerID)];

		Assert.IsNotNull(steamOwnerID);
		Assert.IsNull(steamOwnerID.Minimum);
		Assert.HasCount(2, steamOwnerID.AnyOf ?? []);
	}

	[TestMethod]
	internal void SecurityCriticalDescribesCollectionAndNotItsItems() => AssertDescribesCollectionAndNotItsItems(new SwaggerSecurityCriticalAttribute(), "x-security-critical", JsonValue.Create(true));

	[DataRow(typeof(HashSet<string>), true)]
	[DataRow(typeof(IReadOnlySet<string>), true)]
	[DataRow(typeof(List<string>), false)]
	[TestMethod]
	internal void SetsHaveUniqueItems(Type type, bool expected) {
		ArgumentNullException.ThrowIfNull(type);

		OpenApiSchema schema = new() {
			Items = new OpenApiSchema { Type = JsonSchemaType.String },
			Type = JsonSchemaType.Array
		};

		ApplyToSchema("ApplyUniqueItems", schema, type);

		Assert.AreEqual(expected, schema.UniqueItems == true);
	}

	[TestMethod]
	internal void SteamIdentifierDescribesItemsOfCollection() {
		OpenApiSchema items = new() { Type = JsonSchemaType.Integer };

		OpenApiSchema schema = new() {
			Items = items,
			Type = JsonSchemaType.Array
		};

		new SwaggerSteamIdentifierAttribute { AccountType = EAccountType.Clan }.Apply(schema);

		Assert.IsNull(schema.Maximum);
		Assert.IsNull(schema.Minimum);
		Assert.AreEqual("103582795724488703", items.Maximum);
		Assert.AreEqual("103582791429521409", items.Minimum);
	}

	[DoNotParallelize]
	[TestMethod]
	internal void TypesOfDescribedPropertiesAreNotShared() {
		ApiDescription apiDescription = new();

		apiDescription.ParameterDescriptions.Add(new ApiParameterDescription { Type = typeof(TestRequest) });

		ServiceCollection services = new();

		services.AddOptions();
		services.AddSingleton<IApiDescriptionGroupCollectionProvider>(new TestApiDescriptionProvider(apiDescription));
		services.Configure<JsonOptions>(static options => options.JsonSerializerOptions.TypeInfoResolver = JsonUtilities.DefaultJsonSerializerOptions.TypeInfoResolver);

		using ServiceProvider serviceProvider = services.BuildServiceProvider();

		OpenApiSchemaReferenceIdProvider.Initialize(serviceProvider);

		JsonSerializerOptions jsonSerializerOptions = JsonUtilities.DefaultJsonSerializerOptions;

		Assert.IsNull(OpenApiSchemaReferenceIdProvider.CreateSchemaReferenceId(jsonSerializerOptions.GetTypeInfo<ETestDescribed>()));

		// Ignored properties are not a part of the schema, so they can't affect it
		Assert.IsNotNull(OpenApiSchemaReferenceIdProvider.CreateSchemaReferenceId(jsonSerializerOptions.GetTypeInfo<ETestIgnored>()));

		Assert.IsNull(OpenApiSchemaReferenceIdProvider.CreateSchemaReferenceId(jsonSerializerOptions.GetTypeInfo<ETestItem>()));
		Assert.IsNull(OpenApiSchemaReferenceIdProvider.CreateSchemaReferenceId(jsonSerializerOptions.GetTypeInfo<ETestRange>()));
		Assert.IsNotNull(OpenApiSchemaReferenceIdProvider.CreateSchemaReferenceId(jsonSerializerOptions.GetTypeInfo<ETestShared>()));
	}

	[TestMethod]
	internal void ValidValuesDescribeCollectionAndNotItsItems() => AssertDescribesCollectionAndNotItsItems(new SwaggerValidValuesAttribute { ValidIntValues = [3, 5] }, "x-valid-values", new JsonArray(3, 5));

	[TestMethod]
	internal void ValidValuesOfSingleValueAreAdditionalToItsLimits() {
		OpenApiSchema schema = new() {
			Maximum = "20",
			Minimum = "10",
			Type = JsonSchemaType.Integer
		};

		new SwaggerValidValuesAttribute { ValidIntValues = [0] }.Apply(schema);

		GetMethod(typeof(SchemaTransformer), "ApplyValidValuesOutsideLimits").Invoke(null, [schema]);

		Assert.IsNull(schema.Maximum);
		Assert.IsNull(schema.Minimum);
		Assert.IsNotNull(schema.AnyOf);
		Assert.HasCount(2, schema.AnyOf);
		Assert.AreEqual("20", schema.AnyOf[0].Maximum);
		Assert.AreEqual("10", schema.AnyOf[0].Minimum);
		Assert.IsTrue(JsonNode.DeepEquals(JsonValue.Create(0), schema.AnyOf[1].Enum?[0]));
	}

	private static void ApplyToSchema(string methodName, OpenApiSchema schema, Type type) {
		ArgumentException.ThrowIfNullOrEmpty(methodName);
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentNullException.ThrowIfNull(type);

		using ServiceProvider serviceProvider = new ServiceCollection().BuildServiceProvider();

		OpenApiSchemaTransformerContext context = new() {
			ApplicationServices = serviceProvider,
			DocumentName = DocumentKey,
			JsonPropertyInfo = null,
			JsonTypeInfo = JsonUtilities.DefaultJsonSerializerOptions.GetTypeInfo(type),
			ParameterDescription = null
		};

		GetMethod(typeof(SchemaTransformer), methodName).Invoke(null, [schema, context]);
	}

	private static void AssertDescribesCollectionAndNotItsItems(CustomSwaggerAttribute attribute, string extensionName, JsonNode expectedValue) {
		ArgumentNullException.ThrowIfNull(attribute);
		ArgumentException.ThrowIfNullOrEmpty(extensionName);
		ArgumentNullException.ThrowIfNull(expectedValue);

		OpenApiSchema items = new() { Type = JsonSchemaType.Integer };

		OpenApiSchema schema = new() {
			Items = items,
			Type = JsonSchemaType.Array
		};

		attribute.Apply(schema);

		Assert.IsNull(items.Extensions);

		JsonNodeExtension? extension = schema.Extensions?[extensionName] as JsonNodeExtension;

		Assert.IsTrue(JsonNode.DeepEquals(expectedValue, extension?.Node));
	}

	private static void AssertPropertiesAreDescribed(string name, IOpenApiSchema schema) {
		ArgumentException.ThrowIfNullOrEmpty(name);
		ArgumentNullException.ThrowIfNull(schema);

		foreach ((string propertyName, IOpenApiSchema property) in schema.Properties?.AsEnumerable() ?? []) {
			// Nullable references are described next to the reference
			Assert.IsTrue(!string.IsNullOrEmpty(property.Description) || (property.OneOf?.Any(static option => !string.IsNullOrEmpty(option.Description)) == true), $"{name}: {propertyName}");

			// Config properties are described on the wiki
			if (property is OpenApiSchema && propertyName is not nameof(BotRequest.BotConfig) and not nameof(ASFRequest.GlobalConfig)) {
				AssertPropertiesAreDescribed($"{name}/{propertyName}", property);
			}
		}
	}

	private static async Task<OpenApiDocument> GenerateDocument(CancellationToken cancellationToken, Type? controllerType = null) {
		WebApplicationBuilder builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ApplicationName = SharedInfo.AssemblyName });

		// The server is required for building the application, but we never start it
		builder.WebHost.UseKestrelCore();

		GetMethod(typeof(ArchiKestrel), "ConfigureServices").Invoke(null, [builder.Configuration, builder.Services]);

		if (controllerType != null) {
			builder.Services.AddControllers().ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new TestControllerProvider(controllerType)));
		}

		OpenApiDocument generatedDocument;

		WebApplication app = builder.Build();

		await using (app.ConfigureAwait(false)) {
			OpenApiSchemaReferenceIdProvider.Initialize(app.Services);

			generatedDocument = await app.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>(DocumentKey).GetOpenApiDocumentAsync(cancellationToken).ConfigureAwait(false);
		}

		// Verify what the clients receive, as the document in memory differs from it, e.g. in the way of storing empty default values
		string json = await generatedDocument.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_2, cancellationToken).ConfigureAwait(false);

		(OpenApiDocument? document, OpenApiDiagnostic? diagnostic) = OpenApiDocument.Parse(json, OpenApiConstants.Json);

		Assert.IsNotNull(diagnostic);
		Assert.IsEmpty(diagnostic.Errors);
		Assert.IsEmpty(diagnostic.Warnings);
		Assert.IsNotNull(document);

		return document;
	}

	private static IOpenApiSchema? GetResultValues(OpenApiDocument document, string path) {
		ArgumentNullException.ThrowIfNull(document);
		ArgumentException.ThrowIfNullOrEmpty(path);

		return document.Paths[path].Operations?[HttpMethod.Get].Responses?["200"].Content?[MediaTypeNames.Application.Json].Schema?.Properties?["Result"].AdditionalProperties;
	}

	private static bool HasExtension(IOpenApiReadOnlyExtensible schema, string extensionName) {
		ArgumentNullException.ThrowIfNull(schema);
		ArgumentException.ThrowIfNullOrEmpty(extensionName);

		return schema.Extensions?.ContainsKey(extensionName) == true;
	}

	private sealed class TestApiDescriptionProvider(ApiDescription apiDescription) : IApiDescriptionGroupCollectionProvider {
		public ApiDescriptionGroupCollection ApiDescriptionGroups { get; } = new([new ApiDescriptionGroup(null, [apiDescription])], 1);
	}

	[System.ComponentModel.Description(TestTagDescription)]
	[Route("Api/Test")]
	[Tags(TestTag)]
	private sealed class TestController : ArchiController {
		[HttpGet("NullableElements")]
		[ProducesResponseType<GenericResponse<ImmutableDictionary<string, JsonElement>>>((int) HttpStatusCode.OK)]
		[SwaggerNullableResultValues]
		[UsedImplicitly]
		public ActionResult<GenericResponse> NullableElementsGet() => Ok(new GenericResponse(true));

		[HttpGet("NullableStrings")]
		[ProducesResponseType<GenericResponse<ImmutableDictionary<string, string>>>((int) HttpStatusCode.OK)]
		[SwaggerNullableResultValues]
		[UsedImplicitly]
		public ActionResult<GenericResponse> NullableStringsGet() => Ok(new GenericResponse(true));

		[HttpGet("Parameters")]
		[UsedImplicitly]
		public ActionResult<GenericResponse> ParametersGet([FromQuery] [SwaggerSteamIdentifier] [SwaggerValidValues(ValidIntValues = [0])] ulong steamID, [FromQuery] [SwaggerValidValues(ValidIntValues = [(int) ETestDescribed.Value])] ETestDescribed described, [FromQuery] ETestDescribed plain, [FromQuery] [SwaggerItemsMinMax(MinimumUint = 1, MaximumUint = uint.MaxValue)] ImmutableList<uint> ids) => Ok(new GenericResponse(true));
	}

	private sealed class TestControllerProvider : IApplicationFeatureProvider<ControllerFeature> {
		private readonly Type ControllerType;

		internal TestControllerProvider(Type controllerType) {
			ArgumentNullException.ThrowIfNull(controllerType);

			ControllerType = controllerType;
		}

		public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature) => feature.Controllers.Add(ControllerType.GetTypeInfo());
	}

	[JsonDerivedType(typeof(TestPolymorphicDerived), nameof(TestPolymorphicDerived))]
	private class TestPolymorphicBase;

	private sealed class TestPolymorphicDerived : TestPolymorphicBase;

	private sealed class TestRequest {
		[SwaggerValidValues(ValidIntValues = [(int) ETestDescribed.Value])]
		[UsedImplicitly]
		public ETestDescribed Described { get; init; }

		[JsonIgnore]
		[Range(1, 1)]
		[UsedImplicitly]
		public ETestIgnored Ignored { get; init; }

		[SwaggerItemsMinMax(MinimumUint = 1, MaximumUint = 1)]
		[UsedImplicitly]
		public ImmutableHashSet<ETestItem> Items { get; init; } = [];

		[UsedImplicitly]
		public ETestDescribed Plain { get; init; }

		[Range(1, 1)]
		[UsedImplicitly]
		public ETestRange Range { get; init; }

		[Required]
		[UsedImplicitly]
		public ETestShared Shared { get; init; }
	}

	private sealed class TestSerializationConditions {
		[UsedImplicitly]
		public int Computed => IgnoredWhenNull?.Length ?? 0;

		[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
		[UsedImplicitly]
		public int ComputedIgnoredWhenDefault => Computed;

		[JsonIgnore(Condition = JsonIgnoreCondition.Never)]
		[UsedImplicitly]
		public int ComputedNeverIgnored => Computed;

		[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
		public required string? IgnoredWhenNull { get; init; }

		[JsonIgnore(Condition = JsonIgnoreCondition.Never)]
		public required string NeverIgnored { get; init; }
	}

	[SuppressMessage("ReSharper", "UnusedMember.Local")]
	private enum ETestDescribed : byte {
		None,
		Value
	}

	[SuppressMessage("ReSharper", "UnusedMember.Local")]
	private enum ETestIgnored : byte {
		None,
		Value
	}

	[SuppressMessage("ReSharper", "UnusedMember.Local")]
	private enum ETestItem : byte {
		None,
		Value
	}

	[SuppressMessage("ReSharper", "UnusedMember.Local")]
	private enum ETestRange : byte {
		None,
		Value
	}

	[SuppressMessage("ReSharper", "UnusedMember.Local")]
	private enum ETestShared : byte {
		None,
		Value
	}
}
#pragma warning restore CA1812
