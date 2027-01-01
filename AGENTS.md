# AGENTS.md

## Scope

ASF is a cross-platform C#/.NET Steam automation application. These rules apply repository-wide unless a nested repository or submodule has more specific instructions.

`ASF-ui` and `wiki` are separate submodule repositories. Do not edit generated UI output or submodule internals unless the task explicitly covers them.

## Working Method

- Check `git status`, existing changes, and relevant instructions before searching or editing.
- Reuse existing helpers, patterns, interfaces, tests, resource names, and serialization code.
- Preserve public IPC API, plugin interfaces, JSON/config formats, command syntax, and Steam compatibility unless the task explicitly changes them.
- Keep changes small and coherent. Ask for clarification on ambiguous scope, migration, Steam/ToS, or compatibility decisions.
- Do not commit, push, reset, clean, or create/restore changelists unless explicitly requested.
- Prefer isolated tests and temporary state. Do not run live Steam/bot actions against real local configuration without explicit task scope and safe credentials/state.

## Maintain This File

- Add durable repository knowledge, important decisions, stable workflows, and user-provided constraints that future sessions need.
- Update `AGENTS.md` during the work or before finishing; do not wait for a separate documentation request.
- Keep entries concise and reusable. Verify conventions against repository evidence.
- Never store task status, temporary paths, secrets, credentials, personal data, or unresolved speculation.
- Follow the most specific current user instruction; record it in this file only when it is durable.

## Sources of Truth

- `.editorconfig` and `ArchiSteamFarm.slnx.DotSettings`: C# formatting and naming.
- `Directory.Build.props`: target framework, language/analyzers, signing, trimming, and warnings.
- `Directory.Packages.props`: centrally managed NuGet versions.
- `ArchiSteamFarm.slnx`: projects. `ArchiSteamFarm/` is core; `ArchiSteamFarm.Tests/` is MSTest; `ArchiSteamFarm.TrimmingCheck/` is a CI tool that is not shipped; plugin projects are `ArchiSteamFarm.OfficialPlugins.*` and `ArchiSteamFarm.CustomPlugins.*`.
- `.github/CONTRIBUTING.md`: scope, issues/PRs, license, and AI disclosure.
- `.github/workflows/ci.yml` and `publish.yml`: authoritative CI and release behavior.

## Builds and Tests

Environment: .NET SDK 11, `net11.0`, cross-platform CI.

```sh
# Fast iteration
dotnet build -c DebugFast -p:ContinuousIntegrationBuild=true -p:UseAppHost=false --nologo
dotnet test ArchiSteamFarm.Tests -c DebugFast -p:ContinuousIntegrationBuild=true -p:UseAppHost=false --filter TestCategory!=Manual --nologo

# Analyzer verification
dotnet build -c Debug -p:ContinuousIntegrationBuild=true -p:UseAppHost=false --nologo
dotnet test ArchiSteamFarm.Tests -c Debug -p:ContinuousIntegrationBuild=true -p:UseAppHost=false --filter TestCategory!=Manual --nologo

# Warning-as-error/trimming/signed validation
dotnet build -c Release -p:ContinuousIntegrationBuild=true -p:UseAppHost=false --nologo
dotnet test ArchiSteamFarm.Tests -c Release -p:ContinuousIntegrationBuild=true -p:UseAppHost=false --filter TestCategory!=Manual --nologo
```

Use `DebugFast` for fast iteration; it disables analyzers. Return to `Debug`, then `Release` as appropriate.
Prefer a targeted build/test first. Use `dotnet test ArchiSteamFarm.Tests --filter "FullyQualifiedName~ArchiSteamFarm.Tests.TestClassName"` for a focused MSTest class.
Use `./cc.sh --no-pull --no-clean` for broader publish validation. Do not use `--clean` unless broad cleanup is explicitly intended.
For changes involving trimming, reflection, JSON/OpenAPI metadata, third-party generic constraints, or `TrimmerRoots.xml`, a regular build is insufficient; publish a self-contained OS-specific trimmed variant and exercise the affected runtime path. For Swagger changes, fetch `/swagger/ASF/swagger.json`.

