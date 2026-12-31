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
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.Core;
using ArchiSteamFarm.Helpers.Json;
using ArchiSteamFarm.NLog;
using ArchiSteamFarm.Web;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchiSteamFarm.Tests;

internal abstract class TestBase {
	private const string ManualCategory = "Manual";

	protected CancellationToken CancellationToken => TestContext.CancellationToken;

	private readonly TestContext TestContext;

	internal TestBase(TestContext testContext) {
		ArgumentNullException.ThrowIfNull(testContext);

		TestContext = testContext;
	}

	protected static MethodInfo GetMethod(Type type, string name) {
		ArgumentNullException.ThrowIfNull(type);
		ArgumentException.ThrowIfNullOrEmpty(name);

		return type.GetMethod(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) ?? throw new InvalidOperationException(name);
	}

	protected static PropertyInfo GetProperty(object target, string name) {
		ArgumentNullException.ThrowIfNull(target);

		return GetProperty(target.GetType(), name);
	}

	protected static T InvokeConstructor<T>(params object?[] arguments) {
		ArgumentNullException.ThrowIfNull(arguments);

		ConstructorInfo constructor = typeof(T).GetConstructor(
			BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
			[.. arguments.Select(static argument => argument?.GetType() ?? throw new InvalidOperationException(nameof(argument)))]
		) ?? throw new InvalidOperationException(typeof(T).FullName);

		return constructor.Invoke(arguments) is T result ? result : throw new InvalidOperationException(constructor.DeclaringType?.FullName);
	}

	protected static T InvokeMethod<T>(MethodInfo method, object? target, params object?[] arguments) {
		ArgumentNullException.ThrowIfNull(method);
		ArgumentNullException.ThrowIfNull(arguments);

		return method.Invoke(target, arguments) is T result ? result : throw new InvalidOperationException(method.Name);
	}

	protected void Print<T>(T obj) => TestContext.WriteLine(obj?.ToJsonText(true) ?? "null");

	protected static void SetProperty(object target, string name, object value) {
		ArgumentNullException.ThrowIfNull(target);
		ArgumentException.ThrowIfNullOrEmpty(name);
		ArgumentNullException.ThrowIfNull(value);

		GetProperty(target, name).SetValue(target, value);
	}

	protected async Task<T> WithWebBrowser<T>(Func<CancellationToken, Task<T>> action) {
		ArgumentNullException.ThrowIfNull(action);

		// Tests that depend on third-party services can't be a part of the automated runs
		string testName = TestContext.TestName ?? throw new InvalidOperationException(nameof(TestContext.TestName));

		if (!GetMethod(GetType(), testName).GetCustomAttributes<TestCategoryAttribute>().Any(static attribute => attribute.TestCategories.Contains(ManualCategory))) {
			throw new InvalidOperationException($"{testName} requires [TestCategory(\"{ManualCategory}\")]");
		}

		WebBrowser? previousWebBrowser = ASF.WebBrowser;

		PropertyInfo webBrowserProperty = GetProperty(typeof(ASF), nameof(ASF.WebBrowser));

		using WebBrowser webBrowser = new(new ArchiLogger("Test"));

		webBrowserProperty.SetValue(null, webBrowser);

		try {
			return await action(CancellationToken).ConfigureAwait(false);
		} finally {
			webBrowserProperty.SetValue(null, previousWebBrowser);
		}
	}

	private static PropertyInfo GetProperty(Type type, string name) {
		ArgumentNullException.ThrowIfNull(type);
		ArgumentException.ThrowIfNullOrEmpty(name);

		for (Type? currentType = type; currentType != null; currentType = currentType.BaseType) {
			PropertyInfo? property = currentType.GetProperty(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

			if (property != null) {
				return property;
			}
		}

		throw new InvalidOperationException(nameof(name));
	}
}
