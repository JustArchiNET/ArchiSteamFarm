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
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Mime;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.IPC.Integration;
using ArchiSteamFarm.IPC.Responses;
using ArchiSteamFarm.Storage;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ArchiSteamFarm.IPC.OpenApi;

[UsedImplicitly]
internal sealed class DocumentTransformer : IOpenApiDocumentTransformer {
	// Supports markdown
	private const string Description = $"""
		Interface for controlling {SharedInfo.AssemblyName} and its bots from other tools. Check [wiki]({SharedInfo.ProjectURL}/wiki/IPC) for more info.

		Endpoints under `/Api` usually respond with the same structure, where `{nameof(GenericResponse.Success)}` specifies whether the request has succeeded, `{nameof(GenericResponse.Message)}` explains what happened, and `{nameof(GenericResponse<>.Result)}` includes the data, if there is any.

		Steam identifiers are bigger than the numbers which javascript can represent without losing precision. That's why some of the properties have a helper one prefixed with `{SharedInfo.UlongCompatibilityStringPrefix}`, with the same value written as a string.

		Properties of the configs are explained on the [wiki]({SharedInfo.ProjectURL}/wiki/Configuration).
		""";

	public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken) {
		ArgumentNullException.ThrowIfNull(document);
		ArgumentNullException.ThrowIfNull(context);

		document.Info.Description = Description;
		document.Info.Title = $"{SharedInfo.AssemblyName} API";
		document.Info.Version = SharedInfo.Version.ToString();

		document.Info.Contact ??= new OpenApiContact();
		document.Info.Contact.Name = SharedInfo.GithubRepo;
		document.Info.Contact.Url = new Uri(SharedInfo.ProjectURL);

		document.Info.License ??= new OpenApiLicense();
		document.Info.License.Name = SharedInfo.LicenseName;
		document.Info.License.Url = new Uri(SharedInfo.LicenseURL);

		document.Components ??= new OpenApiComponents();
		document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>(1, StringComparer.Ordinal);

		document.Components.SecuritySchemes.Add(
			nameof(GlobalConfig.IPCPassword), new OpenApiSecurityScheme {
				Description = $"{nameof(GlobalConfig.IPCPassword)} authentication using request headers. Check {SharedInfo.ProjectURL}/wiki/IPC#authentication for more info.",
				In = ParameterLocation.Header,
				Name = ApiAuthenticationMiddleware.HeadersField,
				Type = SecuritySchemeType.ApiKey
			}
		);

		// Add limited info support for our NLog endpoint
		ApiDescription? nlogEndpont = context.DescriptionGroups.SelectMany(static group => group.Items).FirstOrDefault(static endpoint => (endpoint.HttpMethod == null) && (endpoint.RelativePath == "Api/NLog"));

		if (nlogEndpont != null) {
			OpenApiOperation operation = new() {
				Description = nlogEndpont.ActionDescriptor.EndpointMetadata.OfType<EndpointDescriptionAttribute>().FirstOrDefault()?.Description,

				Responses = new OpenApiResponses {
					{
						StatusCodes.Status101SwitchingProtocols.ToString(CultureInfo.InvariantCulture),

						new OpenApiResponse {
							Description = nameof(HttpStatusCode.SwitchingProtocols)
						}
					},
					{
						StatusCodes.Status200OK.ToString(CultureInfo.InvariantCulture),

						new OpenApiResponse {
							Description = nameof(HttpStatusCode.OK)
						}
					},
					{
						StatusCodes.Status400BadRequest.ToString(CultureInfo.InvariantCulture),
						CreateResponse(document, nameof(HttpStatusCode.BadRequest), nameof(GenericResponse))
					},
					{
						StatusCodes.Status401Unauthorized.ToString(CultureInfo.InvariantCulture),
						CreateResponse(document, nameof(HttpStatusCode.Unauthorized), $"{nameof(GenericResponse)}Of{nameof(StatusCodeResponse)}")
					},
					{
						StatusCodes.Status403Forbidden.ToString(CultureInfo.InvariantCulture),
						CreateResponse(document, nameof(HttpStatusCode.Forbidden), $"{nameof(GenericResponse)}Of{nameof(StatusCodeResponse)}")
					}
				},

				Security = new List<OpenApiSecurityRequirement>(1) {
					new() {
						{
							new OpenApiSecuritySchemeReference(nameof(GlobalConfig.IPCPassword), document),
							[]
						}
					}
				},

				Summary = nlogEndpont.ActionDescriptor.EndpointMetadata.OfType<EndpointSummaryAttribute>().FirstOrDefault()?.Summary,

				Tags = new HashSet<OpenApiTagReference>(1) { new("NLog", document) }
			};

			document.Paths.Add(
				$"/{nlogEndpont.RelativePath}", new OpenApiPathItem {
					Operations = new Dictionary<HttpMethod, OpenApiOperation>(2) {
						// HTTP/2 use CONNECT for that endpoint
						{ HttpMethod.Connect, operation },

						// But HTTP/1.1 use GET with upgrade, so this is also valid
						{ HttpMethod.Get, operation }
					}
				}
			);
		}

		ApplyTagDescriptions(document, context);

		return Task.CompletedTask;
	}

	private static void ApplyTagDescriptions(OpenApiDocument document, OpenApiDocumentTransformerContext context) {
		ArgumentNullException.ThrowIfNull(document);
		ArgumentNullException.ThrowIfNull(context);

		if (document.Tags == null) {
			return;
		}

		// Endpoints are grouped by the tag of their controller, so its description is also the one of the tag
		foreach (ControllerActionDescriptor actionDescriptor in context.DescriptionGroups.SelectMany(static group => group.Items).Select(static endpoint => endpoint.ActionDescriptor).OfType<ControllerActionDescriptor>()) {
			if (actionDescriptor.ControllerTypeInfo.GetCustomAttribute<DescriptionAttribute>()?.Description is not { Length: > 0 } description) {
				continue;
			}

			IReadOnlyList<string> tagNames = actionDescriptor.ControllerTypeInfo.GetCustomAttribute<TagsAttribute>()?.Tags ?? [actionDescriptor.ControllerName];

			foreach (OpenApiTag tag in document.Tags.Where(tag => (tag.Name != null) && tagNames.Contains(tag.Name, StringComparer.Ordinal))) {
				tag.Description ??= description;
			}
		}
	}

	private static OpenApiResponse CreateResponse(OpenApiDocument document, string description, string schemaReferenceId) {
		ArgumentNullException.ThrowIfNull(document);
		ArgumentException.ThrowIfNullOrEmpty(description);
		ArgumentException.ThrowIfNullOrEmpty(schemaReferenceId);

		return new OpenApiResponse {
			Content = new Dictionary<string, IOpenApiMediaType>(1, StringComparer.Ordinal) {
				{ MediaTypeNames.Application.Json, new OpenApiMediaType { Schema = new OpenApiSchemaReference(schemaReferenceId, document) } }
			},

			Description = description
		};
	}
}