For UI source changes:

```sh
npm ci --prefix ASF-ui --no-audit --no-fund --no-progress --prefer-offline
npm run-script deploy --prefix ASF-ui
```

## C# and Tests

- Preserve tabs, file-scoped namespaces, `.editorconfig` naming, Apache 2.0 file headers, and final newlines.
- Keep nullable annotations accurate; guard public/internal inputs consistently. Preserve cancellation tokens and use `ConfigureAwait(false)`.
- Multi-bot command dispatchers must pass the caller Steam ID into `Commands.GetProxyAccess()` for every selected target bot; local-bot overloads do not proxy access.
- Self-restarts must be serialized, validate the replacement before initiating irreversible shutdown, and prevent Windows interactive replacements from inheriting a potentially dead console.
- Use existing NLog/`ArchiLogger`, serialization, collection, Steam, IPC, and plugin abstractions; avoid `.Result`, `.Wait()`, and ad-hoc logging.
- Validate enums and use the established argument/null/invalid-operation exceptions.
- Bot names must be a single filename component. Enforce `ASF.IsValidBotName` at input boundaries and `Bot.GetFilePath` must fail closed for invalid names; never rely on `Path.GetRelativePath` as a rooting check.
- Release treats warnings as errors. Do not suppress analyzers unless justified; account for trimming and single-file/native variants.
- Package versions belong in `Directory.Packages.props`; projects reference packages without version duplication.
- MSTest 4 uses method-level parallelization and `TestBase` helpers. Keep tests isolated; use `[DataRow]`, `[TestCategory("Manual")]`, and `OSCondition` consistently.
- Test fixture class names end in `Tests`, and their filenames match the class names. Do not widen production member accessibility for tests; use reflection for private members instead.
- Every test method that involves requests to third-party services or APIs, directly or through production code, must have `[TestCategory("Manual")]`, see `GitHubPluginUpdatesTests`. Make the requests through `TestBase.WithWebBrowser()`, which enforces it. All other tests must pass without network access.

## Plugins, IPC, UI, and Localization

