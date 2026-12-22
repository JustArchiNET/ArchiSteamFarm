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
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using ArchiSteamFarm.IPC.Integration;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchiSteamFarm.Tests;

#pragma warning disable CA1812 // False positive, the class is used during MSTest
[TestClass]
internal sealed class ApiAuthenticationMiddlewareTests : TestBase {
	[UsedImplicitly]
	public ApiAuthenticationMiddlewareTests(TestContext testContext) : base(testContext) => ArgumentNullException.ThrowIfNull(testContext);

	[DataRow(null, true)]
	[DataRow("none", true)]
	[DataRow("same-origin", true)]
	[DataRow("same-site", false)]
	[DataRow("cross-site", false)]
	[TestMethod]
	internal void AllowsHeaderlessNativeRequests(string? fetchSite, bool expected) {
		DefaultHttpContext context = CreateContext(null, "localhost:1242", "http");
		context.Request.Method = HttpMethods.Post;

		if (!string.IsNullOrEmpty(fetchSite)) {
			context.Request.Headers["Sec-Fetch-Site"] = fetchSite;
		}

		Assert.AreEqual(expected, IsBrowserRequestAllowed(context, null));
	}

	[TestMethod]
	internal void AllowsPasswordProtectedCrossOriginUserscripts() {
		DefaultHttpContext context = CreateContext("https://example.com", "localhost:1242", "http");
		context.Request.Headers["Sec-Fetch-Site"] = "cross-site";
		context.Request.Headers.Upgrade = "websocket";

		Assert.IsTrue(IsBrowserRequestAllowed(context, "password"));
	}

	[TestMethod]
	internal async Task AllowsSameOriginStateChangingRequest() {
		bool nextCalled = false;

		ApiAuthenticationMiddleware middleware = new(
			_ => {
				nextCalled = true;

				return Task.CompletedTask;
			}, Options.Create(new ForwardedHeadersOptions())
		);

		DefaultHttpContext context = CreateContext("http://localhost:1242", "localhost:1242", "http");
		context.Connection.RemoteIpAddress = IPAddress.Loopback;
		context.Request.Headers["Sec-Fetch-Site"] = "same-origin";
		context.Request.Method = HttpMethods.Post;

		await middleware.InvokeAsync(context, Options.Create(new JsonOptions())).ConfigureAwait(false);

		Assert.IsTrue(nextCalled);
	}

	[TestMethod]
	internal void AllowsWebSocketWithMatchingOrigin() {
		DefaultHttpContext context = CreateContext("http://localhost:1242", "localhost:1242", "http");
		context.Request.Headers.Upgrade = "websocket";

		Assert.IsTrue(IsBrowserRequestAllowed(context, null));
	}

	[TestMethod]
	internal async Task RejectsCrossSiteStateChangingRequestBeforeDispatch() {
		bool nextCalled = false;

		ApiAuthenticationMiddleware middleware = new(
			_ => {
				nextCalled = true;

				return Task.CompletedTask;
			}, Options.Create(new ForwardedHeadersOptions())
		);

		DefaultHttpContext context = CreateContext("https://example.com", "localhost:1242", "http");
		context.Connection.RemoteIpAddress = IPAddress.Loopback;
		context.Request.Headers["Sec-Fetch-Site"] = "cross-site";
		context.Request.Method = HttpMethods.Post;
		context.Response.Body = new MemoryStream();

		await middleware.InvokeAsync(context, Options.Create(new JsonOptions())).ConfigureAwait(false);

		Assert.AreEqual((int) HttpStatusCode.Forbidden, context.Response.StatusCode);
		Assert.IsFalse(nextCalled);
	}

	[TestMethod]
	internal void RejectsHeaderlessRequestWithNonLoopbackHost() {
		DefaultHttpContext context = CreateContext(null, "example.com", "http");
		context.Request.Headers["Sec-Fetch-Site"] = "same-origin";
		context.Request.Method = HttpMethods.Get;

		Assert.IsFalse(IsBrowserRequestAllowed(context, null));
	}

	[TestMethod]
	internal void RejectsOriginWithoutHost() {
		DefaultHttpContext context = CreateContext("http://localhost:1242", "localhost:1242", "http");
		context.Request.Host = new HostString();

		Assert.IsFalse(IsBrowserRequestAllowed(context, null));
	}

	[TestMethod]
	internal void RejectsWebSocketWithoutOrigin() {
		DefaultHttpContext context = CreateContext(null, "localhost:1242", "http");
		context.Request.Headers.Upgrade = "websocket";

		Assert.IsFalse(IsBrowserRequestAllowed(context, null));
	}

	[DataRow("http://localhost:1242", "localhost:1242", "http", true)]
	[DataRow("http://127.0.0.1:1242", "127.0.0.1:1242", "http", true)]
	[DataRow("http://[::1]:1242", "[::1]:1242", "http", true)]
	[DataRow("https://localhost:1242", "localhost:1242", "https", true)]
	[DataRow("http://localhost:1241", "localhost:1242", "http", false)]
	[DataRow("https://localhost:1242", "localhost:1242", "http", false)]
	[DataRow("http://127.0.0.1:1242", "localhost:1242", "http", false)]
	[DataRow("https://example.com", "example.com", "https", false)]
	[DataRow("null", "localhost:1242", "http", false)]
	[DataRow("not-an-origin", "localhost:1242", "http", false)]
	[TestMethod]
	internal void ValidatesBrowserOrigin(string origin, string host, string scheme, bool expected) {
		ArgumentException.ThrowIfNullOrEmpty(origin);
		ArgumentException.ThrowIfNullOrEmpty(host);
		ArgumentException.ThrowIfNullOrEmpty(scheme);

		DefaultHttpContext context = CreateContext(origin, host, scheme);

		Assert.AreEqual(expected, IsBrowserRequestAllowed(context, null));
	}

	[DataRow("cross-site", false)]
	[DataRow("same-origin", true)]
	[DataRow("same-site", true)]
	[DataRow("none", true)]
	[TestMethod]
	internal void ValidatesFetchMetadata(string fetchSite, bool expected) {
		ArgumentException.ThrowIfNullOrEmpty(fetchSite);

		DefaultHttpContext context = CreateContext("http://localhost:1242", "localhost:1242", "http");
		context.Request.Headers["Sec-Fetch-Site"] = fetchSite;

		Assert.AreEqual(expected, IsBrowserRequestAllowed(context, null));
	}

	private static DefaultHttpContext CreateContext(string? origin, string host, string scheme) {
		ArgumentException.ThrowIfNullOrEmpty(host);
		ArgumentException.ThrowIfNullOrEmpty(scheme);

		DefaultHttpContext context = new() {
			Request = {
				Host = new HostString(host),
				Scheme = scheme
			}
		};

		if (!string.IsNullOrEmpty(origin)) {
			context.Request.Headers.Origin = origin;
		}

		return context;
	}

	private static bool IsBrowserRequestAllowed(HttpContext context, string? ipcPassword) {
		ArgumentNullException.ThrowIfNull(context);

		MethodInfo? method = typeof(ApiAuthenticationMiddleware).GetMethod("IsBrowserRequestAllowed", BindingFlags.Static | BindingFlags.NonPublic, [typeof(HttpContext), typeof(string)]);

		if (method == null) {
			throw new InvalidOperationException(nameof(method));
		}

		return method.Invoke(null, [context, ipcPassword]) is bool result ? result : throw new InvalidOperationException(nameof(result));
	}
}
#pragma warning restore CA1812 // False positive, the class is used during MSTest
