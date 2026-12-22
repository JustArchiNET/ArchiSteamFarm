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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.Core;
using ArchiSteamFarm.Helpers;
using ArchiSteamFarm.IPC.Responses;
using ArchiSteamFarm.Storage;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace ArchiSteamFarm.IPC.Integration;

[SuppressMessage("ReSharper", "ClassNeverInstantiated.Global")]
internal sealed class ApiAuthenticationMiddleware {
	internal const string HeadersField = "Authentication";

	private const byte FailedAuthorizationsCooldownInHours = 1;
	private const byte MaxFailedAuthorizationAttempts = 5;

	private static readonly ConcurrentDictionary<IPAddress, Task> AuthorizationTasks = new();
	private static readonly Timer ClearFailedAuthorizationsTimer = new(ClearFailedAuthorizations);
	private static readonly ConcurrentDictionary<IPAddress, byte> FailedAuthorizations = new();

	private readonly ForwardedHeadersOptions ForwardedHeadersOptions;
	private readonly RequestDelegate Next;

	public ApiAuthenticationMiddleware(RequestDelegate next, IOptions<ForwardedHeadersOptions> forwardedHeadersOptions) {
		ArgumentNullException.ThrowIfNull(next);
		ArgumentNullException.ThrowIfNull(forwardedHeadersOptions);

		Next = next;

		ForwardedHeadersOptions = forwardedHeadersOptions.Value ?? throw new InvalidOperationException(nameof(forwardedHeadersOptions));

		lock (FailedAuthorizations) {
			ClearFailedAuthorizationsTimer.Change(TimeSpan.FromHours(FailedAuthorizationsCooldownInHours), TimeSpan.FromHours(FailedAuthorizationsCooldownInHours));
		}
	}

	[UnconditionalSuppressMessage("AssemblyLoadTrimming", "IL2026:RequiresUnreferencedCode", Justification = "We don't care about trimmed assemblies, as we need it to work only with the known (used) ones")]
	[UsedImplicitly]
	public async Task InvokeAsync(HttpContext context, IOptions<JsonOptions> jsonOptions) {
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(jsonOptions);

		CancellationToken cancellationToken = context.RequestAborted;

		(HttpStatusCode statusCode, bool permanent) = await GetAuthenticationStatus(context, cancellationToken).ConfigureAwait(false);

		if (statusCode == HttpStatusCode.OK) {
			await Next(context).ConfigureAwait(false);

			return;
		}

		context.Response.StatusCode = (int) statusCode;

		StatusCodeResponse statusCodeResponse = new(statusCode, permanent);

		await context.Response.WriteAsJsonAsync(new GenericResponse<StatusCodeResponse>(false, statusCodeResponse), jsonOptions.Value.JsonSerializerOptions, cancellationToken).ConfigureAwait(false);
	}

	internal static void ClearFailedAuthorizations(object? state = null) => FailedAuthorizations.Clear();

	internal static IEnumerable<IPAddress> GetCurrentlyBannedIPs() => FailedAuthorizations.Where(static kv => kv.Value >= MaxFailedAuthorizationAttempts).Select(static kv => kv.Key);

	internal static bool UnbanIP(IPAddress ipAddress) {
		ArgumentNullException.ThrowIfNull(ipAddress);

		if (!FailedAuthorizations.TryGetValue(ipAddress, out byte attempts) || (attempts < MaxFailedAuthorizationAttempts)) {
			return false;
		}

		return FailedAuthorizations.TryRemove(ipAddress, out _);
	}

