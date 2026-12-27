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
using System.IO;
using System.Net;
using System.Threading.Tasks;
using ArchiSteamFarm.IPC.Integration;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using IPNetwork = System.Net.IPNetwork;

namespace ArchiSteamFarm.Tests;

#pragma warning disable CA1812 // False positive, the class is used during MSTest
[TestClass]
internal sealed class ApiAuthenticationMiddlewareTests : TestBase {
	[UsedImplicitly]
	public ApiAuthenticationMiddlewareTests(TestContext testContext) : base(testContext) => ArgumentNullException.ThrowIfNull(testContext);

	[TestMethod]
	internal async Task AllowsForwardedHostFromExplicitLoopbackNetwork() {
		bool nextCalled = false;

		ApiAuthenticationMiddleware middleware = new(
			_ => {
				nextCalled = true;

				return Task.CompletedTask;
			}, Options.Create(CreateForwardedHeadersOptions([new IPNetwork(IPAddress.Loopback, 32)]))
		);

		DefaultHttpContext context = CreateContext(null, "asf.example.com", "https");
		context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
		context.Features.Set(new ApiAuthenticationIngressRequest(new HostString("localhost:1242"), "http", IPAddress.Loopback));
		context.Request.Headers["Sec-Fetch-Site"] = "same-origin";
		context.Request.Headers["X-Forwarded-Host"] = "asf.example.com";
		context.Request.Headers["X-Forwarded-Proto"] = "https";
		context.Request.Method = HttpMethods.Get;

		await middleware.InvokeAsync(context, Options.Create(new JsonOptions())).ConfigureAwait(false);

		Assert.IsTrue(nextCalled);
	}

	[TestMethod]
	internal async Task AllowsForwardedHostFromExplicitlyTrustedProxy() {
		bool nextCalled = false;

		ApiAuthenticationMiddleware middleware = new(
			_ => {
				nextCalled = true;

				return Task.CompletedTask;
			}, Options.Create(CreateForwardedHeadersOptions([new IPNetwork(IPAddress.Parse("10.0.0.0"), 8)]))
		);

		DefaultHttpContext context = CreateContext(null, "asf.example.com", "https");
		context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
		context.Features.Set(new ApiAuthenticationIngressRequest(new HostString("localhost:1242"), "http", IPAddress.Parse("10.0.0.2")));
		context.Request.Headers["Sec-Fetch-Site"] = "same-origin";
		context.Request.Headers["X-Forwarded-Host"] = "asf.example.com";
		context.Request.Headers["X-Forwarded-Proto"] = "https";
		context.Request.Method = HttpMethods.Get;

		await middleware.InvokeAsync(context, Options.Create(new JsonOptions())).ConfigureAwait(false);

		Assert.IsTrue(nextCalled);
	}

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
	internal async Task AllowsPasswordlessRequestFromExplicitlyTrustedLoopback() {
		bool nextCalled = false;

		ApiAuthenticationMiddleware middleware = new(
			_ => {
				nextCalled = true;

				return Task.CompletedTask;
			}, Options.Create(CreateForwardedHeadersOptions([new IPNetwork(IPAddress.Loopback, 32)]))
		);

		DefaultHttpContext context = CreateContext("https://asf.example.com", "asf.example.com", "https");
		context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
		context.Features.Set(new ApiAuthenticationIngressRequest(new HostString("localhost:1242"), "http", IPAddress.Loopback));
		context.Request.Headers["X-Forwarded-Host"] = "asf.example.com";
		context.Request.Headers["X-Forwarded-Proto"] = "https";
		context.Request.Headers["Sec-Fetch-Site"] = "same-origin";
		context.Request.Method = HttpMethods.Post;

		await middleware.InvokeAsync(context, Options.Create(new JsonOptions())).ConfigureAwait(false);

		Assert.IsTrue(nextCalled);
	}

	[TestMethod]
	internal async Task AllowsPasswordlessRequestFromUnixProxy() {
		bool nextCalled = false;

		ApiAuthenticationMiddleware middleware = new(
			_ => {
				nextCalled = true;

				return Task.CompletedTask;
			}, Options.Create(CreateForwardedHeadersOptions(null))
		);

		DefaultHttpContext context = CreateContext("https://asf.example.com", "asf.example.com", "https");
		context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
		context.Features.Set(new ApiAuthenticationIngressRequest(new HostString("localhost:1242"), "http", null));
		context.Request.Headers["Sec-Fetch-Site"] = "same-origin";
		context.Request.Method = HttpMethods.Get;

		await middleware.InvokeAsync(context, Options.Create(new JsonOptions())).ConfigureAwait(false);

		Assert.IsTrue(nextCalled);
	}

