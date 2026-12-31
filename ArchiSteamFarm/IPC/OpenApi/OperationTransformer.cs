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
using System.Globalization;
using System.Linq;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.IPC.Controllers.Api;
using ArchiSteamFarm.IPC.Integration;
using ArchiSteamFarm.IPC.Responses;
using ArchiSteamFarm.Storage;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ArchiSteamFarm.IPC.OpenApi;

[UsedImplicitly]
internal sealed class OperationTransformer : IOpenApiOperationTransformer {
	public async Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken) {
		ArgumentNullException.ThrowIfNull(operation);
		ArgumentNullException.ThrowIfNull(context);

		ApplyEmptyResponses(operation);
		ApplyNullableResultValues(operation, context);
		ApplySecurityRequirement(operation, context);

		await ApplyInvalidRequestResponse(operation, context, cancellationToken).ConfigureAwait(false);
	}

	private static void ApplyEmptyResponses(OpenApiOperation operation) {
		ArgumentNullException.ThrowIfNull(operation);

		// Unhandled exceptions and redirects result in a response without a body, but [Produces] of the controller adds a content type to it regardless
		// Successful responses are skipped, as those without a type might still have a body, which the action simply didn't describe
		foreach ((string statusCode, IOpenApiResponse response) in operation.Responses?.AsEnumerable() ?? []) {
			if (!statusCode.StartsWith('2', StringComparison.Ordinal) && response is OpenApiResponse emptyResponse && (emptyResponse.Content?.Values.All(static mediaType => mediaType.Schema == null) == true)) {
				emptyResponse.Content = null;
			}
		}
	}

	private static async Task ApplyInvalidRequestResponse(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken) {
		ArgumentNullException.ThrowIfNull(operation);
		ArgumentNullException.ThrowIfNull(context);

		// Requests with malformed body or parameters are rejected by ASP.NET Core before they reach our actions, with a different response than ours
		// We can't use attributes for this, as those declared on the actions replace those of the controller for the same status code
		if (context.Description.ActionDescriptor is not ControllerActionDescriptor actionDescriptor || !actionDescriptor.ControllerTypeInfo.IsAssignableTo(typeof(ArchiController)) || !context.Description.ParameterDescriptions.Any(CanBeInvalid)) {
			return;
		}

		if ((context.Document == null) || operation.Responses?.GetValueOrDefault(StatusCodes.Status400BadRequest.ToString(CultureInfo.InvariantCulture)) is not OpenApiResponse response) {
			return;
		}

		OpenApiSchema schema = await context.GetOrCreateSchemaAsync(typeof(ValidationProblemDetails), null, cancellationToken).ConfigureAwait(false);

		context.Document.AddComponent(nameof(ValidationProblemDetails), schema);

		response.Content ??= new Dictionary<string, IOpenApiMediaType>(1, StringComparer.Ordinal);

		response.Content[MediaTypeNames.Application.ProblemJson] = new OpenApiMediaType {
			Schema = new OpenApiSchemaReference(nameof(ValidationProblemDetails), context.Document)
		};
	}

	private static void ApplyNullableResultValues(OpenApiOperation operation, OpenApiOperationTransformerContext context) {
		ArgumentNullException.ThrowIfNull(operation);
		ArgumentNullException.ThrowIfNull(context);

		if (context.Description.ActionDescriptor.EndpointMetadata.OfType<SwaggerNullableResultValuesAttribute>().FirstOrDefault() is not { } attribute) {
			return;
		}

		IOpenApiSchema? dictionary = null;

		if ((operation.Responses?.GetValueOrDefault(StatusCodes.Status200OK.ToString(CultureInfo.InvariantCulture))?.Content?.TryGetValue(MediaTypeNames.Application.Json, out IOpenApiMediaType? mediaType) == true) && (mediaType.Schema?.Properties?.TryGetValue(nameof(GenericResponse<>.Result), out IOpenApiSchema? result) == true)) {
			dictionary = result;
		}

		for (byte depth = 1; depth < attribute.Depth; depth++) {
			dictionary = dictionary?.AdditionalProperties;
		}

		if (dictionary is not OpenApiSchema schema || (schema.Type?.HasFlag(JsonSchemaType.Object) != true) || (schema.Properties?.Count > 0)) {
			throw new InvalidOperationException($"{nameof(SwaggerNullableResultValuesAttribute)}: {context.Description.ActionDescriptor.DisplayName}");
		}

		switch (schema.AdditionalProperties) {
			case null:
			case OpenApiSchema { Type: null }:
				// Values without any type accept everything, including null
				break;
			case OpenApiSchema values:
				values.Type |= JsonSchemaType.Null;

				break;
			default:
				// Component can't be modified, as it's shared with everything else that uses it
				schema.AdditionalProperties = new OpenApiSchema {
					OneOf = [
						new OpenApiSchema { Type = JsonSchemaType.Null },
						schema.AdditionalProperties
					]
				};

				break;
		}
	}

	private static void ApplySecurityRequirement(OpenApiOperation operation, OpenApiOperationTransformerContext context) {
		ArgumentNullException.ThrowIfNull(operation);
		ArgumentNullException.ThrowIfNull(context);

		if (context.Description.RelativePath?.StartsWith("Api", StringComparison.OrdinalIgnoreCase) != true) {
			return;
		}

		operation.Security ??= new List<OpenApiSecurityRequirement>(1);

		operation.Security.Add(
			new OpenApiSecurityRequirement {
				{
					new OpenApiSecuritySchemeReference(nameof(GlobalConfig.IPCPassword), context.Document),
					[]
				}
			}
		);
	}

	private static bool CanBeInvalid(ApiParameterDescription parameter) {
		ArgumentNullException.ThrowIfNull(parameter);

		// Only optional strings accept everything, required ones are rejected when blank, even in the path
		return parameter.IsRequired || (parameter.Type != typeof(string));
	}
}
