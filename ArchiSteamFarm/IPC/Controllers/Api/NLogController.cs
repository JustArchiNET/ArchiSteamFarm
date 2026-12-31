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
using System.ComponentModel;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.Core;
using ArchiSteamFarm.Helpers.Json;
using ArchiSteamFarm.IPC.Responses;
using ArchiSteamFarm.Localization;
using ArchiSteamFarm.NLog;
using ArchiSteamFarm.NLog.Targets;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;

namespace ArchiSteamFarm.IPC.Controllers.Api;

[Description("Provides access to ASF log")]
[Route("Api/NLog")]
public sealed class NLogController : ArchiController {
	private static readonly ConcurrentDictionary<WebSocket, (SemaphoreSlim Semaphore, CancellationToken CancellationToken)> ActiveLogWebSockets = new();

	private readonly IHostApplicationLifetime ApplicationLifetime;

	public NLogController(IHostApplicationLifetime applicationLifetime) {
		ArgumentNullException.ThrowIfNull(applicationLifetime);

		ApplicationLifetime = applicationLifetime;
	}

	[EndpointDescription("This works on assumption that the log file is in fact generated, as user could disable it through custom configuration")]
	[EndpointSummary("Fetches ASF log file")]
	[HttpGet("File")]
	[ProducesResponseType<GenericResponse<LogResponse>>((int) HttpStatusCode.OK)]
	[ProducesResponseType<GenericResponse>((int) HttpStatusCode.BadRequest)]
	[ProducesResponseType<GenericResponse>((int) HttpStatusCode.ServiceUnavailable)]
	public async Task<ActionResult<GenericResponse>> FileGet([Description("Maximum amount of lines from the log file returned. The response naturally might have less amount than specified, if you've read whole file already")] int count = 100, [Description("Ending index, used for pagination. Omit it for the first request, then initialize to TotalLines returned, and on every following request subtract count that you've used in the previous request from it until you hit 0 or less, which means you've read whole file already")] int lastAt = 0, CancellationToken cancellationToken = default) {
		if (count <= 0) {
			return BadRequest(new GenericResponse(false, Strings.FormatErrorIsInvalid(nameof(count))));
		}

		if (lastAt < 0) {
			return BadRequest(new GenericResponse(false, Strings.FormatErrorIsInvalid(nameof(lastAt))));
		}

		string[]? lines = await Logging.ReadLogFileLines(cancellationToken).ConfigureAwait(false);

		if ((lines == null) || (lines.Length == 0)) {
			return BadRequest(new GenericResponse(false, Strings.FormatErrorIsEmpty(nameof(SharedInfo.LogFile))));
		}

		if ((lastAt == 0) || (lastAt > lines.Length)) {
			lastAt = lines.Length;
		}

		int startFrom = Math.Max(lastAt - count, 0);

		return Ok(new GenericResponse<LogResponse>(new LogResponse(lines.Length, lines[startFrom..lastAt])));
	}

	[EndpointDescription("This API endpoint requires a websocket connection")]
	[EndpointSummary("Fetches ASF log in realtime")]
	[ProducesResponseType((int) HttpStatusCode.SwitchingProtocols)]
	[ProducesResponseType((int) HttpStatusCode.OK)]
	[ProducesResponseType<GenericResponse>((int) HttpStatusCode.BadRequest)]
	public async Task<ActionResult> Get(CancellationToken cancellationToken = default) {
		if (HttpContext == null) {
			throw new InvalidOperationException(nameof(HttpContext));
		}

		if (!HttpContext.WebSockets.IsWebSocketRequest) {
			return BadRequest(new GenericResponse(false, Strings.FormatWarningFailedWithError($"{nameof(HttpContext.WebSockets.IsWebSocketRequest)}: {HttpContext.WebSockets.IsWebSocketRequest}")));
		}

		// From now on we can return only EmptyResult as the response stream is already being used by existing websocket connection

		try {
			using WebSocket webSocket = await HttpContext.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);

			SemaphoreSlim sendSemaphore = new(1, 1);

			using CancellationTokenSource cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, ApplicationLifetime.ApplicationStopping);

			if (!ActiveLogWebSockets.TryAdd(webSocket, (sendSemaphore, cancellationTokenSource.Token))) {
				sendSemaphore.Dispose();

				return new EmptyResult();
			}