	[TestMethod]
	internal async Task AllowsPasswordlessRequestFromUnixSocket() {
		bool nextCalled = false;

		ApiAuthenticationMiddleware middleware = new(
			_ => {
				nextCalled = true;

				return Task.CompletedTask;
			}, Options.Create(CreateForwardedHeadersOptions(null))
		);

		DefaultHttpContext context = CreateContext(null, "localhost:1242", "http");
		context.Connection.RemoteIpAddress = null;
		context.Features.Set(new ApiAuthenticationIngressRequest(new HostString("localhost:1242"), "http", null));
		context.Request.Method = HttpMethods.Get;

		await middleware.InvokeAsync(context, Options.Create(new JsonOptions())).ConfigureAwait(false);

		Assert.IsTrue(nextCalled);
	}

	[TestMethod]
	internal async Task AllowsPasswordlessRequestFromUnixSocketWithMatchingNonLoopbackOrigin() {
		bool nextCalled = false;

		ApiAuthenticationMiddleware middleware = new(
			_ => {
				nextCalled = true;

				return Task.CompletedTask;
			}, Options.Create(CreateForwardedHeadersOptions(null))
		);

		DefaultHttpContext context = CreateContext("http://evil.test:1242", "evil.test:1242", "http");
		context.Connection.RemoteIpAddress = null;
		context.Features.Set(new ApiAuthenticationIngressRequest(new HostString("evil.test:1242"), "http", null));
		context.Request.Headers["Sec-Fetch-Site"] = "same-origin";
		context.Request.Method = HttpMethods.Get;
		await middleware.InvokeAsync(context, Options.Create(new JsonOptions())).ConfigureAwait(false);

		Assert.IsTrue(nextCalled);
	}

	[TestMethod]
	internal async Task AllowsPasswordlessWebSocketFromUnixSocketWithMatchingNonLoopbackOrigin() {
		bool nextCalled = false;

		ApiAuthenticationMiddleware middleware = new(
			_ => {
				nextCalled = true;

				return Task.CompletedTask;
			}, Options.Create(CreateForwardedHeadersOptions(null))
		);

		DefaultHttpContext context = CreateContext("http://evil.test:1242", "evil.test:1242", "http");
		context.Connection.RemoteIpAddress = null;
		context.Features.Set(new ApiAuthenticationIngressRequest(new HostString("evil.test:1242"), "http", null));
		context.Request.Headers["Sec-Fetch-Site"] = "same-origin";
		context.Request.Headers.Upgrade = "websocket";
		await middleware.InvokeAsync(context, Options.Create(new JsonOptions())).ConfigureAwait(false);

		Assert.IsTrue(nextCalled);
	}