- Plugin discovery uses `[Export(typeof(IPlugin))]` and `System.Composition`. Implement only required interfaces and clean up bot/disposal references.
- Official plugins must remain version-compatible. Preserve plugin callback cancellation and partial-initialization null checks.
- Bundled plugins are published separately from the core, and always before it: keep the order the same in `publish.yml`, `Dockerfile`, `Dockerfile.Service` and `cc.sh`. Trimmed publishes (`publish.yml`, `Dockerfile.Service`) must also pass `BundledPluginsDirectory` to the core, which roots them so the trimmer keeps everything that they use. Without it the publish succeeds, but the plugins break. `ArchiSteamFarm.TrimmingCheck` detects that, `publish.yml` runs it for every OS-specific variant.
- `ArchiSteamFarm/TrimmerRoots.xml` is only for members that ASF itself needs through reflection (JSON, OpenAPI, MVC), do not add rules for plugins. Remove the whole `<assembly>` together with its last rule, as an empty one keeps everything in that assembly.
- ItemsMatcher announcement deduplication must reuse the cached last-announced representatives and prefer stable selections that minimize ASFB inventory rows requiring verification. Keep those representatives after heartbeat conflict.
- ItemsMatcher may skip the announcement and send heartbeats only if ASFB knows the current state: unchanged inventory and all announced config properties. Never record the inventory checksum when nothing was announced.
- ItemsMatcher bot cache is always saved as a whole, together with all announced assets, so do not modify it on every heartbeat. Send announced assets in the inventory order, as it compresses much better.
- IPC request/response types, routes, JSON shapes, authorization, and Swagger metadata require backward-compatible or explicitly migrated changes.
- Requests that ASP.NET Core rejects before reaching an action keep its default `ValidationProblemDetails` response, do not replace it with `GenericResponse`. `OperationTransformer` documents both under status code 400.
- IPC bot route parameters selecting one bot use `ArchiController.BotNameParameterDescription`; parameters selecting one or many bots use `ArchiController.BotNamesParameterDescription`. These public constants are also available to plugin controllers.
- IPC with a password must retain arbitrary-origin browser userscript support. Keep CORS preflight before authentication and allow required methods and headers; only passwordless IPC may enforce browser-origin restrictions.
- Passwordless IPC keeps direct loopback access, but forwarded identity is trusted only for peers in explicitly configured `KnownNetworks`. In password mode, that trust controls the anti-bruteforce client identity.
- IPC config schemas come from the controller OpenAPI request bodies. Do not reintroduce caller-selected reflection endpoints for ASF-ui type/structure discovery.
- ASF-ui reads `swagger.json` (`ASF-ui/src/utils/fetchConfigSchema.js`): enum `x-definition` (plus `format: flags`), dictionary `x-key-type`, `uniqueItems` and `default`, finding schemas through operations whether inlined or referenced. Keep that metadata on inlined and nullable schemas too.
- `CustomSwaggerAttribute.Apply()` runs before component schemas are replaced with `$ref`, so anything set on the `Items` of a collection can leak onto a component shared with other properties. Describe the property's own schema instead; `OpenApiSchemaReferenceIdProvider` inlines the types of properties with such attributes, so that schema is never shared. Limits that JSON Schema defines only for items (`SwaggerItemsMinMaxAttribute`) need the type of the items inlined.
- Everything in Swagger needs a description: `[Description]` on properties and parameters, `[EndpointSummary]` on actions, and `[Description]` on the controller for its tag (taken from its `[Tags]`, otherwise its name). Config properties are described on the wiki instead, and ASF-ui shows those texts.
- Do not put `[Required]` or `[JsonRequired]` on properties without a setter, the serializer rejects them and the whole Swagger document fails to generate. `SchemaTransformer` marks those that can't be null as required on its own.
- `IPC/OpenApi` transformers are kept in line with ArchiSteamFarmBackend: share as much as possible and keep the code generic. A method with the same name has the same body in both projects, and whatever protects one of them against a problem that the other might realistically run into is carried over too. What only one project can use gets its own name. `TransformAsync` differs, as it calls the methods that the project has.
- `[ProducesResponseType<T>]` can't declare nullable reference types. If values of the returned dictionary can be null, add `[SwaggerNullableResultValues]` to the action.
- `x-valid-values` restricts the elements of a collection, but on a single value with limits it lists values accepted in addition to them, which `SchemaTransformer` expresses with `anyOf`.
- For generic OpenAPI tools, integer enums also carry their `enum` values (plus `null` when the schema is nullable), the names of those values in `x-enum-varnames` and `format`. `[Flags]` enums don't, because any combination of their values is valid.
- UI source is under `ASF-ui/src` (Vue 2/Webpack/ESLint). Coordinate IPC-dependent UI changes and submodule gitlinks explicitly.
- Edit only neutral source strings: `ArchiSteamFarm/Localization/Strings.resx` and plugin `Localization/Strings.resx`.
- Do not hand-edit localized `.resx` variants or generated UI/wiki/localization output.

## Generated State and Secrets

Do not hand-edit or commit `bin/`, `obj/`, `out/`, `ASF-ui/dist/`, `ASF-ui/node_modules/`, local config/log/debug/database state, or publish/test artifacts.

Never add private signing keys, Steam credentials, bot secrets, API tokens, or real database values. Do not read or print existing local sensitive state unless explicitly required.

## Validation and Final State

- Inspect status before and after changes; preserve unrelated work.
- Run targeted tests/builds first, `Debug` for analyzer verification, and `Release` for warning/trimming/signing-sensitive work.
- For plugin changes, verify affected project builds and plugin copy/discovery behavior.
- For UI changes, run deploy/build and lint only when needed; lint can modify files.
- Documentation-only changes need no build unless repository documentation checks exist.
- Before completion, verify there are no generated, secret, submodule, or unrelated files in the change.

## Community

Follow `.github/CONTRIBUTING.md`: strict scope and Steam/ToS policy, development-focused GitHub issues/PRs, Apache 2.0 licensing, and disclosure of meaningful AI assistance.