			try {
				// Push initial history if available
				if (ArchiKestrel.HistoryTarget != null) {
					// ReSharper disable AccessToDisposedClosure - we're waiting for completion with Task.WhenAll(), we're not going to exit using block
					await Task.WhenAll(ArchiKestrel.HistoryTarget.ArchivedMessages.Select(archivedMessage => PostLoggedMessageUpdate(webSocket, archivedMessage, sendSemaphore, cancellationTokenSource.Token))).ConfigureAwait(false);

					// ReSharper restore AccessToDisposedClosure - we're waiting for completion with Task.WhenAll(), we're not going to exit using block
				}

				while ((webSocket.State == WebSocketState.Open) && !cancellationTokenSource.IsCancellationRequested) {
					WebSocketReceiveResult result = await webSocket.ReceiveAsync(Array.Empty<byte>(), cancellationTokenSource.Token).ConfigureAwait(false);

					if (result.MessageType != WebSocketMessageType.Close) {
						await webSocket.CloseAsync(WebSocketCloseStatus.InvalidMessageType, "You're not supposed to be sending any message but Close!", cancellationTokenSource.Token).ConfigureAwait(false);

						break;
					}

					await webSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", cancellationTokenSource.Token).ConfigureAwait(false);

					break;
				}
			} finally {
				if (ActiveLogWebSockets.TryRemove(webSocket, out (SemaphoreSlim Semaphore, CancellationToken CancellationToken) entry)) {
					await entry.Semaphore.WaitAsync(CancellationToken.None).ConfigureAwait(false); // Ensure that our semaphore is truly closed by now
					entry.Semaphore.Dispose();
				}
			}
		} catch (ConnectionAbortedException e) {
			ASF.ArchiLogger.LogGenericDebuggingException(e);
		} catch (OperationCanceledException e) {
			ASF.ArchiLogger.LogGenericDebuggingException(e);
		} catch (WebSocketException e) {
			ASF.ArchiLogger.LogGenericDebuggingException(e);
		}

		return new EmptyResult();
	}

	internal static async void OnNewHistoryEntry(object? sender, HistoryTarget.NewHistoryEntryArgs newHistoryEntryArgs) {
		ArgumentNullException.ThrowIfNull(newHistoryEntryArgs);

		if (ActiveLogWebSockets.IsEmpty) {
			return;
		}

		string json = new GenericResponse<string>(newHistoryEntryArgs.Message).ToJsonText();

		await Task.WhenAll(ActiveLogWebSockets.Where(static kv => (kv.Key.State == WebSocketState.Open) && !kv.Value.CancellationToken.IsCancellationRequested).Select(kv => PostLoggedJsonUpdate(kv.Key, json, kv.Value.Semaphore, kv.Value.CancellationToken))).ConfigureAwait(false);
	}

	private static async Task PostLoggedJsonUpdate(WebSocket webSocket, string json, SemaphoreSlim sendSemaphore, CancellationToken cancellationToken) {
		ArgumentNullException.ThrowIfNull(webSocket);
		ArgumentException.ThrowIfNullOrEmpty(json);
		ArgumentNullException.ThrowIfNull(sendSemaphore);

		if (cancellationToken.IsCancellationRequested || (webSocket.State != WebSocketState.Open)) {
			return;
		}

		try {
			await sendSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
		} catch (OperationCanceledException e) {
			ASF.ArchiLogger.LogGenericDebuggingException(e);

			return;
		}

		try {
#pragma warning disable CA1508 // False positive, webSocket state could change between our previous check and this one due to semaphore wait
			if (cancellationToken.IsCancellationRequested || (webSocket.State != WebSocketState.Open)) {
#pragma warning restore CA1508 // False positive, webSocket state could change between our previous check and this one due to semaphore wait
				return;
			}

			await webSocket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, cancellationToken).ConfigureAwait(false);
		} catch (ConnectionAbortedException e) {
			ASF.ArchiLogger.LogGenericDebuggingException(e);
		} catch (OperationCanceledException e) {
			ASF.ArchiLogger.LogGenericDebuggingException(e);
		} catch (WebSocketException e) {
			ASF.ArchiLogger.LogGenericDebuggingException(e);
		} finally {
			sendSemaphore.Release();
		}
	}

	private static async Task PostLoggedMessageUpdate(WebSocket webSocket, string loggedMessage, SemaphoreSlim sendSemaphore, CancellationToken cancellationToken) {
		ArgumentNullException.ThrowIfNull(webSocket);
		ArgumentException.ThrowIfNullOrEmpty(loggedMessage);
		ArgumentNullException.ThrowIfNull(sendSemaphore);

		if (cancellationToken.IsCancellationRequested || (webSocket.State != WebSocketState.Open)) {
			return;
		}

		string response = new GenericResponse<string>(loggedMessage).ToJsonText();

		await PostLoggedJsonUpdate(webSocket, response, sendSemaphore, cancellationToken).ConfigureAwait(false);
	}
}