	[TestMethod]
	internal async Task AllowsSameOriginPasswordlessRequestFromLoopback() {
		bool nextCalled = false;

		ApiAuthenticationMiddleware middleware = new(
			_ => {
				nextCalled = true;

				return Task.CompletedTask;
			}, Options.Create(CreateForwardedHeadersOptions(null))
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
	internal void BanIdentityIgnoresUntrustedForwardedAddress() {
		IPAddress ingressIP = IPAddress.Loopback;
		IPAddress forwardedIP = IPAddress.Parse("192.0.2.10");

		IPAddress result = InvokeMethod<IPAddress>(GetMethod(typeof(ApiAuthenticationMiddleware), "GetAuthorizationIP"), null, forwardedIP, ingressIP, false);

		Assert.AreEqual(ingressIP, result);
	}

	[TestMethod]
	internal void BanIdentityUsesForwardedAddressForTrustedUnixProxy() {
		IPAddress forwardedIP = IPAddress.Parse("192.0.2.10");

		IPAddress result = InvokeMethod<IPAddress>(GetMethod(typeof(ApiAuthenticationMiddleware), "GetAuthorizationIP"), null, forwardedIP, null, true);

		Assert.AreEqual(forwardedIP, result);
	}

	[TestMethod]
	internal void BanIdentityUsesForwardedAddressFromExplicitLoopbackProxy() {
		IPAddress ingressIP = IPAddress.Loopback;
		IPAddress forwardedIP = IPAddress.Parse("192.0.2.10");

		IPAddress result = InvokeMethod<IPAddress>(GetMethod(typeof(ApiAuthenticationMiddleware), "GetAuthorizationIP"), null, forwardedIP, ingressIP, true);

		Assert.AreEqual(forwardedIP, result);
	}

	[TestMethod]
	internal void BanIdentityUsesForwardedAddressFromExplicitProxy() {
		IPAddress ingressIP = IPAddress.Parse("10.0.0.2");
		IPAddress forwardedIP = IPAddress.Parse("192.0.2.10");

		IPAddress result = InvokeMethod<IPAddress>(GetMethod(typeof(ApiAuthenticationMiddleware), "GetAuthorizationIP"), null, forwardedIP, ingressIP, true);

		Assert.AreEqual(forwardedIP, result);
	}

	[TestMethod]
	internal void BanIdentityUsesLoopbackForUnixSocket() {
		IPAddress result = InvokeMethod<IPAddress>(GetMethod(typeof(ApiAuthenticationMiddleware), "GetAuthorizationIP"), null, null, null, false);

		Assert.AreEqual(IPAddress.Loopback, result);
	}

	[TestMethod]
	internal async Task ForwardedHeadersProcessUnixSocketWithExplicitLoopbackTrust() {
		ForwardedHeadersOptions options = CreateForwardedHeadersOptions([new IPNetwork(IPAddress.Loopback, 32)]);
		ForwardedHeadersMiddleware middleware = new(static _ => Task.CompletedTask, NullLoggerFactory.Instance, Options.Create(options));
		DefaultHttpContext context = CreateContext(null, "localhost:1242", "http");
		context.Connection.RemoteIpAddress = null;
		context.Request.Headers["X-Forwarded-For"] = "192.0.2.10";
		context.Request.Headers["X-Forwarded-Host"] = "asf.example.com";
		context.Request.Headers["X-Forwarded-Proto"] = "https";

		await middleware.Invoke(context).ConfigureAwait(false);

		Assert.AreEqual(IPAddress.Parse("192.0.2.10"), context.Connection.RemoteIpAddress);
		Assert.AreEqual("asf.example.com", context.Request.Host.Host);
		Assert.AreEqual("https", context.Request.Scheme);
	}

	[TestMethod]
	internal async Task ForwardedHeadersProcessUnixSocketWithoutExplicitTrust() {
		ForwardedHeadersOptions options = CreateForwardedHeadersOptions(null);
		ForwardedHeadersMiddleware middleware = new(static _ => Task.CompletedTask, NullLoggerFactory.Instance, Options.Create(options));
		DefaultHttpContext context = CreateContext(null, "localhost:1242", "http");
		context.Connection.RemoteIpAddress = null;
		context.Request.Headers["X-Forwarded-For"] = "192.0.2.10";
		context.Request.Headers["X-Forwarded-Host"] = "asf.example.com";
		context.Request.Headers["X-Forwarded-Proto"] = "https";

		await middleware.Invoke(context).ConfigureAwait(false);

		Assert.AreEqual(IPAddress.Parse("192.0.2.10"), context.Connection.RemoteIpAddress);
		Assert.AreEqual("asf.example.com", context.Request.Host.Host);
		Assert.AreEqual("https", context.Request.Scheme);
	}

	[TestMethod]
	internal async Task RejectsCrossSiteStateChangingRequestBeforeDispatch() {
		bool nextCalled = false;

		ApiAuthenticationMiddleware middleware = new(
			_ => {
				nextCalled = true;

				return Task.CompletedTask;
			}, Options.Create(CreateForwardedHeadersOptions(null))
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
	internal async Task RejectsForwardedHostFromDefaultLoopbackTrust() => await RejectsForwardedHostFromLoopbackTrust(null).ConfigureAwait(false);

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

	private static ForwardedHeadersOptions CreateForwardedHeadersOptions(IEnumerable<IPNetwork>? knownNetworks) {
		ForwardedHeadersOptions result = new() {
			ForwardedHeaders = ForwardedHeaders.All
		};

		result.KnownIPNetworks.Clear();
		result.KnownProxies.Clear();

		if (knownNetworks != null) {
			foreach (IPNetwork knownNetwork in knownNetworks) {
				result.KnownIPNetworks.Add(knownNetwork);
			}
		}

		return result;
	}

	private static bool IsBrowserRequestAllowed(HttpContext context, string? ipcPassword) {
		ArgumentNullException.ThrowIfNull(context);

		ApiAuthenticationIngressRequest ingressRequest = new(context.Request.Host, context.Request.Scheme, context.Connection.RemoteIpAddress);

		return InvokeMethod<bool>(GetMethod(typeof(ApiAuthenticationMiddleware), "IsBrowserRequestAllowed"), null, context, ingressRequest, ipcPassword, false);
	}

	private static async Task RejectsForwardedHostFromLoopbackTrust(IEnumerable<IPNetwork>? knownNetworks) {
		bool nextCalled = false;

		ApiAuthenticationMiddleware middleware = new(
			_ => {
				nextCalled = true;

				return Task.CompletedTask;
			}, Options.Create(CreateForwardedHeadersOptions(knownNetworks))
		);

		DefaultHttpContext context = CreateContext(null, "localhost:1242", "http");
		context.Connection.RemoteIpAddress = IPAddress.Loopback;
		context.Features.Set(new ApiAuthenticationIngressRequest(new HostString("evil.test:1242"), "http", IPAddress.Loopback));
		context.Request.Headers["Sec-Fetch-Site"] = "same-origin";
		context.Request.Headers["X-Forwarded-Host"] = "localhost:1242";
		context.Request.Method = HttpMethods.Get;
		context.Response.Body = new MemoryStream();

		await middleware.InvokeAsync(context, Options.Create(new JsonOptions())).ConfigureAwait(false);

		Assert.AreEqual((int) HttpStatusCode.Forbidden, context.Response.StatusCode);
		Assert.IsFalse(nextCalled);
	}
}
#pragma warning restore CA1812 // False positive, the class is used during MSTest
