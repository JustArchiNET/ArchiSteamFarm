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
using System.Globalization;
using System.Linq;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.IPC.Controllers.Api;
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

		ApplyInternalServerErrorResponse(operation);
		ApplySecurityRequirement(operation, context);

		await ApplyInvalidRequestResponse(operation, context, cancellationToken).ConfigureAwait(false);
	}

	private static void ApplyInternalServerErrorResponse(OpenApiOperation operation) {
		ArgumentNullException.ThrowIfNull(operation);

		// Unhandled exceptions result in a response without a body, but [Produces] of the controller adds a content type to it regardless
		if (operation.Responses?.GetValueOrDefault(StatusCodes.Status500InternalServerError.ToString(CultureInfo.InvariantCulture)) is OpenApiResponse response && (response.Content?.Values.All(static mediaType => mediaType.Schema == null) == true)) {
			response.Content = null;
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