	private async Task<(HttpStatusCode StatusCode, bool Permanent)> GetAuthenticationStatus(HttpContext context, CancellationToken cancellationToken = default) {
		ArgumentNullException.ThrowIfNull(context);

		IPAddress? clientIP = context.Connection.RemoteIpAddress;

		if (clientIP == null) {
			throw new InvalidOperationException(nameof(clientIP));
		}

		if (FailedAuthorizations.TryGetValue(clientIP, out byte attempts) && (attempts >= MaxFailedAuthorizationAttempts)) {
			return (HttpStatusCode.Forbidden, false);
		}

		string? ipcPassword = ASF.GlobalConfig != null ? ASF.GlobalConfig.IPCPassword : GlobalConfig.DefaultIPCPassword;

		if (string.IsNullOrEmpty(ipcPassword)) {
			if (IPAddress.IsLoopback(clientIP)) {
				return (IsBrowserRequestAllowed(context, ipcPassword) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, true);
			}

			if (ForwardedHeadersOptions.KnownIPNetworks.Count == 0) {
				return (HttpStatusCode.Forbidden, true);
			}

			if (clientIP.IsIPv4MappedToIPv6) {
				IPAddress mappedClientIP = clientIP.MapToIPv4();

				if (ForwardedHeadersOptions.KnownIPNetworks.Any(network => network.Contains(mappedClientIP))) {
					return (IsBrowserRequestAllowed(context, ipcPassword) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, true);
				}
			}

			return (ForwardedHeadersOptions.KnownIPNetworks.Any(network => network.Contains(clientIP)) && IsBrowserRequestAllowed(context, ipcPassword) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, true);
		}

		if (!context.Request.Headers.TryGetValue(HeadersField, out StringValues passwords) && !context.Request.Query.TryGetValue("password", out passwords)) {
			return (HttpStatusCode.Unauthorized, true);
		}

		string? inputPassword = passwords.FirstOrDefault(static password => !string.IsNullOrEmpty(password));

		if (string.IsNullOrEmpty(inputPassword)) {
			return (HttpStatusCode.Unauthorized, true);
		}

		EHashingMethod ipcPasswordFormat = ASF.GlobalConfig != null ? ASF.GlobalConfig.IPCPasswordFormat : GlobalConfig.DefaultIPCPasswordFormat;

		bool authorized = ArchiCryptoHelper.VerifyHash(ipcPasswordFormat, inputPassword, ipcPassword);

		while (true) {
			if (AuthorizationTasks.TryGetValue(clientIP, out Task? task)) {
				await task.WaitAsync(cancellationToken).ConfigureAwait(false);

				continue;
			}

			TaskCompletionSource taskCompletionSource = new();

			if (!AuthorizationTasks.TryAdd(clientIP, taskCompletionSource.Task)) {
				continue;
			}

			try {
				attempts = FailedAuthorizations.GetValueOrDefault(clientIP);

				if (attempts >= MaxFailedAuthorizationAttempts) {
					return (HttpStatusCode.Forbidden, false);
				}

				if (!authorized) {
					FailedAuthorizations[clientIP] = ++attempts;
				}
			} finally {
				AuthorizationTasks.TryRemove(clientIP, out _);

				taskCompletionSource.SetResult();
			}

			return (authorized ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, true);
		}
	}

	private static bool IsBrowserRequestAllowed(HttpContext context, string? ipcPassword) {
		ArgumentNullException.ThrowIfNull(context);

		if (!string.IsNullOrEmpty(ipcPassword)) {
			return true;
		}

		StringValues fetchSites = context.Request.Headers["Sec-Fetch-Site"];
		string? fetchSite = null;

		if (fetchSites.Count > 0) {
			if (fetchSites.Count > 1) {
				return false;
			}

			fetchSite = fetchSites[0];

			if (string.IsNullOrEmpty(fetchSite) || (!fetchSite.Equals("cross-site", StringComparison.OrdinalIgnoreCase) && !fetchSite.Equals("same-origin", StringComparison.OrdinalIgnoreCase) && !fetchSite.Equals("same-site", StringComparison.OrdinalIgnoreCase) && !fetchSite.Equals("none", StringComparison.OrdinalIgnoreCase))) {
				return false;
			}

			if (fetchSite.Equals("cross-site", StringComparison.OrdinalIgnoreCase)) {
				return false;
			}
		}

		StringValues origins = context.Request.Headers.Origin;

		if (origins.Count == 0) {
			bool isWebSocketRequest = context.WebSockets.IsWebSocketRequest || context.Request.Headers.Upgrade.ToString().Equals("websocket", StringComparison.OrdinalIgnoreCase);

			return !isWebSocketRequest && IsLoopbackHost(context.Request.Host.Host) && ((fetchSite == null) || fetchSite.Equals("none", StringComparison.OrdinalIgnoreCase) || fetchSite.Equals("same-origin", StringComparison.OrdinalIgnoreCase));
		}

		if ((origins.Count != 1) || string.IsNullOrEmpty(origins[0])) {
			return false;
		}

		string origin = origins[0]!;

		if (origin.Equals("null", StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(origin, UriKind.Absolute, out Uri? originUri) || !string.IsNullOrEmpty(originUri.UserInfo) || (originUri.AbsolutePath != "/") || !string.IsNullOrEmpty(originUri.Query) || !string.IsNullOrEmpty(originUri.Fragment)) {
			return false;
		}

		if (!IsLoopbackHost(context.Request.Host.Host)) {
			return false;
		}

		string requestOrigin = $"{context.Request.Scheme}://{context.Request.Host.ToUriComponent()}";

		if (!Uri.TryCreate(requestOrigin, UriKind.Absolute, out Uri? requestOriginUri)) {
			return false;
		}

		return originUri.Scheme.Equals(requestOriginUri.Scheme, StringComparison.OrdinalIgnoreCase) && originUri.IdnHost.Equals(requestOriginUri.IdnHost, StringComparison.OrdinalIgnoreCase) && (originUri.Port == requestOriginUri.Port);
	}

	private static bool IsLoopbackHost(string host) {
		if (string.IsNullOrEmpty(host)) {
			return false;
		}

		if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) {
			return true;
		}

		return IPAddress.TryParse(host, out IPAddress? ipAddress) && IPAddress.IsLoopback(ipAddress.IsIPv4MappedToIPv6 ? ipAddress.MapToIPv4() : ipAddress);
	}
}
