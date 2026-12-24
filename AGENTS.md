# AGENTS.md

Guidance for coding agents working in this repository. It covers the whole repo; there are no
scoped files (the website, once `docs/`, is its own repository — see below). Design rationale lives in `.plan/*.md` (local planning docs,
gitignored) — code comments cite them as "plan §N"; keep such comments true when you change
the behavior they describe.

## What this is

Astra (`astragate`) — a local AI gateway. One product, two toolchains:

- **.NET 11** (`Astra.sln`; `global.json` pins the GA SDK 11.0.100, roll-forward within 11.0, no prerelease SDKs): `src/Astra.Server` builds
  `astra-server`, an ASP.NET Core host published as a self-contained Native AOT binary (no .NET
  runtime on the target; a JIT single-file publish still works — see Native AOT). The other
  `src/Astra.*` projects are its libraries. Tests live in `tests/Astra.*.Tests` (xunit). The same solution
  holds the **Avalonia desktop client** that replaces the Electron shell (`src/Astra.Desktop` →
  `astra-desktop`, Native AOT, UI only from Avalonia + TKCode.Arc; `src/Astra.Desktop.Core`: its logic, no Avalonia;
  `src/Astra.Api.Contracts`: the admin DTOs shared with the server). Design: `.plan/avalonia-client.md` (+
  `.plan/avalonia-page-inventory.md`); until the Electron app is retired both shells exist (`desktop/` below).
  `src/Astra.Desktop.AwA` is its port to **AwAUI + AwA.Arc** (code-first C#, no markup; same assembly name, namespaces, command line and
  `~/.astra` files): `release.yml` packages it for preview releases, and `src/Astra.Desktop` for stable ones. Until that one is retired a change to a
  desktop page is made in both (linked update 39).
- **pnpm workspace** (`pnpm@9.15.0`, `pnpm-workspace.yaml`; Node >= 18 per `cli`, CI runs Node 24):
  `cli/` (npm package `astragate`, bin `astra`; `release.yml` also rebuilds and publishes it as
  `@aidotnet/astra-gate`, whose self-update targets its own baked-in name), `web/` (`@aidotnet/web`, Vite + React admin UI),
  `desktop/` (`@aidotnet/desktop`, Electron shell), `npm/*` (platform packages `@aidotnet/server-*` / `@aidotnet/desktop-*`),
  `packages/update-core` (shared update engine), `connect/` (npm `@aidotnet/astra-connect`, bin `astra-connect`: the
  employee-side CLI that points local AI clients at a company's Astra gateway) and `packages/client-config` (source-only:
  the TypeScript port of `Astra.Clients` that it bundles). Design: `.plan/enterprise-connect.md`.
  `packages/plugin-sdk` (`@astragate/plugin-sdk`, bin `astra-plugin`) is the v2 plugin authors' SDK: typings of the
  `astra` module, a Node test harness on copies of the server's `boot.js` / `astra.js` / `components.json`, and
  `init` / `validate` / `build` / `pack`, plus layout composites (`/patterns`). It has its own version (the plugin API's, not
  Astra's): `release.yml`'s "Publish the v2 plugin SDK" step publishes a version npm doesn't have yet and never fails a release.

The website — landing page, fumadocs documentation, plugin market, download page and the release /
plugin-market / cloudflared-mirror APIs — is the website repository (`astra-gate-web`, served at astra-gate.si;
locally `../astra-gate-web`): a separate Next.js project with its own pnpm install, `AGENTS.md`, Docker image and
workflow, not part of this workspace (it was `docs/` here until 2026-11-11). Website paths in this file are relative to
that repository. Content is in `content/docs`, shown as a single grouped sidebar: the root `meta.json` orders the module
folders, each folder's `meta.json` carries `title`/`description`/`icon`/`defaultOpen`, and
`---[Icon]Name---` entries inside `pages` add sub-group separators — no `"root": true` tabs.
Canonical/hreflang/sitemap/robots/llms URLs use the fixed origin `https://astra-gate.si`
(the `siteUrl` constant in `lib/shared.ts` — not env-driven; change it there to rebrand).
The site also serves the plugin market (`lib/plugin-market/`, `/api/plugin-market/**`, pages under
`/integrations` and `/en/integrations`; `/plugins` redirects there): upstream community registry (astragate-community/astra-gate-plugins' `registry.json`, whose tarballs are GitHub Release assets; regenerate it and the two built-in copies with that repo's `scripts/release.mjs pack`) + published
entries/tarballs under `${DATA_DIR}/plugin-market/`; publishing needs `PLUGIN_UPLOAD_TOKEN` (see linked update 10).
Tutorial screenshots in its `public/screenshots/` are captured from this repository's live UI (`web` dev server on
:5173 + a running astra-server) via its `node scripts/snap.mjs`; re-run it after UI changes instead of
editing PNGs. `login.png` is the only mockup-rendered shot (`shots/login.html`, loopback never shows a
login page). Its `scripts/sync-catalog.mjs` copies `src/Astra.Providers/Templates/catalog.json` from here; rerun it
there after the catalog changes. A change that spans both repositories (the linked updates below that name website
files) is made in both — there is no shared commit or CI. Run its `pnpm types:check` / `pnpm build` there when the
site changes; the build fails if the shell exports a non-standard `NODE_ENV` (unset it first).

Distribution couples the sides: the server binary and `web/dist` are packed into `npm/server-*`
(`scripts/pack-platform.mjs`), and `web/dist` is copied into `desktop/renderer`
(`desktop/scripts/copy-web.mjs`). Packaging changes can therefore span toolchains. The AOT
executable needs its native companion library beside it (see Native AOT), so anything that
copies the binary must copy the companions too — `scripts/pack-platform.mjs` and
`packages/update-core` both do.

The Docker image (root `Dockerfile`, `compose.yaml`, published to `ghcr.io/<owner>/<repo>` by the
`docker` job in `release.yml`) is a fourth consumer of that output: it compiles nothing, it
`COPY`s `docker-bin/<amd64|arm64>/` — the unpacked `npm/server-linux-{x64,arm64}` package
(binary + `libe_sqlite3.so` + `wwwroot/`) — onto `mcr.microsoft.com/dotnet/runtime-deps` (glibc, on
purpose: the release RIDs are not `linux-musl-*`). `Dockerfile.dockerignore` limits its context
(there is no root `.dockerignore`).

## Commands

.NET, from the repo root (the single `Astra.sln` is picked up automatically):

- Build: `dotnet build -warnaserror` — warnings are errors (`Directory.Build.props` sets
  `TreatWarningsAsErrors`; CI adds the flag too). New warnings break the build, and so do the
  `.editorconfig` code-style rules at `warning` (`EnforceCodeStyleInBuild`; see Conventions).
- Test all: `dotnet test --no-build` (after building). Targeted: `dotnet test tests/Astra.Gateway.Tests`.
- Desktop (Avalonia): AOT builds must be `dotnet build src/Astra.Desktop -c Release -r <rid> -p:PublishAot=true
  -warnaserror` **then** `dotnet publish … -p:PublishAot=true --no-build -o <dir>` — a bare AOT publish skips Avalonia's
  XAML compile and the binary dies at start with "No precompiled XAML found". `astra-desktop --smoke` checks the
  published binary (`.github/workflows/desktop-aot.yml` runs both on all six RIDs).
  A build left in `obj/` by a non-AOT restore yields a plain trimmed build with no native binary: run
  `dotnet restore src/Astra.Desktop -r <rid> -p:PublishAot=true` first when `astra-desktop` is missing from the output.
- Desktop (AwAUI): `dotnet build src/Astra.Desktop.AwA -warnaserror`; the AOT commands and `--smoke` are the Avalonia client's.
  Tests: `tests/Astra.Desktop.AwA.UiTests` (headless: view tests, real windows through `WindowRig`, and every scene rendered light and dark into
  `artifacts/visual/awa`; `ASTRA_VISUAL_SCENE=<scene or page>,…` narrows that). Run a development build with `ASTRA_HOME` set to a scratch directory
  and `DOTNET_ROOT` set. Icons: `node scripts/gen-desktop-icons.mjs` regenerates `Components/Kit/Icons` from the web's lucide-react; `--check` runs in CI.
- Run: `dotnet run --project src/Astra.Server -- serve` — subcommands are listed in the
  `Program.cs` header comment (`serve`, `relay`, `migrate`, `restore-all`, `set-password`, `healthcheck`, `version`,
  `plugin-selftest`).
- Publish (release): `dotnet publish src/Astra.Server -c Release -r <rid> --self-contained true
  -p:PublishAot=true -o out/publish` — Native AOT; never pass `-p:PublishSingleFile=true`
  (see Native AOT).

Node (run `pnpm install` first; CI uses `pnpm install --frozen-lockfile`):

- All packages: `pnpm -r --if-present lint` / `typecheck` / `test` / `build`.
- One package: `pnpm --filter astragate test`, `pnpm --filter @aidotnet/web dev`, etc.
- Desktop strings: `node scripts/gen-desktop-i18n.mjs` regenerates `src/Astra.Desktop.Core/I18n/Messages.g.cs` from
  `web/src/i18n/messages.ts`; `--check` (run by CI) fails when it is stale.
- Desktop brand icons: `node scripts/gen-desktop-brand-icons.mjs` regenerates `src/Astra.Desktop/Components/Kit/Brands/*.g.cs`
  from the web's icon set (`web/src/components/icons.tsx`); `--check` verifies. Visual regression against the web UI:
  `node scripts/visual/capture-web.mjs`, `dotnet test tests/Astra.Desktop.UiTests`, `node scripts/visual/compare.mjs`
  (fixtures in `tests/fixtures/ui`, regenerate with `scripts/visual/gen-fixtures.mjs`; plan avalonia-client §23).
- Version gate: `node scripts/sync-versions.mjs --check` (read-only); write mode also rewrites
  `<Version>` in `Directory.Build.props`. Versions are `x.y.z` (stable) or `x.y.z-preview.N`
  (preview) only — `scripts/release-channel.mjs` holds the rule and derives the channel.
- Releasing: follow `.agents/skills/release/SKILL.md` (cutting a stable or preview release),
  `.agents/skills/release-notes/SKILL.md` (the CHANGELOG section) and
  `.agents/skills/release-troubleshoot/SKILL.md` (a failed or partial run).

Command sources: package.json scripts plus `.github/workflows/ci.yml` and `release.yml`.

Known command hazards:

- `packages/update-core` is a source-only workspace package (`main`/`exports` point at
  `src/index.ts`; it has no build script and is never published). Consumers (cli via tsup,
  desktop via esbuild) bundle it from source, so its tests and typecheck run against `src`
  directly.
- `packages/client-config` is source-only like `update-core` (`main`/`exports` point at `src/index.ts`, never published);
  `connect` bundles it with tsup, but lists its runtime dependencies (`jsonc-parser`, `toml-eslint-parser`, `yaml`) itself:
  bundling `yaml` into the ESM output breaks it at start ("Dynamic require"), so they stay external.
- `pnpm --filter @aidotnet/web build` runs `tsc --noEmit && vite build`: type errors block the build.
- `desktop` build/dev copies `web/dist` first and fails if the web app was not built (`pnpm dev`
  can skip via its `--optional` flag and load the renderer from the Vite dev server).

## Architecture

### .NET dependency direction (set by csproj references — do not invert)

```
Astra.Core  <-  Astra.Data, Astra.Clients, Astra.Providers, Astra.Plugins  <-  Astra.Gateway  <-  Astra.Server
(domain, zero      (persistence / client config take-over /                 (pipeline,         (host, wires
 NuGet refs)        provider templates / plugin runtime)                     protocol IR)       everything)
    ^
    +-- Astra.Api.Contracts  <-  Astra.Server, Astra.Desktop.Core  <-  Astra.Desktop
        (admin DTOs + their      (the desktop never references       (Avalonia app; Arc UI)
         JsonSerializerContext)   Server/Data/Gateway)
```

`Astra.Api.Contracts` holds the admin API's plain data types (namespace `Astra.Api.Contracts`, a global `Using` in
`Astra.Server.csproj`). It moves over in batches with the pages that need them (`.plan/avalonia-client.md` §14): a DTO
there is registered in its own `ContractsJsonContext`, never in `ServerJsonContext`, and `web/src/api/types.ts` stays
the hand-written mirror for the browser.

`Astra.Plugins` runs magpie-compatible plugins (magpie plugins must keep running unmodified — keep the
names plugins see: `magpie.*` in package.json, `x-magpie-*` headers, `MAGPIE_*_PROXY`). Design rationale:
`.plan/plugins.md`.

- Gateway middleware (`Middleware/`) and agent plugins (`Agents/`) run in process on Jaunt
  (`Js/JsRuntime.cs`; host interop is JSON text and `JsValue` only, plus the bridge script there that reads and sets
  properties and makes host functions — Jaunt has no reflection interop, which is what keeps it AOT-clean). A limit hit
  (deadline, recursion, memory) faults a Jaunt engine for good, unlike a thrown error: its owner drops it
  (`JsRuntime.Worn`) and loads the module in a new one. Middleware runs in `GatewayPipeline.HandleAsync` before the privacy
  guard, on agent requests only — except Astra's own `onUpstream` hook (not magpie's), which runs per attempt in
  `PrepareAsync` on the translated, guarded body with `ctx.upstream` (protocol, provider, model); the headers it sets
  (`MiddlewareHeader` refuses credential and framing headers) go on after the gateway's own and before the credential. Agent plugins are clients `plugin-<id>` (`PluginClientAdapter`); their
  row keeps the descriptor (`extras.plugin`) so `restore-all` works without the plugin.
- Provider plugins run in magpie's own `host.js` / `pi.js` (vendored unmodified in `Host/`, MIT;
  `Host/VENDORED.md` records commit and hashes, `HostAssetsTests` checks them, refresh with
  `scripts/vendor-magpie-host.mjs`) under the pinned Bun `BunRuntime` downloads (`ASTRA_BUN` overrides).
  `PluginProviderSync` mirrors them into providers `plugin-<id>` with `AuthSchemes.Plugin` (deliberately
  not in `AuthSchemes.All`), `plugin://` endpoints, and accounts whose `extra.plugin_key` names the
  sign-in in plugin-auth.json; the gateway sends their requests through `PluginFetchHandler`. The host also runs a
  plugin's OpenCode `tool` hook and magpie's `search` hook (web search APIs): `PluginHost.ToolsAsync` / `RunToolAsync` and
  `SearchesAsync` / `SearchAsync` / `SearchAsAsync` (`Host/PluginTools.cs`) are the internal API, wired to no UI or MCP
  server yet. The vendored host is magpie `cb4ad12`; its async `magpie.hooks` gateway hooks (`init` item `gateway`,
  `gatewayRequest`) and per-provider `options` / `heavy` recycling are not driven by Astra.
- **v2 plugins** (`src/Astra.Plugins/V2`, design in `design/plugin-v2/` — tracked, unlike `.plan`) are Astra's own
  format: an `astra.plugin.json` (`manifestVersion: 2`) package that the v1 runtimes ignore (`PackageManifest.IsV2`).
  `PluginV2Host` runs each in one Jaunt engine (`Runtime/PluginMain.cs` + `boot.js` / `astra.js`, the virtual `astra`
  module), and only once its permissions are granted; every host call goes through `HostCalls` and its permission
  check. Views run server-side and reach the shells as a normalized tree plus patches over SSE (`V2/Ui`, `/api/plugins/v2/ui/sessions`);
  the web (`web/src/plugin-ui`) and Avalonia (`src/Astra.Desktop/PluginUi`, protocol in `Astra.Desktop.Core/Plugins/V2`)
  renderers share `V2/Ui/components.json` and the behaviour fixtures in `tests/fixtures/plugin-ui-behavior/`.
  `gateway.hooks` join the v1 middleware chain (`MiddlewareModule.LoadV2`), and what a hook may write is decided by its
  grant (`CanRewriteRequest`, `CanReject`, …), not by what it returns.
- Tests that need Bun use `[BunFact]` (skip without one); CI installs the pinned Bun.
- A plugin's run-time inputs are files under `~/.astra/plugins/` (see State ownership), so anything
  a plugin reads at request time resolves there or not at all — never relative to the process's
  working directory.

- Domain logic (billing, pricing, models, privacy) belongs in `Astra.Core`; persistence in
  `Astra.Data` repositories; HTTP and protocol handling in `Astra.Gateway`; endpoints in
  `Astra.Server/Api`.
- `src/Astra.Server/Hosting/AstraApp.cs` is the composition root: DI registrations, middleware
  order, and every `Map*Endpoints()` call. New services, hosted workers, and endpoint groups are
  registered there. Integration tests reuse `AstraApp.Create` via `BuildOptions`
  (`InternalsVisibleTo Astra.Server.IntegrationTests`).
- `astra-server relay` (`src/Astra.Server/Relay/`, composition root `RelayApp.Create`) is a second host for the same
  `GatewayPipeline`, without storage: one provider template, each request's own upstream credential (sent as it is to
  the template's or the operator's origin only — never one a request names), no database, console, tokens, accounts,
  plugins or request log, nothing written to disk, and no state shared between requests. The pipeline reaches its host
  only through `src/Astra.Gateway/Pipeline/PipelineContracts.cs` (linked update 21). Tests: `Relay*Tests` in
  `tests/Astra.Server.IntegrationTests` (`RelayHost`); docs: the website's `content/docs/guide/relay.mdx`.
- Most admin endpoint groups live in `src/Astra.Server/Api/*Endpoints.cs` (their wire DTOs are in
  `src/Astra.Api.Contracts/*Dtos.cs`, one file per area; `Api/Dtos.cs` only points there), with one exception: `src/Astra.Server/Alerts/AlertEndpoints.cs` sits beside the
  alert service and its contracts. Register the group's `Map*Endpoints` in `AstraApp.Create`.
- The CLI (`cli/src/commands`) and the web admin UI (`web/src/api/`) are both clients of that
  public API, and `web/` is a private package with no library entry point: the desktop app consumes
  it as a build artifact (`web/dist`), never as a source dependency. Treat the HTTP surface — not a
  module boundary — as the contract between server, CLI and UI, and expect a server change that the
  UI needs to be mirrored in `web/src/api` rather than imported.

### Protocol conversion is hub-and-spoke, never pairwise

All four wire protocols (OpenAI Chat, OpenAI Responses, Anthropic Messages, Gemini) decode into
the IR in `src/Astra.Gateway/Protocol/Ir.cs` and re-encode from it — one `IProtocolCodec` per
protocol, registered in `GatewayCodecs.Register`. Adding a protocol or mapping means: extend the
IR if needed, implement/adjust the codec, and add golden tests with fixtures
(`tests/Astra.Gateway.Tests/Fixtures`, loaded from `AppContext.BaseDirectory`; the csprojs that
use fixtures copy them via a `Fixtures\**\*` entry, e.g. `Astra.Gateway.Tests.csproj`). Known lossy mappings are documented in
`Ir.cs` comments — update that documentation with the code.

### State ownership

- `~/.astra/` (override with `ASTRA_HOME`), layout in `Astra.Core/AstraPaths.cs`. `config.json`
  is read before startup (`ServerOptions`); `runtime.json` records the pid/port/apiVersion
  actually in use — the port can drift at startup (`PortPicker`), so never assume the configured
  port; read `runtime.json`. In containers the environment overrides config.json
  (`ServerOptions.ApplyEnvironment`: `ASTRA_HOST`, `ASTRA_PORT`, `ASTRA_PUBLIC_URL`,
  `ASTRA_STRICT_PORT`, `ASTRA_ADMIN_PASSWORD[_FILE]`, `ASTRA_UPDATER_URL` + `ASTRA_UPDATER_TOKEN[_FILE]`; precedence flags > env > config.json) and
  `ASTRA_STRICT_PORT` disables the drift. `GatewayBaseUrl` is `ASTRA_PUBLIC_URL` when set, else
  `LocalUrl` (what `healthcheck` probes).
- Everything else lives in SQLite (`Astra.Data`, Dapper.AOT, WAL; see Native AOT).
  The rows the gateway reads per request (tokens, providers and their models, system models and prices, clients and
  bindings) are cached (`Astra.Data/RowCache.cs`): write them through `SqliteConnectionFactory.Open`/`OpenAsync`, whose
  connections invalidate the cache on commit — a write any other way (another process, a raw connection,
  `OpenUntrackedAsync`, which only the request log uses) shows up only after 2 s.
  The one exception is `~/.astra/plugins/` (`AstraPaths.PluginsDir`, owner-only): magpie's plugin host
  and Bun need files — `plugin-auth.json` (plugin sign-ins in OpenCode's auth.json shape, plaintext by
  that format, never logged or returned by the API), `packages/` (`bun add` / npm tarball installs),
  `runtime/` (the downloaded Bun), `host/<hash>/` (the vendored host.js / pi.js). The installed-plugin
  list itself is SQLite (`plugins`, `plugin_provider_prefs`); the host gets it in its `init` call.
  `~/.astra/library/skills/` (`AstraPaths.LibrarySkillsDir`) likewise holds the Skills Astra manages — client directories hold links into it
  (linked update 26); their rows are SQLite (`library_skills`, `library_placements`).
  `~/.astra/tools/` (`AstraPaths.ToolsDir`) likewise holds the downloaded `cloudflared-<version>/` and the
  running tunnel's `cloudflared.pid` (remote access; the tunnel settings themselves are `AppSettings.Tunnel`).
  Runtime-editable settings are one `AppSettings` JSON blob stored under key `"app"`
  (`SettingsService`); adding a setting is a property on `AppSettings` plus endpoint/UI wiring —
  no migration needed.
- Money is stored as INTEGER nanodollars (`Money` in `Astra.Core/Json.cs`, 1e9 per USD); unit
  prices are decimal strings inside pricing JSON. Never store money as a float.
- JSON options are deliberate (`Astra.Core/Json.cs`): `Json.Storage` (snake_case, omits nulls)
  for anything persisted; `Json.Api` (camelCase) for the admin HTTP surface, configured globally
  in `AstraApp`. Do not create ad-hoc `JsonSerializerOptions`. Every type crossing a JSON
  boundary must also be registered in the owning assembly's `JsonSerializerContext`
  (`JsonContexts` is the registry); under AOT an unregistered type throws (see Native AOT).

### Error and security boundaries

- Admin API: throw `AdminApiException(status, message)`; `AdminApiErrorFilter`
  (`Api/AdminApiErrorFilter.cs`) turns it (and IO/format errors) into JSON `{ error }`.
  Returning `Results.NotFound/BadRequest(new ErrorOnlyDto("…"))` (`Astra.Api.Contracts`, `SystemDtos.cs`) is the older
  style and still normal where a handler returns its value; both are in use, so match the group
  you are editing instead of converting one to the other.
- `src/Astra.Server/Security/Security.cs` `SecurityMiddleware` enforces: loopback Host allowlist
  (DNS-rebinding defense), `X-Astra-Admin: 1` on every mutating `/api` call, and a session cookie
  for every request not from this machine except for an explicit "open" path list. Mutating endpoints get the
  header requirement automatically; adding a public read endpoint means deliberately adding it to
  that list. The web client already sends the header (`web/src/api/client.ts`, `api()`).
  Off-loopback (0.0.0.0 — the Settings page's LAN switch, `PUT /api/server/listen`, or a container), a request
  is from this machine only with a loopback peer, a loopback Host and no proxy header (incl. `X-Original-For`,
  which `ASPNETCORE_FORWARDEDHEADERS_ENABLED` leaves behind); everything else is marked network
  (`RequestOrigin.MarkNetwork`) and, like a remote request, needs a session for `/api` and a token for the
  gateway. Checks that mean "this machine only" use `RequestOrigin.IsLocal`, not `IsRemote`.
- Remote access (`src/Astra.Server/Tunnel/`): `TunnelService` runs cloudflared (a Cloudflare Tunnel)
  as a child process. Requests carrying `Cf-Ray` / `Cf-Connecting-IP`, or the tunnel's own hostname
  (the only non-loopback Host the allowlist admits), are marked remote (`Astra.Gateway/Http/RequestOrigin`):
  the gateway always wants a token from them (`RequireGatewayKey` only opens it to this machine), `/api`
  wants a session, and in loopback mode they get no `/api` beyond health/version/auth status unless
  `AppSettings.Tunnel.AllowAdmin`. In loopback mode the middleware also adopts Cloudflare's client
  IP and https scheme (per-IP rate limits, Secure cookie). `POST /api/auth/password`,
  `PUT /api/server/listen` and `PUT /api/tunnel`'s `cloudflaredPath` (a program for Astra to run)
  answer only callers from this machine.
  The request log records the origin (`requests.remote`, `requests.client_ip`, migration 0016;
  `?origin=remote|local` filter).
- Gateway: `GatewayException` is rendered in the inbound protocol's error shape. Client-facing
  gateway error messages are currently written in Chinese — match the surrounding file.
- Secrets (provider API keys, local client keys) go through `ISecretProtector` (DataProtection);
  DTOs expose only masks (`ProviderDto.HasApiKey` / `ApiKeyMasked`, `Api/ProviderEndpoints.cs`).
  Never log secrets or echo them back.
- Token-holder views (`src/Astra.Gateway/Http/KeyInfoEndpoints.cs`: `/v1/astra/key`, `/key/stats`, `/key/requests`,
  the legacy `/dashboard/billing/*`; the `/key` page) authenticate with the token itself and live under `/v1`, because
  `/api` needs an admin session off this machine. They show that token's own data only: request metadata and the model
  the client asked for (`requested_model`) — never a provider or account, the upstream or catalog model, `error_message`
  (map it through `RequestErrorCategories`), the client IP, the user agent, bodies or trace ids. So never hand them the
  admin request / stats DTOs or the `COALESCE(system_model_id, requested_model)` queries; `KeySelfServiceTests` and
  `TokenLimitTests` assert the raw JSON.

## Desktop app shell

`desktop/` is more than a window around `web/dist`; these pieces have their own rules.

- The renderer is served over the custom scheme `app://astra` (`desktop/src/appProtocol.ts`) with
  the CSP from `desktop/src/shared/csp.ts`. The CSP is a deliberate allowlist: a renderer feature
  that loads a new kind of resource (a remote image host, a frame, a websocket) needs a directive
  there. Add the narrowest one rather than widening an existing directive or dropping a
  restriction like `object-src 'none'`, and cover it in `desktop/tests/csp.test.ts`. Precedent:
  `img-src … https:` was added — and pinned by a test that plain `http:` stays out — for https
  plugin and market icons, the only scheme `PluginService.SafeIcon` admits.
- Main-process code can only be reached from the renderer through the preload bridge: a new IPC
  call is a linked update across `desktop/src/preload.ts` (injects `window.__ASTRA__`) and its
  `desktop/src/bridge.d.ts` declaration, the main-process handler (`main.ts` / `tray.ts` /
  `update.ts`), and the renderer's use of it. `window.__ASTRA__` is absent in a browser, so the
  web build must keep working without it (the shell falls back to the plain web app).

## Native AOT

`src/Astra.Server` publishes as a self-contained Native AOT binary (~40 MB executable, no .NET
runtime needed on the target).

- Publish: `dotnet publish src/Astra.Server -c Release -r <rid> --self-contained true
  -p:PublishAot=true -o out/publish` (what `release.yml` runs). Do **not** pass
  `-p:PublishSingleFile=true`: `src/Astra.Server/Astra.Server.csproj` keeps
  `PublishSingleFile`/`PublishReadyToRun`/`PublishTrimmed` behind a
  `Condition="'$(PublishAot)' != 'true'"` property group, and a command-line
  `-p:PublishSingleFile=true` overrides that group and breaks the AOT build. AOT output is
  multi-file by design — see the companion bullet below.
- Build gate: the seven shipped projects (`Astra.Core`, `Astra.Data`, `Astra.Clients`,
  `Astra.Providers`, `Astra.Plugins`, `Astra.Gateway`, `Astra.Server`) set
  `<IsAotCompatible>true</IsAotCompatible>`, so a plain `dotnet build -warnaserror` fails on
  AOT-hostile code (IL2026/IL3050 become errors via `TreatWarningsAsErrors`) — fix the code, do
  not weaken the gate. `Astra.Gateway` and `Astra.Server` also set
  `<EnableRequestDelegateGenerator>true</EnableRequestDelegateGenerator>`: the SDK only
  auto-enables the Request Delegate Generator when `PublishTrimmed`/`PublishAot` is set, so
  without it a plain build analyses differently from the publish.
- There is no exception: `release.yml` runs `scripts/check-aot-warnings.mjs` over the publish log and
  fails on any IL warning at all (the old Jint allowance for IL2026/IL2104/IL3053 went with Jint), then
  runs `astra-server plugin-selftest` and `node scripts/relay-smoke.mjs` (the relay against a fake upstream)
  on the binary (AOT can break at run time what the JIT never shows). Do not add `--nowarnaserr` ILC
  arguments for a new package; fix or replace it.
- JSON is source-generated: `JsonContexts` (`src/Astra.Core/JsonContexts.cs`) is the registry
  and every assembly contributes its own `JsonSerializerContext` via `[ModuleInitializer]`
  (`src/Astra.Core/JsonContext.cs`, `src/Astra.Providers/Templates/ProviderJsonContext.cs`,
  `src/Astra.Clients/Config/ClientJsonContext.cs`, `src/Astra.Server/Api/ServerJsonContext.cs`).
  The reflection fallback is pruned under AOT — an unregistered type throws there, while on the
  JIT it silently falls back. `JsonContexts.FallbackTypes` exposes what fell back, and
  `tests/Astra.Server.IntegrationTests/JsonRegistrationTests.cs` asserts the admin API resolves
  entirely from generated metadata. Trap: an interface-typed collection root
  (`IReadOnlyList<T>`, `IEnumerable<T>`) makes the serializer probe the whole interface graph
  and needs each interface registered — the established fix is to materialise a `List<T>` at
  the endpoint and register that.
- Dapper is source-generated (`src/Astra.Data`: Dapper.AOT with `[module: DapperAot]` plus a
  declarative `[module: TypeHandler(typeof(DateTimeOffset), typeof(DateTimeOffsetHandler))]`):
  - **Never call vanilla Dapper from a shipped assembly** — `SqlMapper.AsList` (and other
    `SqlMapper.*` / `DefaultTypeMap`) is not intercepted by Dapper.AOT, so it roots vanilla
    Dapper's reflection machinery into the AOT closure and ilc fails with `MSB3077`, an error
    whose message points at Dapper, not at your line. Use `.ToList()`.
  - **Private nested row types are silently not intercepted** (a no-warn "not supported" case),
    so row types are `internal` at namespace level; a `Query*` that silently stops being
    intercepted fails at runtime under AOT.
  - **Test assemblies opt out** with `[module: DapperAot(false)]` and then need the
    vanilla-Dapper globals in `tests/Astra.Data.Tests/VanillaDapper.cs` and
    `tests/Astra.Server.IntegrationTests/VanillaDapper.cs` — mirrored copies, keep them in sync.
- Native companion library: the publish output includes `libe_sqlite3.dylib` (macOS), `.so`
  (Linux), `e_sqlite3.dll` (Windows) beside the executable, loaded relative to the executable's
  directory — not embedded, unlike `PublishSingleFile`. Anything that copies the binary must
  copy the companions: `scripts/pack-platform.mjs` packs them into `npm/server-*/bin/` (the
  desktop installers copy that whole directory in as `resources/server`, `scripts/package-desktop.mjs`),
  and `packages/update-core` (`staging.ts`/`swap.ts`/`apply.ts`) stages, commits and rolls them
  back with the same `.prev` pattern as the binary.
- macOS floor is 13.0, one below .NET 11's own default and support (issue #27): `src/MacOsFloor/MacOsFloor.targets`,
  imported by `Astra.Server` and `Astra.Desktop`, sets `AppleMinOSVersion` and links `swift-lookup-shim.c`, which forwards
  the two Swift lookups macOS 13 lacks. `scripts/check-macos-floor.mjs` (`release.yml`, `desktop-aot.yml`) checks the
  published binaries against the macOS 13.3 SDK's stubs; when an SDK bump makes it fail, extend the shim only for an entry
  point shown to be equivalent, otherwise move the floor together with `LSMinimumSystemVersion` in `Packaging/Info.plist`
  and the requirement in the website's `content/docs/guide/install.mdx` and both READMEs.
- Known gap: `scripts/gen-manifest.mjs` hashes only the executable, so the companion carries no
  integrity hash in the update feed.

## Linked updates — things that must change together

1. **Version bump**: one version everywhere — `cli/package.json` is the source of truth; every
   `npm/*/package.json`, `desktop/package.json` (electron-builder stamps it into the app — the
   installers' version and electron-updater's compare), the cli `optionalDependencies` pins, and
   `<Version>` in `Directory.Build.props` must match. Run `node scripts/sync-versions.mjs` (write mode) instead
   of editing them by hand, then `pnpm install` (the lockfile records the cli's platform-package
   specifiers); `release.yml` fails the publish if any drift or a tag/version mismatch remains.
   Add a `## [x.y.z] - date` section to `CHANGELOG.md` in the same change: pushing the bump to
   `main` triggers `release.yml`, which refuses to publish without it and uses it as the GitHub
   Release, download-page and update-manifest notes. The version picks the release channel
   (`x.y.z` stable, `x.y.z-preview.N` preview; `.agents/skills/release/references/channels.md`):
   it decides the npm dist-tag, the feed directory, the GitHub prerelease flag and the Docker tags,
   so there is no separate channel switch to set. `ServerOptions.ApiVersion` ("1.0") is
   deliberately **not** synced — it is a
   protocol version, and bumping its major breaks the desktop handshake
   (`desktop/src/shared/version.ts`, `EXPECTED_API_MAJOR`).
2. **New admin endpoint**: `Astra.Server/Api/*Endpoints.cs` (`MapXxxEndpoints` + register in
   `AstraApp.Create`) plus `web/src/api` hooks, `web/src/api/types.ts`, and i18n keys. Its request/response
   types go in `src/Astra.Api.Contracts/*Dtos.cs` (public, XML-documented, registered in `ContractsJsonContext` — not
   `ServerJsonContext`); a type that depends on Astra.Clients / Astra.Plugins / Astra.Providers cannot move and gets a
   mirror DTO there (`FileDiffDto`, `MiddlewareStateDto`, `BunStatusDto` are the precedent). The Avalonia client
   (`src/Astra.Desktop.Core/Api`) consumes the same types.
3. **Schema change**: add a new `src/Astra.Data/Migrations/NNNN_name.sql` (the numbered pattern
   is required by the embedded-resource glob in the csproj and `MigrationRunner`). Never edit an
   already-applied migration — `MigrationRunner` applies pending files in order and backs up the
   database first, but edits to old files are invisible to existing installs. Add repository
   methods and tests (`tests/Astra.Data.Tests/TestDb.cs`).
4. **New UI string**: add the key to **both** `zh` and `en` in `web/src/i18n/messages.ts`. `zh`
   defines the key set (`MessageKey = keyof typeof zh`) and `web/src/test/i18n.test.ts` enforces
   key and placeholder parity, so missing translations are caught by tests — still add both, then run `node scripts/gen-desktop-i18n.mjs`: the Avalonia
   client reads the same catalog (`Loc.T`), and CI fails on a stale `Messages.g.cs`.
5. **Data-dir paths**: the `~/.astra` layout is defined in three places that must stay in sync:
   `src/Astra.Core/AstraPaths.cs`, `cli/src/lib/paths.ts`, `desktop/src/shared/paths.ts` (`connect/` — `ConnectDir` /
   `connectDir` — is astra-connect's own state; `connect/src/lib/profile.ts` derives it the same way).
6. **Client config take-over** (`Astra.Clients`): preserve the restore invariants — per-keyPath
   original values recorded in `client_config_state`, first-write backups kept permanently plus
   20 rolling backups (`ClientConfigApplier`), restore skips values the user changed (drift).
   `astra-server restore-all` is an offline subcommand that depends on this data.
   Files a client parses as strict JSON are an adapter's `StrictJsonFiles()`; `ClientConfigApplier.Repair` strips their
   comments/trailing commas (`StrictJson`, backed up like any write, no key state), and a later restore must not
   byte-restore the unparseable original (`ReconcileToOriginal` skips that case). Adapter tests
   must use a fake home (`ClientEnvironment`, `tests/Astra.Clients.Tests/TestHome.cs`) — never
   the developer's real client configs.
   Client-specific options (`ClientOptions` in `Astra.Core/Clients`, stored under `extras.options` in
   `clients.extra_json`, no migration): a new option is one `ClientOptionDescriptor` plus its consumer — the adapter
   (scope `config`, also add its key path to `ClientOptions.ConfigKeyPaths` so unsetting/disable restore it) or the
   gateway (scope `gateway`, read via `route.Client.ExtraJson`) — and zh/en `clients.option.<key>[.hint]` keys; the web
   panel renders from the descriptors the server reports on `ClientInfoDto.Options`.
   Per-model protocols: `ClientService.ContextAsync` adds each model's `protocols` hint (`GatewayRouter.PassthroughProtocols`,
   the protocols the gateway passes it through untranslated); an adapter picks with `ClientAdapterBase.ModelProtocols`
   (the user's `extras.protocolOverrides`, else the first native one it speaks, else its default). `ClientProtocols.For`
   (`Astra.Core/Clients`) lists what each adapter can write and drives the override validation and the web panel — teaching
   an adapter a protocol means updating it there too.
7. **A new JSON type crossing a boundary**: register it in the owning assembly's
   `JsonSerializerContext` (see Native AOT); the guard test
   (`tests/Astra.Server.IntegrationTests/JsonRegistrationTests.cs`) fails otherwise.
8. **Bun version** (`BunRuntime.Version` + its SHA-256 table, from the release's SHASUMS256.txt) and
   `ci.yml`'s `oven-sh/setup-bun` `bun-version` move together.
9. **Server startup configuration or release packaging**: the container surface is the env vars in
   `ServerOptions.ApplyEnvironment` (tests: `ServerOptionsEnvironmentTests`), the `healthcheck`
   subcommand, `Dockerfile` / `compose.yaml` (its `updater` service and the `ASTRA_UPDATER_*` / Watchtower settings and label
   move together with `ContainerUpdater`; tests: `UpdateApiTests`), the `docker` job in `release.yml`, and
   the website's `content/docs/guide/docker.mdx`. Change them together; the job's smoke test expects
   `/api/health`, `/api/auth/status` (`required: true`) and the SPA at `/`. The same image runs `relay`: its
   settings are `RelayOptions` (`ASTRA_RELAY_*`, tests: `RelayCredentialTests`), `healthcheck` falls back to its
   `/readyz` when `/api/health` is a 404, and the `docker` job's relay smoke plus `scripts/relay-smoke.mjs` (build job)
   and the website's `content/docs/guide/relay.mdx` describe it — change those with it.
10. **Plugin market contract**: the registry the website serves (the website repository's `lib/plugin-market/`, routes
    `app/api/plugin-market/**`, document shape in `types.ts`) is parsed by `PluginMarket.Parse`
    (`src/Astra.Plugins/Market/PluginMarket.cs`) and shown by `web/src/api/types.ts` (`MarketListing`,
    `MarketSearchResult`) and `cli/src/commands/plugin.ts` — a field added on one side is added on all of them,
    and the website's `content/docs/advanced/plugin-market.mdx` lists the fields. The client reads only the website's registry
    (default `PluginMarket.DefaultUrl`; `ASTRA_PLUGIN_MARKET` > the `pluginMarketUrl` setting > default) and never
    asks npm or GitHub itself (search goes through the registry's `/search`). The website's `lib/plugin-market/upstream-fallback.json`
    is a copy of `Market/market.json` (the website repository has no `src/`): update both together, in both repositories. A hosted
    package's tarball address and hash come from the registry only (`PluginService.Add` never takes them from the
    caller; the download follows redirects by hand — https only, at most 5 hops — because a GitHub Release asset always
    redirects, and the sha256 from the registry decides whether what arrived is installed), and `PluginSources.MarketPackage` entries update through the market, not npm.
11. **Alert event** (`.plan/alerts-webhooks-token-limits.md`): a descriptor in `AlertEvents.All` and its evaluation in
    `AlertConditions` (`src/Astra.Core/Alerts/AlertContracts.cs`), the observation its subject type reports
    (`AlertEngine.SweepAsync`, `TokenLimiter.Observation`), its zh/en message in `src/Astra.Server/Alerts/AlertMessages.cs`,
    web i18n `alerts.event.<id>[.hint]` (plus `alerts.param.*` / `alerts.choice.*` for new condition fields), and the event
    table in the website's `content/docs/console/notifications.mdx`. The webhook payload shape is a public contract documented there.
12. **cloudflared version** (`CloudflaredRuntime.Version` + its SHA-256 table, from the release assets' digests —
    `gh api repos/cloudflare/cloudflared/releases/tags/<v>`) move together. The asset names `CloudflaredRuntime.Asset`
    returns are also the website mirror's allowlist (`CLOUDFLARED_ASSETS` in the website's `lib/tools-mirror.ts`, served at
    `/api/tools/cloudflared/<version>/<asset>`, cached under `${DATA_DIR}/tools/`): change them together. The remote access page and
    the website's `content/docs/guide/remote-access.mdx` describe what remote requests may reach — keep them in step with
    `SecurityMiddleware`.
13. **Release publishing** pairs a version bump with `release.yml`: the manifest the CLI and
    desktop read (`packages/update-core/src/check.ts`, `manifest.ts`, `DEFAULT_FEED_URL`) is served
    by the website from bytes `release.yml` uploads to `${DATA_DIR}/client-releases/<channel>/`
    through its `app/api/client-releases/` (storage and hashing: the website's `lib/releases.ts`, which
    owns `CLIENT_UPLOAD_TOKEN`). The upload step warns and exits 0 when `DOCS_RELEASE_URL` /
    `DOCS_RELEASE_TOKEN` are unset — a green run with a missing secret publishes nothing to the
    site, so check that step's log rather than assuming a release reached the feed. `release.yml`
    is also **two-phase**: a `main` push whose `cli/package.json` version is already on npm stops
    after the `version` job, so the `build` and `publish` jobs never run in that case.
    Channels: uploads carry `x-astra-channel` (`stable` | `preview`, refused when it disagrees with
    the version), and the `preview` feed offers preview releases plus every stable (`FEED_SOURCES`,
    the website's `lib/releases.ts`). The installers go up before npm, the server-update `latest.json` only
    after npm serves every package it names; the routes serve the newest release that has the file
    asked for. Clients follow the server's `updateChannel` setting (`UpdateChannels`, default
    stable): the server check, the desktop (manifest + DMG feed, `desktop/src/shared/updateChannel.ts`)
    and `astra update` (`--channel` overrides once; the self-update installs the manifest's exact
    version). The version ordering is semver precedence in five places that move together:
    `scripts/release-channel.mjs`, `UpdateCheckService.IsNewer`, `packages/update-core/src/version.ts`,
    the website's `lib/releases.ts` `compareVersions` and `ReleaseVersion` (`src/Astra.Desktop.Core`).
14. **A website docs page or sidebar entry** (in the website repository's `content/docs`): the folder's `meta.json` carries `title`/`description`/
    `icon`/`defaultOpen` and lists its `pages` (with `---[Icon]Name---` separators between
    sub-groups); a new page is added there and, when it belongs to a module, to the root
    `content/docs/meta.json` order as well.
15. **Trace spans** (`.plan/observability.md`): span names are `TraceSpanNames` (`src/Astra.Core/Requests/TraceSpan.cs`),
    recorded by `GatewayPipeline` through `src/Astra.Gateway/Tracing` (`RequestTrace`; the agent links — session, turn,
    parent call — from `TraceKeys` + `TraceLinker`) and written to `trace_spans` with the request row
    (`RequestRepository.InsertBatchAsync`, migration 0017). The names and the attribute keys the read side depends on
    (`http.response.status_code`, `astra.account.id`, `astra.provider.id`, `astra.attempt.retry`, `astra.proxy.*`, `astra.ratelimit.*`,
    `astra.response.*`, `astra.request.cause` / `astra.request.prompt`, the `tool_result` and `tool_call` events, …) are
    also matched by SQL in `TraceRepository` and `RequestRepository.ProviderStatsAsync`, by `/api/traces` (`TraceEndpoints`,
    incl. `ToActivity` behind `/api/traces/activity`) and by the web views (`web/src/components/traces/model.ts`
    `SPAN` and the inspectors): renaming one changes all of them, and the website's `content/docs/console/traces.mdx` lists what is
    recorded. Anything copied from the conversation (tool arguments, prompt, reply) is recorded only while
    `AppSettings.TraceContent` is on (off by default). Upstream requests never carry trace context: `GatewayHttpClients` sets a no-output
    `ActivityHeadersPropagator`, and `UpstreamTraceHeadersTests` checks it with the real handler (the integration
    fixture swaps the handler out, so it cannot).

16. **Install scripts** (the website's `public/install.sh`, `public/install.ps1`): they consume the release feed
    (`<channel>/latest.json`, `releases.json`, `/v/<version>/<file>` names from `canonicalFileName`;
    channel `stable` unless `--preview` / `ASTRA_CHANNEL=preview`), the npm server
    package layout (`bin/astra-server`, companions, `wwwroot/`) and the managed layout `update-core` owns
    (`~/.astra/server/astra-server-<version>`, `install.json` — they preserve its `desktop*` fields). Change
    them together with those, and with the website's `content/docs/guide/install.mdx`, both READMEs and the download page.
17. **Server autostart entries**: `astra autostart` (`cli/src/lib/autostart.ts`) and the settings page's switch
    (`src/Astra.Server/Autostart/AutostartService.cs`, `GET`/`PUT /api/server/autostart`) write the same entries —
    LaunchAgent `io.astra.server`, systemd user unit `astra.service`, Run key value `Astra Server` (the CLI's old
    `schtasks` task is only found and removed) — running `<server> serve --started-by autostart`. Names, paths,
    argv and file formats change in both (`AutostartTests.Entry_formats_match_the_cli` and `cli/test/autostart.test.ts`
    pin the text), plus the website's `content/docs/console/settings.mdx` and `cli/service.mdx`. The desktop app's own login
    item is separate (`desktop/src/shared/loginItem.ts`; Linux uses an XDG autostart entry).
18. **Token provider pools** (GitHub issue #2): `TokenPool` (`src/Astra.Core/Tokens/TokenPool.cs`, stored in
    `tokens.pool_json`, migration 0018) applies to bare-token direct calls only. `TokenService.ApplyPoolAsync` stores it
    canonically — one member is just `provider_id` / `account_id`, two or more also mirror the first member there so an
    older binary still routes; keep that. A new strategy is a `TokenPoolStrategies` constant, its branch in
    `ProviderPoolScheduler` (`Tiers` / `Pick` / `Rest`), the web editor's `POOL_STRATEGIES` and `expectedShares`
    (`web/src/components/TokenPoolEditor.tsx`, which mirrors the scheduler), zh/en `tokens.strategy.<id>[.hint]`, and the
    strategy table in the website's `content/docs/console/tokens.mdx`; what fails over (`ProviderFailover.Classify`) and how long a
    provider cools (`ProviderHealth`) are the failover table there — change them together. In `GatewayPipeline`, while
    another pool attempt may follow, never rewrite the client's guarded tree in place and never re-read the request
    bytes (they are the unredacted original once the privacy guard rewrote the tree): `PrepareAsync` clones instead. A client bound to several providers fails over the same way (issue #28, `AppSettings.ClientProviderFailover`, default on; `PoolRouting.PlanBindingsAsync`; mirrors: `SettingsDto`, `web` settings page, zh/en `settings.clientFailover*`, the website's `content/docs/console/settings.mdx`).
19. **Smart routing** (`.plan/smart-routing.md`): a request for the virtual model (`SmartRoutingSettings.VirtualModel`,
    default `astra-auto`) gets the model of the grade a judge picks. Settings live under their own `settings` key
    `smart_routing` (`SmartRoutingService`, a snapshot like `PrivacyGuardService`; no migration), the judge key is
    `ApiKeyProtected`, and changing the judge's address or dialect without a new key drops it (`SmartRoutingEndpoints.Apply`).
    The judge is an `IRoutingJudge` per wire dialect (`src/Astra.Gateway/Routing`, registered in `RoutingJudges.Register`);
    a new dialect is a class, a `JudgeProtocols` constant, the web `PRESETS` and `smartRouting.judge.protocol.<id>[.hint]`
    keys, the table in the website's `content/docs/console/smart-routing.mdx` and its tests with golden fixtures
    (`tests/Astra.Gateway.Tests/Fixtures/routing`). A dialect posts through `JudgeHttp.PostAsync`, which uses the judge's
    own long-lived HTTP/2 client (`GatewayHttpClients.ForJudge`) and gives a call that must connect first
    `JudgeEndpoint.ConnectAllowance` more — never `GatewayHttpClients.For`, whose two-minute pool made nearly every judgement
    a cold one that missed its 2 s deadline. The `openai` dialect is a draft built from LiteLLM's description of
    OpenAI's format — check it against OpenAI's own reference before relying on it. The pipeline seam is right after the
    `gateway.resolve` span starts: it sets `GatewayRoute.Routed`, which `ClientModelFor` honours — never rewrite
    `body["model"]` (see `upstreamDirty` in `.agents/codemap/flows/gateway-request.md`). The virtual model also has to be
    offered (or refused) by `GatewayAuxiliary.ListModelsAsync` / `CountTokensAsync` and `ClientService.ModelsAsync` /
    `ContextAsync`. A grade names its provider (`RoutingGrade.ProviderId`; one saved without gets the first provider serving
    its model), and its requests go there (`GatewayRouter.GradeTargetAsync` / `WithTarget`): a token that allows any client
    may use any grade's provider, a token limited to some clients only its own targets — anything else would let the
    virtual model carry a limited token past its reach; a grade the caller cannot use gives way (`AdjustedFrom`), and why is
    a `GradeProblems` code (`GatewayRouter.GradeUseAsync`) — each has zh/en `smartRouting.unusable.<code>[.fix]` and a row in
    the docs page's reasons table. A decision
    is `RoutingDecision` (`astra.route.*` attributes on the `gateway.resolve` span — no new span name, so linked update 15 is
    not touched) and, for the request log's mark, `RoutingReport` in `requests.routing_json` (migration 0020; the
    request DTOs' `routing`). It names the grade's model, so the token self-service views never show it. The zh/en
    `smartRouting.*` keys include one `smartRouting.problem.<code>`
    per `SmartRoutingValidator.Codes` constant (the console turns a refusal's `details.problems[].code` into its own words),
    and one `smartRouting.failure.<reason>` plus `smartRouting.recent.hint.<reason>` per fallback reason the status
    reports (`RoutingDecision.FallbackReason`, counted by `RoutingActivity`). The judge only ever reads text the privacy
    guard has already seen (`AskExtractor` works on the guarded body).

20. **Employee onboarding (`astra-connect`)** (`.plan/enterprise-connect.md`): `packages/client-config` is a port of
    `src/Astra.Clients` — its editors (`src/editing`), `ClientConfigApplier` (`src/applier.ts`), adapter base, the
    `Astra.Core/Clients` domain types (`src/domain`) and all 28 built-in adapters (`src/adapters`) — and must produce the
    same bytes. The guard is the shared golden cases in `tests/fixtures/client-config/<kind>/<case>/` (`case.json` +
    `home/`; `expected/` is generated): `GoldenClientConfigTests` runs the C# adapters over them (regenerate with
    `ASTRA_UPDATE_FIXTURES=1`, narrow with `ASTRA_FIXTURE_FILTER=<kind>/`), `packages/client-config/test/golden.test.ts`
    runs the TS ones. So a change to an adapter, `ClientConfigApplier`, an editor, `ClientKinds` / `ClientProtocols` /
    `ClientOptions` / `ClaudeCodeModels` changes C#, TS, the cases and their `expected/` together — a green C# run with a
    red TS run means the port is behind. A new client adapter needs its TS adapter, a line in its `adapters/group-N.ts`
    and cases (the coverage test names what is missing). The server side is `GET /v1/astra/connect-context`
    (`KeyInfoEndpoints.ConnectContextAsync`: the token's name and the models it can call, in the shape of the "models" extra;
    token self-service rules apply — no provider, account or upstream model, `KeySelfServiceTests` asserts it). What
    `astra-connect` writes into a client is the **bare token**: a client-suffixed key would need that client enabled and bound
    on the server. Keys never go on argv (`ASTRA_API_KEY` / `--key-stdin` / masked prompt); `connect` is published by
    `release.yml` with the other packages (before `@aidotnet/astra-gate`, whose presence marks a finished release) and
    versioned by `sync-versions.mjs`. Docs: the website's `content/docs/cli/connect.mdx`; the console's token row has the
    "copy join command" button (zh/en `tokens.copyJoin` / `tokens.joinCopied`).

21. **The pipeline's host contracts** (`src/Astra.Gateway/Pipeline/PipelineContracts.cs`): `GatewayPipeline` has two hosts —
    the server (`AstraApp`, SQLite-backed services registered behind the contracts) and the relay (`RelayRuntime`, per
    request). A new dependency of the pipeline is either a contract both hosts answer (`IGatewayRouter`,
    `IUpstreamAuthResolver`, `IEffectiveModelResolver`, `IGatewaySettings`, `IRequestSink`, `ISmartRouter`) or a nullable
    optional feature the relay passes as null (privacy guard, debug capture, token caps, provider pools, middleware,
    plugin providers) — never a storage-backed service taken directly. What a template's API reads from the caller is
    template data both hosts honour: `settings.client_headers` (`ProviderClientHeaders`), `modelListEndpoint.headers`
    (the server's `ProviderProbe` and the relay's model list), and `variants` (the relay's `x-astra-variant`). The relay
    keeps a template's own `AuthScheme`, so subscription handling applies as on the server; a credential the request
    brought has no `AccountId`, which is how the pipeline tells it from a stored account (never log or refresh it).

22. **Avalonia desktop client** (`.plan/avalonia-client.md`): `Astra.Desktop.Core` ports `desktop/src` (service manager,
    resolver, listener lookup) and `packages/update-core` (feed, staging, swap, `update-state.json` / `install.json`) — the
    CLI, the Electron app and the Avalonia app share `~/.astra`, so the file formats stay byte-compatible and a change to
    one side changes the other (tests read TS-shaped files). A new admin endpoint the desktop needs also moves its DTOs
    into `Astra.Api.Contracts` (linked update 7 applies there) besides linked update 2. The windows are Avalonia's own `Window` (Arc 0.3.2 dropped
    AtomUI; Arc's base theme gives them the overlay layer popups need). The four `TKCode.Arc*`
    packages and Avalonia are pinned exactly in `src/Astra.Desktop/Astra.Desktop.csproj` and move together.
    Updating an **installed Electron client** relies on layouts the old code still reads: the npm desktop package's
    `app/` must satisfy the OLD `findDesktopEntry` heuristic (`scripts/pack-desktop-avalonia.mjs` asserts it and writes
    `astra-desktop.json`; on Linux only the main binary may be executable — never `chmod +x` a companion library), the
    dmg zip must keep bundle id `io.astra.desktop`, `Astra.app` and the same signing team, and the NSIS installer must
    reuse electron-builder's uninstall key and `/S` convention (plan §5).
    `release.yml` ships this client, not the Electron one (stable releases; a preview AOT-builds `src/Astra.Desktop.AwA` instead, linked update 39): it AOT-builds `src/Astra.Desktop`, runs `--smoke`, and
    `scripts/package-desktop.mjs` makes the installers from `src/Astra.Desktop/Packaging/` (Info.plist, entitlements, icons,
    `installer.nsi`, `astra.desktop`) under the Electron app's exact names — `Astra-<ver>-<arch>.dmg` / `.zip` +
    `latest-mac.yml`, `Astra-<ver>-<arch>-setup.exe`, `Astra-<ver>-<x86_64|arm64>.AppImage` — and the executable is renamed
    `Astra` / `Astra.exe` / `astra` (the assembly stays `astra-desktop`: `avares://astra-desktop/` URIs depend on it). Keep
    those names: old clients, the website's upload and download routes and existing shortcuts all match on them.
    The Avalonia app updates itself from the same files: `DesktopReleaseFeed` (`src/Astra.Desktop.Core/Update`) picks them out
    of `<feed>/<channel>/releases.json` by the upload step's `x-astra-platform` / `x-astra-kind` tags (`darwin|win32|linux-arm64|x64`,
    `zip|exe|appimage`) and their sha256, so those tags, the zip's layout (one `Astra.app`) and `installer.nsi`'s
    `/S --updated --force-run` and `Uninstall Astra.exe` are a contract with installed apps too.

23. **Provider-qualified model ids** (GitHub issue #21): `AppSettings.ProviderQualifiedModels` / `ModelProviderSeparator` / `ModelQualifyScope`
    (default off, `@`, `shared` = only ids two or more of the caller's providers serve carry the alias; `all` = every id) and the provider's `settings.alias` (no migration; `ProviderEndpoints.Validate` checks it) make a model id `model@alias`
    (`ModelQualifier`, `Astra.Core/Routing`). The split happens at the routing seam (`QualifiedModelRouting.ApplyAsync`, through
    `GatewayRoute.Routed`, never `body["model"]`) and only among the caller's own targets; every list a client sees must pass the same
    qualifier (`ClientRouting.ListModelsAsync`, `GatewayAuxiliary`, `ClientService`, `KeyInfoEndpoints.ConnectContextAsync`), and
    turning the setting on or off re-syncs enabled clients' model lists (`PATCH /api/settings` in `RequestEndpoints.cs` → `ClientService.SyncModelListsAsync`).
    Mirrors: `SettingsDto`, `web/src/api/types.ts` (`Settings`, `Provider.settings.alias`), the web settings/provider pages and
    zh/en `settings.qualifiedModels.*` / `providers.alias.*` keys (+ `gen-desktop-i18n`), the Avalonia `ModelSettingsView` and
    `ModelsTab`, and the website's `content/docs/console/settings.mdx` / `providers.mdx`.

24. **Join links / unified gateway** (the desktop's "connect to a unified gateway"): the server issues one-time codes for a token
    (`token_invites`, migration 0021; `TokenInviteService`, admin `POST|GET /api/tokens/{id}/invites`, `DELETE …/{inviteId}`) and
    `POST /v1/astra/join/exchange` (public, per-IP rate limited, `JoinEndpoints`) hands a live code's token key over exactly once.
    Only the code's SHA-256 is stored, a code is dead once used, expired or revoked, and a disabled token consumes nothing. The link is
    `astra://join?gateway=…&token=…` and never holds a key. On the employee's machine `ConnectService` (`/api/connect/{status,join,apply,leave}`)
    exchanges the code (or checks a typed key), keeps the gateway as a provider marked `settings.unified_gateway` (all four protocols,
    bearer, models from `/v1/astra/connect-context`) and binds clients through the normal enable flow, so a client config holds only a
    local token and the gateway key stays encrypted in the local database. `ConnectService.ApplyAsync` puts the gateway first and the
    client's previous providers behind it; `LeaveAsync` removes it from every client (a client with nothing else is disabled). Mirrors:
    `Astra.Api.Contracts` (`TokenInvite*Dto`, `JoinExchangeDto`, `Connect*Dto`), `web/src/api` (`useTokenInvites` …) and
    `web/src/components/JoinLinkSheet.tsx`, `Astra.Desktop.Core/Connect` (`JoinLink`, `JoinLinkInbox`, `ConnectApi`), the Clients page
    (`ConnectSheets`, `ConnectBanner`), `SingleInstance`'s `open` message (a second launch forwards the link) and the OS registration of the
    `astra` scheme in `src/Astra.Desktop/Packaging/` (`Info.plist`, `installer.nsi`, `astra.desktop`) — that registration is a contract
    with installed apps, like the other packaging names (linked update 22). `astra-connect` (npx) is separate and unchanged: it still writes
    the bare key into clients (linked update 20); the two paths must not manage the same client at once.

25. **MCP gateway** (GitHub issue #29, `.plan/mcp-gateway.md`): `/mcp` (all servers a token is bound to, tool names `<slug>__<tool>`) and
    `/mcp/{slug}` (one server, unprefixed) are `Astra.Gateway/Http/McpGatewayEndpoints.cs`; the upstream side is `Astra.Gateway/Mcp` on the official
    `ModelContextProtocol.Core` SDK (era detection, initialize sessions, OAuth client — keep the package out of `Astra.Core`). Both protocol eras
    are served and spoken, always statelessly: modern 2026-07-28 (per-request `_meta` and `MCP-Protocol-Version` / `Mcp-Method` / `Mcp-Name`
    headers checked against the body) and legacy Streamable HTTP (`initialize` without a session id); the deprecated HTTP+SSE transport is not
    served, and replies are JSON, never SSE. Storage is migration 0022 (`mcp_servers`, `mcp_oauth`, `mcp_calls`, `tokens.mcp_json`;
    `McpRepository`); static header values and OAuth tokens go through `ISecretProtector` and are never returned, logged or put in a DTO; a
    server's tool-call failures never name its address. Rules to keep: the token is read from `Authorization: Bearer` / `x-api-key` only (never
    the query string); an unlisted browser `Origin` is a 403 (`AppSettings.McpGateway`, off by default, 404 while off); a token reaches no MCP
    server until `tokens.mcp_json` binds it (`PATCH /api/tokens/{id}` `mcpServers`), and an unbound tool looks exactly like an unknown one;
    creating, changing, testing or authorizing a server is local-origin only (it makes Astra connect to an address of the admin's choosing) unless `AppSettings.McpGateway.AllowRemoteAdmin` (default off, issue #40: a Docker host or LAN browser) lets a signed-in admin session from another machine do it — the client apply and own-server writes below stay local either way; the
    data plane never starts an interactive OAuth flow and never even connects to an OAuth server that holds no tokens (the SDK would register a
    client at the authorization server first); one OAuth identity is shared by every token bound to the server; a tool call that may have had
    its effect is never retried. The callback is `GET /api/mcp/oauth/callback` (`McpOAuthService`: single-use in-memory `state`, `iss` checked by
    the SDK before the code is spent). Calls are logged to `mcp_calls` (who, tool, duration, outcome — no arguments, no results; not the request
    log, so linked update 15 is untouched). Mirrors (a change to the admin API moves them together): `Astra.Api.Contracts/McpDtos.cs` (+ `TokenDto.McpServers`; the
    server DTO's `OAuth` is pinned to the JSON name `oauth`), `web/src/api` (`useMcp*`) and `types.ts`, the web page `McpGateway.tsx` and the
    token settings sheet's MCP choice, the Avalonia page (`Pages/Mcp`, `Components/Mcp/McpServerSheet.cs`, `Astra.Desktop.Core/Mcp/McpApi.cs`,
    `TokenSettingsDraft.McpServers`, route `AppRoute.Mcp`), zh/en `mcp.*` / `nav.mcp` / `tokens.mcp*` keys (+ `gen-desktop-i18n`), the UI fixtures
    (`scripts/visual/gen-fixtures.mjs`: `/api/mcp/*`, `mcpServers` on a token) and the website's `content/docs/console/mcp.mdx` (linked update 14). The
    "Apply to clients" (issue #34, `.plan/client-mcp-apply.md`): `ClientMcpApplier` (`src/Astra.Clients/Config`, a class of its own — no adapter, so no TS port or golden cases) writes `mcpServers.astra` into Claude Code's `.claude.json` (`CLAUDE_CONFIG_DIR`) and `[mcp_servers.astra]` into Codex's `config.toml` through `ClientConfigApplier`, under the state kind `<kind>-mcp`, so it is independent of the client's take-over (disabling that leaves it; `Commands.RestoreAllAsync` removes it). A foreign `astra` entry is never overwritten. `ClientMcpService` / `ClientMcpEndpoints` (`/api/clients/mcp`, `/api/clients/{kind}/mcp`; writes local-origin only) write the token's key server-side and never return it. Mirrors: `Astra.Api.Contracts/ClientMcpDtos.cs`, `web/src/api` (`useClientMcp` …) and `components/ClientMcpEntries.tsx`, zh/en `mcp.clients.*`, `mcp.mdx`; the Avalonia mirror is `Astra.Desktop/Components/Mcp/ClientMcpPanel.cs` + `Astra.Desktop.Core/Mcp/ClientMcpApi.cs`. Tests: `ClientMcpApplierTests`, `ClientMcpApiTests`.
    **Own MCP servers** (issue #34): the user's `npx` / `uvx` stdio servers and remote http addresses are defined once in `mcp_local_servers` (migration 0025,
    `LocalMcpServer`, `McpLocalRepository`; `env_enc` / `headers_enc` through `ISecretProtector`) and `LocalMcpService` / `LocalMcpEndpoints` (`/api/mcp/local`; writes
    local-origin only) write them into the MCP list of Claude Code, Codex, Gemini CLI, Qwen Code and OpenCode through `ClientMcpServerApplier` (`src/Astra.Clients/Config`,
    state kind `<kind>-mcpx`; each client's file, key and entry shape are in `McpClientTargets` — no adapter, so no TS port or golden cases) with the gateway entry's rules:
    a foreign same-name entry is never overwritten, a drifted one only with force, `restore-all` removes them. **Astra never runs the command and never proxies the remote
    address** (the gateway stays http-only); "which clients get it" is `clients_json`. A name is `[a-z0-9][a-z0-9_-]{0,31}` and not `astra`. Env / header values never leave the
    server (the DTO has names only). Import (`GET|POST /api/mcp/local/import`): `McpClientTargets.ReadEntries` lists what a client already has that Astra did not write
    (SSE, Codex env-var headers etc. are shown but not importable); `ClientMcpServerApplier.Adopt` removes the entry and writes it again as Astra's own, so the user's original is
    the recorded original and removing it later puts it back. Servers can also be written into a project's own MCP file (linked update 37). Adding a client = its row in `McpClientTargets` (file, container, entry + parse), the DTO docs, `mcp.mdx` and tests
    (verify its MCP format against its docs first). Mirrors: `Astra.Api.Contracts/LocalMcpDtos.cs`, `web/src/api` (`useLocalMcp*`) and `LocalMcpServers.tsx`, zh/en `mcp.local.*`
    (+ `gen-desktop-i18n`), the Avalonia MCP page (`Components/Mcp/LocalMcp*.cs`, `Astra.Desktop.Core/Mcp/LocalMcpDraft.cs`), the website's `mcp.mdx`. Tests: `ClientMcpServerApplierTests`, `LocalMcpApiTests`, web `local-mcp*.test`.
    nav entry is not in `NavItems.Hideable` yet. Tests: `McpGatewayTests`, `McpAdminApiTests`, `McpOAuthTests` (real SDK servers on `TestServer`, `McpFixture`), `McpRepositoryTests`.

26. **Resource library: Skills** (`.plan/resources-library.md`, `.agents/codemap/flows/skill-library.md`): Skills live once in
    `~/.astra/library/skills/<name>` and a client's Skills directory holds a **link** into it (symlink → Windows junction → copy
    marked `.astra-managed`); switching a client off removes only the link. `library_placements` (migration 0023) is the ownership
    ledger: Astra removes only what the ledger lists and is still its own (a link into the library, or a copy with an unchanged hash)
    — never a user's same-named directory or a link they repointed, never recursively through a link (`FsLinks.RemoveLink`).
    The engine is `Astra.Clients/Library/SkillLibrary`; **which clients and where** is the table in `SkillPlaces` (not an adapter
    method, so no golden cases and no TS port — linked update 20 does not apply). A client that reads the shared `~/.agents/skills`
    gets its link there, so switching it off needs confirmation when others read it too; migration links back in place, never into
    the shared directory; every destructive step backs up to `~/.astra/backups/library/` first (last 30 kept). Installing (a path or
    a Git address — `SkillGit` refuses `-`/`transport::` addresses and credentials in the URL) is local-origin only, like the MCP
    server admin. `restore-all` gives every Skill back and exits 3 when one could not be; `astra uninstall --purge` then keeps `~/.astra`.
    Mirrors: `Astra.Api.Contracts/LibraryDtos.cs`, `web/src/api` (`useSkillLibrary` …) and `types.ts`, `web/src/pages/SkillsPage.tsx` +
    `components/skills`, the Avalonia page (`Pages/Skills`, `Components/Skills`, `Astra.Desktop.Core/Library/SkillsApi.cs`, route `AppRoute.Skills`,
    sidebar group `nav.group.resources` in `NavTable`), zh/en `skills.*` / `nav.skills` / `nav.group.resources` (+ `gen-desktop-i18n`), the UI fixtures
    (`scripts/visual/gen-fixtures.mjs`: `/api/library/skills`), the website's `content/docs/console/skills.mdx` (linked update 14). `~/.astra/library` is a path in
    linked update 5 (`libraryDir` in the CLI and desktop). Instructions, sub-agents, commands, hooks and environment variables, project scope, updates, market and router are linked update 37. Tests: `SkillLibraryTests` (+ `SkillGitTests`), `LibraryRepositoryTests`,
    `LibraryApiTests`, `SkillsLogicTests`, `SkillsPageTests`.

27. **v2 plugins** (`design/plugin-v2/`): the component vocabulary is `src/Astra.Plugins/V2/Ui/components.json` — a
    component or prop changes it, `UiTree` normalization, both renderers (`web/src/plugin-ui/render.tsx` / `widgets.tsx` and
    `src/Astra.Desktop/PluginUi/UiRender.cs`), the shared fixtures, and the SDK (`node packages/plugin-sdk/scripts/gen.mjs`
    regenerates its copies and `components.g.d.ts`; its `test` fails while they are stale). A permission is a constant in
    `PluginPermissions` (+ `Fixed`), its check in `HostCalls` or the hook's `Can*`, zh/en `pluginUi.perm.<p>`, the SDK
    validator (`bin/astra-plugin.mjs` `FIXED`) and the table in the website's `content/docs/plugin-dev/index.mdx`; an extension
    point is an `ExtensionPoint` in `ExtensionPoints.All`, the same validator and that page; a slot or menu name
    (`SlotNames` / `MenuNames`) also needs its place in both shells (slots: `PluginSlot` / `PluginShell.Slot`; menus:
    `usePluginMenuItems` or `PluginMenu` in `web/src/plugin-ui/menus.tsx` / `PluginShell.AddMenuEntries` or `PluginShell.Menu`;
    `command.palette` is accepted but shown nowhere yet — neither shell has a palette). Storage is migration 0024 (`plugin_kv`, `plugin_secrets`,
    `plugin_grants`, `plugin_activity`, `plugin_successor_dismissals`; `PluginDataRepository`). The UI scene set
    `tests/fixtures/plugin-ui/` (and its bundle `src/Astra.Plugins/V2/Ui/scenes.json`, served at `/api/plugins/v2/ui/scenes` for
    the component gallery) is generated by `node scripts/plugin-ui/gen-scenes.mjs` and the component reference pages under
    the website's `content/docs/plugin-dev/components/` by `node scripts/plugin-ui/gen-docs.mjs` (it writes into the website
    repository: `$ASTRA_WEB_DIR`, default `../astra-gate-web`, and fails when that is missing) — rerun both after a component or prop
    change (`--check` verifies; `UiGalleryTests` fails on a scene the normalizer warns about); the desktop captures the scenes as
    `plugin-ui__*` (`Scenes.PluginUi.cs`; every state only with `ASTRA_VISUAL_PLUGIN_UI=all`) and `scripts/visual/steps/plugin-ui.mjs`
    mirrors them on the web. The SDK's `src/validate-tree.mjs` copies the normalizer's rules: change it with `UiTree`.
    Dev tools: a v2 plugin installed from a folder is a dev plugin (`PluginSources.Path`; mounting one is local-origin only):
    `PluginV2Host` watches its folder and reloads it keeping open views' state (`UiSessions.ReloadAsync`), its sessions answer
    `/ui/sessions/{id}/inspect` (the inspector), and `POST /api/plugins/v2/{id}/test` (`astra plugin test`, local only) runs its
    `test/**/*.test.js` in an isolated host (`PluginV2TestRunner`; in-sandbox `vitest.js` / `testing.js`, the boot's `test` context).
    The sandbox's missing web globals (`TextEncoder`/`TextDecoder`, `atob`/`btoa`, `URL`/`URLSearchParams`, `structuredClone`, …) are `V2/Runtime/globals.js`, and `crypto` / `encoding` are `V2/Runtime/CryptoCalls.cs` (pure computation, no permission, hook-callable); a change to either mirrors into the SDK harness (`packages/plugin-sdk/runtime/node-crypto.mjs`, `index.d.ts`) and `design/plugin-v2/02` §11, with the same known-answer vectors in `PluginV2SandboxTests` and `plugin-sdk/test/crypto.test.ts`. `http.fetch` takes `redirect` and hands back `setCookies`; `cookie` / `authorization` never cross origins (02 §5); it goes through `SystemProxy.Dynamic` like the gateway, and the private-address check lets the hop to that proxy through (`PluginV2HostServices.IsProxyHop`).
    A host event (`PluginV2Host.HostEvents`) is its publisher (`PluginEventSink`, `PluginDataEvents` on the repositories' `Changed`, `AlertEngine.Fired`, `SettingsService.Changed` — wired in `AstraApp`), its payload type in the SDK's `index.d.ts`, the SDK validator's `HOST_EVENT_PERMISSION` when it needs a `data.*` permission, and the event table in the website's `plugin-dev/api.mdx`; `data.requests.*` rows and `request.completed` are `PluginRequestRows`, a plugin contract of their own (never the admin DTOs). `env.locale` / `timeZone` / `utcOffsetMinutes` are Astra's language and usage time zone (`IPluginV2Services.Locale` / `UsageZone`); jobs and events translate with `env.locale`. What to build next: `design/plugin-v2/09`.
    2.1 (`design/plugin-v2/08-2.1-providers-clients.md`): `providers` become rows `plugin2-<plugin>-<provider>` (`PluginV2ProviderSync`;
    v1's `PluginProviderSync` touches only `plugin-` rows) with `AuthScheme = plugin` and `settings.plugin.v2`, so the gateway's
    plugin transport (`PluginFetchHandler`) hands their requests to `V2ProviderTransport` (the plugin's prepare, the host sends) and
    the pipeline's 401 path asks the plugin's refresh (`GatewayPipeline.V2PluginOf`); `clients` reach the client layer through
    `V2AgentCatalog` (the registered `IAgentPluginCatalog`), so writes stay `PluginClientAdapter` → `ClientConfigApplier`;
    `ui.flows` are views the shells open in a sheet (a v2 provider's sign-in). A provider whose upstream reply is not a wire format the gateway decodes declares `reply: { framing, output }` and registers `transformResponse { start, frame, end, dispose }`: the host frames the reply (`V2/Reply/FrameReaders.cs`: sse / ndjson / json / aws-eventstream / connect) and `V2ReplyTransform` calls the plugin per frame and re-encodes as SSE or one JSON body; a frame's `{ $end: true }` stops reading and closes the upstream, and `prepare` may return a byte body (`bodyBase64` over the bridge) and a `state` the reply starts with — Cursor's bidirectional Run rests on these (08 §2.2; the manifest check is `ProvidersPoint`, the SDK's `validate` and `runResponse` mirror it). The admin surface is
    `/api/plugins/v2/**` (`src/Astra.Server/PluginsV2`), mirrored by `Astra.Api.Contracts/PluginV2Dtos.cs`, `web/src/api`
    (`usePluginV2`, `useGrantPluginV2` …), `Astra.Desktop.Core/Plugins/V2/PluginV2Api.cs` and `cli/src/commands/plugin.ts`. The market lists v2
    plugins in their own `pluginsV2` array (never `plugins`, so an older Astra never installs one as v1): `PluginMarket.ToV2Listing`,
    the website's `lib/plugin-market` (`toV2`, `metaFromAstraManifest`, `readManifests`), and linked update 10 applies.

28. **Privacy guard** (`.agents/codemap/flows/privacy-redaction.md`; ported in part from magpie's `internal/redact`, MIT): a masked value
    becomes `{{KIND_xxxxxxxx}}` (`PlaceholderMint`, `Astra.Core/Privacy`): KIND is the category upper-cased and the 8 base32 digits are an HMAC of
    category and value under a per-install key — so one value is **one placeholder in every request** (the prompt cache and the model's view of
    the conversation stay stable). The key is a settings row `privacy_placeholder_key` kept through `ISecretProtector` (`PrivacyGuardService.LoadAsync`;
    a key that cannot be unprotected is replaced, nothing else breaks); never store or log a value, only its placeholder. Values masked once are
    remembered **in memory only** (bounded, FIFO, ≥ 6 chars) and masked wherever they show up later while their category is still on `redact`
    (`PlaceholderMint.Remember` / `PrivacyDetector.ApplyKnown`; the clean-string cache is keyed by the mint's generation). A dry run
    (`PrivacyGuardService.DryRun`) uses the real mint but remembers nothing. Restoring is protocol-aware: `PrivacyStreamRestorer` handles streamed
    frames of all four wire protocols (text and tool-call argument deltas per channel, `ChunkRestorer` holding only a tail that is still a placeholder
    prefix, originals JSON-escaped inside argument fragments), `PrivacyGuardService.RestoreJson` whole bodies — a new response writer goes through
    one of them, never a string replace. The guard **fails closed**: a detector / policy error, or an unreadable stored policy, is a 503
    (`GatewayException`, Chinese message) instead of an unmasked request (dry run excepted). A rule is a regex plus an optional `MatchRefiner`
    (checksums and context in `PrivacyChecks`: Luhn, CN ID check digit, IBAN mod 97, SSN ranges, real birthdays, public IPs), a `Group` and
    `Literals` pre-check; `PrivacyCategories.DefaultOff` (`ip`, `home_user`) stay off until a per-category / per-rule action names them. A new
    category is: its rule(s) in `BuiltInRules`, a constant in `PrivacyCategories.BuiltIn`, zh/en `settings.privacy.category.<id>`
    (`PRIVACY_CATEGORY_KEY`, `PrivacyMeta.Categories` in the Avalonia client + `gen-desktop-i18n`), and — when it is default-off — `PRIVACY_DEFAULT_OFF`
    in `web/src/components/PrivacyMeta.tsx` and `PrivacyPolicyLogic.ActionOf`. Emails under example domains (`example.com/.org/.net`, `.test`,
    `.invalid`, `.example`, `localhost`) are never masked.

29. **Broader gateway surface** (magpie parity; `.agents/codemap/flows/gateway-request.md`): beside the four chat protocols and
    images, `GatewayPipeline.HandleForwardedAsync` forwards `/v1/embeddings`, `/v1/rerank` and `/v1/audio/{transcriptions,translations,speech}`
    untranslated (a `ForwardedCall` in `Pipeline/ForwardedCalls.cs` per kind: its request-log protocol id — never an `ApiProtocol` —,
    path, usage reader, reply mode; a new kind is one more `ForwardedCall`, its route in `MapGatewayEndpoints` and, where the relay should
    serve it, in `RelayApp`; embeddings stay raw-relayed there). `GET /v1/responses` with an upgrade is the Responses WebSocket (Codex's
    mode: `Http/ResponsesSocket.cs`, `UseWebSockets()` in `AstraApp`) and `/ollama/api/*` the Ollama face (`Http/OllamaEndpoints.cs`):
    both serve each turn as the HTTP request it stands for through `InternalCall`, so token, caps, routing, failover, request log and
    bill are the HTTP route's own — keep it so, never call a service directly from them. The Ollama routes sit under `/ollama`, not
    `/api`: `/api` is the admin API's namespace and `SecurityMiddleware` guards it (admin header, session); `/ollama` is a gateway
    path like `/v1` (Host allowlist, token off this machine). The WebSocket refuses a request with a foreign `Origin` and an
    unauthenticated off-machine caller before the upgrade. `/v1/astra/native/{provider}/{path}` (`GatewayPipeline.Native.cs`) forwards a
    provider's own API: only providers the token routes to, API-key schemes only, the provider's own origin + `NativePath`-checked path
    (never a request-named address), the caller's credentials never forwarded, tokens with cost / token budgets refused. Docs: the
    website's `content/docs/guide/` gateway pages and `content/docs/cli`/client pages that list gateway paths.

30. **Display currency and the context-window view** (magpie-parity, MIT): money is still USD nanodollars everywhere stored and sent;
    `AppSettings.DisplayCurrency` + `CurrencyRates` (code → units per 1 USD, decimal strings, **entered by the user — Astra makes no
    network request for exchange rates**; no migration) only change how it reads. `Astra.Core/Currency/DisplayCurrency.cs` (`Currencies`
    catalog, `Resolve`, `Validate`: a display currency needs a rate; `PATCH /api/settings` `displayCurrency` / `currencyRates` revert both
    on an invalid pair) has two mirrors that read it per shell: the web's `lib/currency.ts` (`formatUsd` / `formatUsdAxis` / `formatCostShort`
    delegate to it; `DisplayCurrencyProvider` keeps it in step with the settings and re-mounts the pages) and
    `Astra.Desktop.Core/Currency/DisplayMoney.cs` (set by `SettingsStore`; `StatsFormat` / `TraceFormat` / `ProviderFormat` / `PriceFormat` /
    `TrayMath` / `AccountRules` read it; the shell redraws the page on a change). A new money formatter goes through those, never a literal
    `"$"`. Typed money (token cost limits) is entered in the display currency and saved as USD with the USD equivalent shown
    (`TokensPage` `BudgetsEditor`, `BudgetRules.UsdLimit`); unit prices are shown (`formatUnitPrice`, `PriceFormat.UnitPrice`) and typed in the display currency too (web `PriceInput`, Avalonia `PricingUi.Price` / `PriceCurrency`: decimal conversion, the USD value beside the box) but the pricing JSON stays USD; provider quota amounts (their own currency),
    gateway error text, token self-service views and webhook payload fields stay USD — only the alert message *text* reads in the display
    currency (`AlertMessages.Format`'s `currency`). **Context window**: `requests.context_json` (migration 0026, `ContextReport`: the effective
    model's window / max output at request time + `ContextShares`, an estimate of system / tools / history / latest turn from the client's body,
    `Gateway/Tracing/ContextEstimator`, characters not tokens; set in `GatewayPipeline` next to `SystemModelId`) becomes `ContextUsageDto`
    (`RequestEndpoints.ContextOf`: fill = `TotalInputTokens` / window, parts scaled to the reported input) on the admin request summary and detail
    only — never the token-holder views. Mirrors: `web/src/lib/context.ts` + `components/ContextFill.tsx` (requests column and detail),
    `Astra.Desktop.Core/Requests/ContextPresentation.cs` + `RequestTable` / `ContextSectionView`, zh/en `context.*`, `settings.currency.*`,
    `requests.col.context`, `tokens.limitUsdEquivalent` (+ `gen-desktop-i18n`), and the website's `settings.mdx` / `requests` docs.

31. **Profiles and model shortlists** (magpie parity: `magpie save` / `use`, `visible`; MIT): a profile (`ClientProfile`, `Astra.Core/Clients`) is a
    named snapshot of every client that has a row or bindings — enabled flag, providers + account pins in order, model, token, extras (options,
    protocol overrides, Claude Code slots, the shortlist; without the regenerated `plugin` descriptor and, for `HasModelList` clients, the generated
    `models` list, but Claude Code's `models` slots stay). Stored as one document under the `settings` key `client_profiles` (`ClientProfiles`; a
    handful of whole-document edits with the active marker, so no table / migration), by `ProfileService`; `/api/profiles` (`ProfileEndpoints`:
    CRUD, `GET …/preview`, `POST …/apply`, `GET /summary` for the tray; `{id}` also takes the name). **Applying never writes a client file
    itself**: `ClientService.RunProfileAsync` (`ClientService.Profiles.cs`) resolves each entry (unknown / unavailable / not detected client →
    skipped; missing or disabled providers, missing accounts and unusable tokens dropped and reported in `ProfilePlanDto.Dropped`; an enabled
    entry with no provider left disables the client) and then runs the same `EnableCoreAsync` / `DisableCoreAsync` the endpoints use, in one
    `MutateAsync`, so originals, backups and drift handling hold; a client the profile does not list is left alone. "Active" is `ActiveId`
    (set by save / overwrite / a failure-free apply); "drifted" is `ProfileDriftedAsync` (stored state, never file reads). The **shortlist** is
    `extras.modelShortlist` (`ModelShortlist`, `PUT /api/clients/{kind}/shortlist`, `GET …/models?all=true` for the editor): applied in
    `GatewayAuxiliary.ModelListAsync` / `ListRoutableAsync` (what `/v1/models` answers that client, qualified ids as listed), in
    `ClientService.ModelsAsync` and in the `extras.models` list `ContextAsync` builds for `HasModelList` clients (so no adapter, TS port or golden
    case changes — linked update 20 does not apply); an enable that sends extras without the key keeps the stored shortlist; setting it re-syncs an
    enabled client's model list. Mirrors: `Astra.Api.Contracts/ProfileDtos.cs`, `web/src/api` (`useProfiles` …, `useSetShortlist`) and
    `components/ProfilesBar.tsx` / `ClientShortlistGroup.tsx`, `astra profile save|use|list|rm` and `astra client use|shortlist`
    (`cli/src/commands/admin.ts`), the Avalonia `ProfilesApi`, `Components/Clients/ProfileSheets.cs` / `ClientShortlistGroup.cs`, the tray's
    "Profiles" submenu (`TrayProfile`, `TrayMenuVerb.ApplyProfile`), zh/en `profiles.*` / `clients.shortlist.*` (+ `gen-desktop-i18n`), and the
    website's `content/docs/console/clients.mdx` + `cli` pages. Tests: `ProfileApiTests`, `tray` / `ClientExtrasTests`, `cli/test/profile.test.ts`.

32. **Cloud providers: Amazon Bedrock, Google Vertex AI, Azure** (magpie parity, `.agents/memory/cloud-provider-auth.md`): three auth schemes
    beyond a key in a header — `AuthSchemes.ApiKeyHeader` (`api-key`, Azure), `AwsSigV4` (`aws-sigv4`) and `GcpServiceAccount`
    (`gcp-service-account`). The last two keep a **JSON document in the one encrypted secret** (`ProviderEndpoints` →
    `CloudSecrets.Normalize` checks and compacts it on write, `Mask` shows only the access key id head/tail or the service account's address;
    the DTO's `apiKey` stays the one write-only string). SigV4 is hand-written (`Astra.Providers/Cloud/AwsSigV4.cs`, known-answer tests from
    AWS's suite; region and service come from the endpoint host or `settings.aws.region` / `service`, signed headers `host;x-amz-date[;x-amz-security-token]`):
    `UpstreamAuth.Aws` rides on the request as an option and `GatewayPipeline.SendAsync`'s `Build` signs once the body is final. Vertex trades
    the key file for an access token (`GoogleAccessTokens`, RS256 JWT, cached, renewed 5 min early; `token_uri` must be at googleapis.com) that
    the resolver hands out as a plain Bearer. `Astra.Gateway/Pipeline/CloudProviders.cs` holds the rest: which protocol serves a model
    (`ProtocolsFor`, used by `ProviderProbe.ResolveAsync`, `RelayRuntime` and `PlanModelsAsync`; Bedrock = Claude on `/anthropic`, closed GPT on
    Responses, the rest on chat completions; Vertex = `claude-*` on rawPredict, `publisher/model` on the project's OpenAI-compatible chat, the rest on
    generateContent), the Vertex address (`settings.vertex.{project,location}` in the path, host by location) and Anthropic's Vertex body
    (model out, `anthropic_version: vertex-2023-10-16` in). Bedrock goes through its OpenAI- and Anthropic-compatible runtime/Mantle endpoints — **no
    Converse codec** (not built; plan a fifth protocol only if a model needs it). Count-tokens for these two is estimated locally. Endpoints are
    pinned (`CloudSecrets.ValidateSettings`): a service account's token goes only to `*.googleapis.com`, an IAM signature only to `*.amazonaws.com` /
    `*.api.aws`. The relay refuses `aws-sigv4` / `gcp-service-account` templates at startup (`RelayTarget.Create`; a Bedrock API key template works).
    Switching between the Bedrock templates drops the stored key (it cannot carry over). Mirrors: `web/src/components/CloudCredentials.tsx` (wizard +
    the API-key tab), `Astra.Desktop.Core/Providers/CloudCredentials.cs` + `Astra.Desktop/Components/Providers/CloudCredentialFields.cs` (wizard +
    `ApiKeyTab`), `AUTH_OPTIONS` / `ProviderProtocols.AuthOptions`, `AuthScheme` in `web/src/api/types.ts`, zh/en `providers.cloud.*`. The template catalog
    grew by 35 templates (plans and regions are `variants`, which may only use protocols their template's base has — `ProviderTemplateCatalogTests`);
    a template icon id needs a lobehub mark in `web/src/components/icons.tsx` **and** `BrandCatalog.ProviderAvatar` (+ `gen-desktop-brand-icons.mjs`'s `names`), or
    an entry in `icons.test.tsx`'s `MONOGRAM_ICONS`; the website's `sync-catalog.mjs` copies the catalog. Tests: `AwsSigV4Tests`, `GoogleAccessTokensTests`,
    `CloudProvidersTests`, `CloudProviderGatewayTests`, `CloudProviderApiTests`, `CloudCredentialsTests`, web `cloud-credentials.test`.

33. **Several API keys per provider** (magpie parity, `.agents/memory/magpie-parity-2026-11.md`): an API-key provider (`AuthSchemes.IsStaticKey`)
    holds a key list once `settings.key_pool` is true (`Provider.KeyPool`; the flag is written only by `ProviderKeys`, and `PATCH /api/providers/{id}`
    keeps it whatever `settings` says). Keys are `provider_accounts` rows of kind `api_key` (no migration: `extra.weight` 1–1000, `extra.protocol`
    = the one wire protocol the key serves, `extra.notes`, `extra.key_masked`; `http_proxy` is the key's own proxy), so selection, failover, balanced
    scheduling, cooldown (`ProviderHealth.AuthCooldown` for 401/403, the rate-limit reset for 429), per-key usage (`/usage`, `astra.account.id`) and
    the switch mode (`settings.subscription.switch_mode`, endpoint `/subscription-policy`; a list starts on `failover`) are the subscription-account
    machinery — `Provider.UsesAccounts` (not `AuthSchemes.UsesAccounts`) is the question the pipeline, pools and `TokenService` ask. A provider with one
    key keeps it in `Provider.ApiKeyEnc` exactly as before (zero migration); adding the second moves it into the list as "Key 1". `Provider.ApiKeyEnc`
    then mirrors the first enabled key (`ProviderKeys.MirrorAsync`, also after the generic `/api/provider-accounts/{id}` writes) so an older binary
    still routes, and a list that empties is a plain provider again. `GatewayPipeline.SendAsync` filters keys by `ProviderAccount.KeyServes(endpoint
    protocol)` (an ineligible key is seeded into `tried`, so failover never lands on it); `AccountScheduler` orders by load per `KeyWeight`; a request
    is never retried on another key beyond what the account failover does today (401/403/429 only; a 5xx is not). Admin API (`ProviderKeys.cs`, inside
    the provider group and its write lock): `GET|POST /api/providers/{id}/keys`, `PATCH|DELETE …/keys/{keyId}`, `PUT …/keys/order`, `POST
    …/keys/{keyId}/activate`; the test run takes `keyId`, probes and model lists use the first usable key serving the protocol. Mirrors:
    `Astra.Api.Contracts` (`ProviderKeyAdd` / `ProviderKeyPatch`, `ProviderAccountDto.Weight/Protocol/Notes`, `ProviderTestOptions.KeyId`,
    `ImportCandidateDto.KeyCount`), `web/src/api` (`useProviderKeys` …) + `components/ProviderKeyList.tsx`, the Avalonia
    `Components/ProviderDetail/ProviderKeyList.cs` + `Astra.Desktop.Core/ProviderDetail/ProviderKeysApi.cs`, zh/en `providers.keys.*` / `import.keyCount`
    (+ `gen-desktop-i18n`), `astra provider keys …` (`cli/src/commands/admin.ts`). Importers: `ImportCandidate.Keys` (magpie `keys[]`; CC Switch
    numbered copies of one relay fold into one provider by `ImportSourceRegistry.FoldCopies`, as magpie's `FoldCopies`) → `ImportService` adds them
    through `ProviderKeys.AddAsync`. Provider backup format version 2 adds each provider's `keys` list (and still writes the first key as
    `api_key` / `api_key_sealed`); version 1 files restore as before. Not touched: the quota query (`ProviderQuotaManager`) reads the mirrored key.
    Tests: `ProviderKeysTests` (integration), `AccountSchedulerTests`, `ImportReaderTests`, web `provider-keys.test.tsx`, cli `provider-keys.test.ts`.

34. **Built-in tools** (magpie parity #8; search/fetch/MCP logic ported in part from magpie's `internal/gateway/search*.go`, MIT): settings are
    `ToolsSettings` (`Astra.Core/Tools`, `settings` key `tools`, no migration; `ToolsSettingsService` in `Astra.Gateway/Tools` keeps the snapshot).
    Search-API keys are `ISecretProtector`-protected (`SearchKeyConfig.KeyEnc`); the admin API (`/api/tools/**`, `ToolsService`, DTOs in
    `Astra.Api.Contracts/ToolsDtos.cs`) returns masks only. `ISearchService` (`SearchService`: the APIs in their drag order, each key in
    `SearchKeyRotation` order — turns, or `order`; a key refused 401/402/403/429/432/433 rests and is asked last; a Tavily key's usage from
    `/usage`; plugin APIs from `PluginHost.SearchesAsync`, sign-in ones not supported yet) lives in Gateway; a redirect from a search API is never
    followed (the key stays at its address). A new built-in vendor is a `SearchVendors` row, its request/reply in `SearchApis` and golden-style
    tests (`SearchApisTests`). **Search on behalf of models** (`WebSearchBridge`, mapped in `GatewayEndpoints` ahead of `GatewayPipeline.HandleAsync`
    for chat / responses / messages / gemini; off by default, `x-astra-web-search: off` per request): the web-search server tool
    (`SearchDialect` per protocol: Anthropic `web_search_*`, Responses `web_search*`, Chat `web_search_options`, Gemini `google_search`) becomes a
    function tool, each round runs as an `InternalCall` through the ordinary pipeline (one request-log row per round, never `body["model"]`
    rewrites), the call is answered by `ISearchService` and the final reply gets the protocol's own marks (server-tool blocks, `web_search_call`
    items + citations, `groundingMetadata`). A streaming client is answered with the finished reply as events. **The query is the guarded text**
    (`PrivacyGuardService.Inspect` on it before any search API sees it). "Served natively" = `WebSearchBridge.ServesItself` (the vendors' own hosts, or
    `settings.web_search` on the provider) unless `Mode` is `always`. A `previous_response_id` request and Responses-over-WebSocket turns are left
    to the upstream. Trace: `TraceSpanNames.Search` (`gateway.search`, `astra.search.*`; the query only under `TraceContent`) is added by
    `WebSearchBridge.AddSpans` from `HttpContext.Items` before the pipeline closes its spans — update 15 applies (web `SPAN.search`).
    **The built-in MCP server**: a real `mcp_servers` row (`McpBuiltIn`: id `builtin-astra`, slug `astra`, address `astra://builtin`, made at startup)
    so tokens bind it, the MCP page lists it and "Apply to clients" writes it like any server (update 25 rules: an unbound tool looks unknown);
    `McpAggregator` answers it from `IMcpBuiltIn` (`BuiltInTools`: `web_search` when an API is on, `web_fetch`, `generate_image` when
    `ImageToolSettings.Model` is set — through `HandleImagesAsync` as the calling token — and every plugin tool as `<plugin>.<tool>`) instead of
    connecting; `McpService` lets only its switch change and never deletes it, and the slug `astra` is reserved by it. `web_fetch` (`WebFetcher`,
    `SsrfGuard`) reads public http(s) only: loopback / private / link-local / CGNAT / metadata addresses are refused at the URL, at every redirect
    hop and at connect time, unless `WebFetchSettings.AllowPrivate` (local-origin write only). `POST /api/tools/run` (the CLI's
    `astra tool list|<name> …`, `cli/src/commands/tool.ts`) and a search API's address / test are local-origin only; an image can only be
    returned as MCP content or saved by the CLI — the server never writes a path a caller names. Mirrors: `web/src/api` (`useToolsSettings` …),
    `components/ToolsSettings.tsx` + `pages/ToolsPage.tsx` (route `/tools`, nav `tools`), the MCP page's built-in row, zh/en `tools.*` / `nav.tools` /
    `mcp.server.builtIn*` (+ `gen-desktop-i18n`), the Avalonia page (`Pages/Tools`, `Astra.Desktop.Core/Tools/ToolsApi.cs`, route `AppRoute.Tools`,
    arrows instead of dragging, no Tavily usage yet), the UI fixtures (`scripts/visual/gen-fixtures.mjs`: `/api/tools*`) and the website's
    `content/docs/console/` tools page, `mcp.mdx`, `traces.mdx` (the span) and `cli/` (`astra tool`). Tests: `SearchApisTests`, `SearchServiceTests`,
    `WebFetchTests`, `GatewayWebSearchTests`, `BuiltInToolsTests`, `cli/test/tool.test.ts`, web `tools.test.tsx`, `ToolsPageTests`.

35. **Quota-aware account selection and routing groups** (magpie parity, MIT; `.agents/memory/routing-groups-decisions.md`): what each account has
    left is read from the snapshots Astra already keeps (`QuotaStanding.Of` over `ProviderAccount.Extra["quota"]` — session / weekly / credits windows — or
    `Provider.Quota.plans`; a snapshot older than 6 h or a window that renewed since is *unknown*, and unknown never errors: it ranks behind known
    candidates and with nothing known at all the given order stands). `QuotaRanking.Rank` (`Astra.Core/Routing`) is the one ordering both features use: ranks
    `<90%` known / unknown / `90–98%` / `>=98%`, then **smart** (the deciding window — the week, else the session — renewing soonest, compared by the hour),
    **pace** (share of the week left per hour until reset, candidates within 10% alike go by recent sends) or **usage** (least used). Account level:
    `SwitchModes` gained `smart` / `pace` / `usage` (`SwitchModes.UsesScheduler` = balanced + those three; `AccountScheduler.Pick(…, mode)`; the reason lands on
    the attempt span as `astra.account.pick`, a `RankReasons` code). Affinity is cache-aware (`ConversationStays.Holds`: stays while the conversation answered
    within 5 min and its last request read+wrote >= 1,024 cached tokens — `AccountScheduler.NoteCache` / `GroupRouter.NoteCache` from `GatewayPipeline`'s
    `finally`; a first answer reports nothing yet and stays; a bound account at >= 98% is left) — balanced keeps its hour-long sticky binding untouched.
    **Routing groups**: `group/<slug>` is a virtual model (`routing_groups`, migration 0027; `RoutingGroupRepository` with a `RowCache`, `ListCachedAsync` is
    read-only; members are `GroupMember` = `provider/model` or a nested group, `Weight`; `RoutingGroupValidator` has the problem codes, cycle and depth (3) checks).
    The routing seam is `GroupRouter.PlanAsync` in `GatewayPipeline`, after smart routing and before the pool / bindings branch: members are judged for the caller
    with `IGatewayRouter.GradeUseAsync` exactly like a smart-routing grade (a limited token skips members it cannot reach; none left = a 404 that names no
    provider), cooling ones are dropped by `PoolRouting.AdmitAsync`, `GroupScheduler.Order` orders by mode (smart / order / rotate / usage / pace / weight)
    then moves the conversation's member first, and each candidate becomes a route whose own `GatewayRoute.Routed` carries *its* model (`GroupRouter.RouteFor`;
    never `body["model"]`) — the pool failover loop (`GroupPlan.Pool`, `ProviderFailover.Classify`, `ProviderHealth`) walks them, protocol translated per member.
    The relay passes no `GroupRouter` (optional feature, linked update 21). A smart-routing grade may name `group/<slug>` (no provider; `SmartRoutingService.CheckAgainst`).
    Trace: `astra.group.*` on the resolve span, `astra.route.*` with source `group` (so every trace view reads it as a routing decision), `requests.routing_json`
    (`RoutingReport.Reason`; `failover` when a later member served). Lists: `GatewayAuxiliary.ModelListAsync`, `ClientService.ModelsAsync` / `ContextAsync`,
    `KeyInfoEndpoints.ConnectContextAsync` (id and name only, never members) via `GroupRouter.AdvertisedAsync`; count_tokens takes `PreviewAsync`. Admin API
    `/api/routing/groups` (CRUD + `/status`; provider named by id, alias or name, stored as the id; the slug never changes; a group another contains cannot be
    deleted). Mirrors: `Astra.Api.Contracts/RoutingGroupDtos.cs` (+ `ContractsJsonContext.RoutingGroups.cs`), `web/src/api` (`useRoutingGroups` …) +
    `components/RoutingGroups.tsx` + `SwitchModePicker` (now a select), the Avalonia `Pages/RoutingGroups` + `Components/RoutingGroups/RoutingGroupSheet.cs` +
    `Astra.Desktop.Core/RoutingGroups` (arrow buttons where the web drags), zh/en `routingGroups.*` / `providers.subscription.policy.{smart,pace,usage}[Detail]` /
    `providers.keys.mode{Smart,Pace,Usage}` (+ `gen-desktop-i18n`), UI fixtures (`gen-fixtures.mjs`), `astra group add|list|show|set|rm`
    (`cli/src/commands/group.ts`) and the website's `content/docs/console/smart-routing.mdx` / a new routing-groups page (linked update 14). Tests:
    `QuotaRankingTests`, `RoutingGroupTests`, `QuotaSchedulingTests`, `RoutingGroupRepositoryTests`, `RoutingGroupGatewayTests`, `BalancedGatewayTests`
    (smart / usage / pace), `RoutingGroupDraftTests`, web `routing-groups.test.tsx`, cli `group.test.ts`.

36. **Claude bridge and window warm-up** (magpie's Claude subscription bridge and daily warm-up, MIT; memory `claude-bridge-decisions`,
    `.agents/codemap/flows/claude-bridge.md`): a Claude subscription **account** of kind `claude_bridge` (`AccountKinds.ClaudeBridge`, no token; `extra.claude_bridge.config_dir`
    = the `claude` sign-in's `CLAUDE_CONFIG_DIR`, empty = its default) is answered by the local `claude -p --input-format stream-json` program instead of a call to Anthropic with an
    OAuth token. It is opt-in per account — the OAuth accounts, direct mode, mimicry (off by default) and the client policy are untouched. `UpstreamAuthResolver` gives such an account
    `UpstreamAuth.Bridge`; `GatewayPipeline` sends that attempt through `ClaudeBridgeHandler` (an `HttpMessageHandler`, like `PluginFetchHandler`; `astra.transport = claude_bridge`) and
    gets an Anthropic reply (SSE or JSON) back, so every caller protocol, routing, pools, failover (429 + `anthropic-ratelimit-unified-reset` / 401 / 503), usage and the request log work as
    for the API. **Rules to keep:** a run has none of `claude`'s tools, no user settings (`--setting-sources ""`), no session file (`--no-session-persistence`) and a clean environment
    (`ClaudeProcess.ApplyEnvironment`: no `ANTHROPIC_*` / `CLAUDE_CODE_OAUTH_TOKEN` of the machine, the account's own `CLAUDE_CONFIG_DIR` and http(s) proxy — a SOCKS proxy is refused);
    the caller's tools are an MCP server named `astra` that is this binary's hidden `claude-mcp-helper` subcommand (`ClaudeMcpHelper`; tool names `mcp__astra__<ClaudeNames.BridgeName>`, schemas
    folded to an object root), whose calls reach `ClaudeCallbackServer` (a loopback listener of its own, a 24-byte token per run in a 0600 file, never on a command line); a reply that calls a tool ends
    `stop_reason: tool_use` and its run is *parked* with the MCP call held until the caller's next request carries the `tool_result`; a next turn finds its run by message digests
    (`ClaudeRequest.Digests`: words and call ids, not whitespace or thinking) and is told only the new messages, else a new run is told the whole conversation. Never log the callback token
    or a tool's arguments/results; the bridge writes none of `claude`'s files (so magpie's `claudelock`, `claudeseal` and `bridgesid` are not ported: nothing here takes `claude`'s locks, replays
    signed thinking, or keeps a session). Not ported, on purpose or not yet: magpie's interactive (pty / ConPTY) mode and Bun tap, `claude-code install`, shelved sessions and branches, the
    user's words beside tool results, `/advisor`. Settings: `AppSettings.ClaudeBridge` (`BinaryPath`, `MaxRuns`, `IdleMinutes`), admin `/api/claude-bridge` (`ClaudeBridgeAdmin`; whatever names a program
    or directory is local-origin only). The relay refuses it (no bridge handler: 501). **Warm-up:** `AppSettings.Warmup` (off by default: `Enabled`, `Mode` daily|auto, `Times`, `Weekdays`,
    `Claude`, `Codex`), per account `extra.warmup` (`mode` inherit|off|daily|auto, `times`, `weekdays`, `last`); `WarmupSchedule` (pure: slot within a 30 min grace, 30 min spacing),
    `WarmupService` (every minute by `WarmupWorker`; skips disabled / revoked / cooling accounts and — memory `subscription-refresh-on-use` — an OAuth account whose token is not fresh, never
    renewing one), `WarmupSender` (a bridge account asks `claude` one "hi" at Haiku; others send `ProviderProbe.WarmAsync` through the account's own proxy), requests logged with
    `ClientKind = warmup` (not excluded from stats: labelled). Mirrors: `Astra.Api.Contracts/ClaudeBridgeDtos.cs` (+ `ProviderAccountDto.ClaudeConfigDir` / `Warmup`), `web/src/api`
    (`useClaudeBridge`, `useWarmup*` …) and `components/ClaudeBridgePanel.tsx` / `WarmupSettings.tsx`, the Avalonia `ClaudeBridgeApi` / `WarmupApi`, `Components/Accounts/ClaudeBridgeGroupView.cs`,
    `Components/Settings/WarmupGroupView.cs`, zh/en `claudeBridge.*` / `warmup.*` / `providers.accounts.kind.claude_bridge` (+ `gen-desktop-i18n`), and the website's
    `content/docs/console/providers.mdx` / `settings.mdx`. A `claude_bridge` account has no token: `SubscriptionTokenService.IsFresh` is false and `SubscriptionQuotaService.CanProbe`
    false for it, so no background round touches it. Tests: `ClaudeBridgeUnitTests`, `ClaudeBridgeTests` (a fake `claude` script + the real helper subcommand, needs Node), `ClaudeBridgeApiTests`,
    `WarmupTests`, `WarmupLogicTests`, web `warmup-bridge.test.tsx`. Never verified against a real `claude` binary or subscription.

37. **The rest of the resource library** (instructions, sub-agents, slash commands, hooks, environment variables, project scope, Skill updates /
    market / router; magpie's `internal/library`, MIT, is the reference and the code credits it): `ResourceLibrary` (`src/Astra.Clients/Library`) keeps
    items in `library_items` (migration 0028) and records everything it writes in `library_writes`, the ownership ledger — Astra removes only what the
    ledger lists **and that is still exactly as written**; what the user changed is drift (reported, never overwritten without `force`, left in place when
    the item is deleted). Where each client reads what is the table `ResourcePlaces` (not an adapter method: no golden cases, no TS port, linked update 20
    does not apply) — instructions are a marked section `<!-- astra:begin <name> -->` of the client's instruction file (`ResourceText`; user text outside it is
    never touched; a file Astra created goes with its last section), sub-agents and commands are files in the client's own folder (`ResourceFilePlace`; a file
    of the user's by that name is a conflict), hooks are entries of `hooks.<Event>` arrays in Claude Code's `settings.json`, Codex's `hooks.json` and Gemini
    CLI's `settings.json`, environment variables are `env.<NAME>` (Claude Code) / `shell_environment_policy.set.<NAME>` (Codex) — hooks and variables are
    written through `ClientConfigApplier` (state kinds `<kind>-hooks` / `<kind>-env`; a hook entry is matched by its exact JSON, so a changed one is the
    user's), the other kinds go through `~/.astra/backups/library/<stamp>-res/files/` before an existing file changes. Instructions, sub-agents and commands
    can go **into a project directory** (`library_projects`, `LibraryTarget.Project`); Skills into `<project>/.claude/skills` or `.agents/skills`
    (`SkillLibrary.SetProjectAsync`, `library_placements.project`, target `project` — the user-wide logic never sees them) and own MCP servers into the
    client's project MCP file (`McpClientTargets.ProjectFile`, `mcp_local_servers.projects_json`, `ClientMcpServerApplier` takes a `project`; its state is
    keyed by file, so `RemoveAll` / `WrittenFiles` cover every file). A project directory that no longer exists is reported (`project-missing`), never a
    failure, and its ledger rows are forgotten. `SkillPlaces` and `McpClientTargets` grew to Pi, oh-my-pi, MiniMax Code, Hermes Agent, DeepSeek Harness,
    Command Code, Crush, ZCode, Antigravity CLI (Skills) and Droid, Crush, Copilot CLI (MCP) — verify a path against the client before adding more.
    Skill updates: `SkillLibrary.CheckUpdatesAsync` (`git ls-remote`, no download) / `UpdateAsync` (refused when the library copy was edited since install unless
    forced; the old directory is backed up; links stay). Skills market: `SkillMarket` searches a registry's `GET /api/search?q=` — skills.sh by default, a
    **third-party service** (setting `library_market` in `settings`, `GET|PUT /api/library/skills/market/source`, local-only write); install is a Git source from
    `https://github.com/<owner>/<repo>`. Skill router (`SkillRouter`, opt-in per client, `library_router`): one link `astra-skills` into
    `~/.astra/library/router/<client>/` whose SKILL.md lists the library's Skills the client has no link for; a client that reads the shared directory is
    refused; a router entry the user repointed is theirs. Admin API: `/api/library/{instructions|agents|commands|hooks|env}` and `/api/library/projects`
    (`ResourceLibraryService`, `ResourceLibraryEndpoints`) plus the `skills/{updates,market,router,{name}/projects,{name}/update}` routes in `LibraryEndpoints`
    — every write is local-origin only. `restore-all` (`Commands.RestoreAllAsync`) takes resources and routers out and exits 1 when something the user
    changed was left. Mirrors (a change moves them together): `Astra.Api.Contracts/ResourceDtos.cs` (+ the placement / MCP project fields),
    `web/src/api` (`useResourceLibrary` …) and `types.ts`, `web/src/pages/LibraryPage.tsx` + `components/library`, `components/skills/{SkillMarketTab,SkillRouterPanel,
    SkillProjectSheet}.tsx`, `LocalMcpServers.tsx`, zh/en `library.*` / `skills.market.*` / `skills.router.*` / `skills.updates.*` / `skills.project.*` keys
    (+ `gen-desktop-i18n`), the Avalonia Library page (`Pages/Library`, `Components/Library/ResourceSheet.cs`, `Astra.Desktop.Core/Library/LibraryApi.cs`, route
    `AppRoute.Library` appended at the end of the enum) and the UI fixtures (`scripts/visual/gen-fixtures.mjs`: `/api/library/*`). The Avalonia Skills page does
    not yet have the market, router, project placement or updates (web only). Website: `content/docs/console/library.mdx` and `skills.mdx` / `mcp.mdx` (linked
    update 14). Tests: `ResourceLibraryTests`, `SkillLibraryExtrasTests`, `ClientMcpServerApplierMoreTests`, `ResourceLibraryApiTests`, web `library.test.tsx`,
    desktop `LibraryApiTests`. Not done on purpose: magpie's MCP router (it runs stdio servers locally — linked update 25 says Astra never does), cross-agent
    memory, session handoff, the Claude plugins marketplace, RTK / billion-context / Pi extensions.

38. **Whole-installation backup, restore and multi-machine sync** (magpie parity #10, `internal/backup` / `internal/davsync` ported in part, MIT; memory `backup-and-sync`,
    `.agents/codemap/flows/backup-and-sync.md`): the unit is a **document** (`BackupDoc`, `Astra.Data/Backup`): a row of a config table with its child rows inside (a provider with
    its models and API-key list), or one `settings` value, or a client / Skill / the plugin sign-in file. `BackupCatalog` (`Astra.Data/Backup/BackupCatalog.cs`) classifies **every**
    table (`TableClass`: config / usage / data / machine-local / internal) and every `settings` key (a section, or `null` = this machine's own); a config table is carried by a
    `TableSpec` (`SELECT *` minus its `Skip` columns, so a column a migration adds travels by itself) or a special handler (`HandledSpecially`: settings, clients, library skills).
    **`BackupCatalogTests` fails when a migration adds a table, or a source file names a `settings` key (`*StorageKey` / `*SettingsKey` / `*StateKey` / …), that is not classified** — so a table
    another change adds is decided at merge time, not silently skipped. When you add one: classify it, add its `TableSpec` (secret columns = every `*_enc` / `*_protected`, the guard checks),
    seed a row for it in `BackupRestoreApiTests.SeedAsync`, and keep machine-local fields out (the proxy / tunnel / listen / paths / retention fields of the `app` document are
    `BackupCatalog.AppMachineFields`; paths of a machine — library projects, placements, client file ledger — are machine-local tables). **Secrets are DataProtection-bound to this machine**: they are
    unprotected into `$secrets` only with keys requested and only inside an AES-256-GCM envelope (`BackupEnvelope`: PBKDF2-SHA256 600k, magpie's envelope and AAD, format `astra-backup`;
    the test opens a real magpie envelope), and protected again by whoever restores; an unencrypted file (`kdf: none`) cannot hold keys (`Seal` refuses) and omits every secret and the columns derived from one
    (a token's hash / prefix). Restore (`BackupService.PlanAsync` + `RestoreService`) previews per section (added / changed / removed / unchanged), merges or replaces (clients are never removed),
    keeps the current setup first (`backups/auto/astra-*-restore.astra-backup` + `backups/db/pre-restore-*.db` by `VACUUM INTO`) and applies the database part in one transaction
    (`BackupStore.ApplyAsync`: an FK to a row that is not here is cleared or the row skipped; `plugins` rows only update installed plugins). **Never write client files or links directly**: clients go
    through `ClientService.ApplyProfileAsync` (the enable flow, linked update 6; `enabled` is this machine's in sync), Skills through the `SkillLibrary` engine (`LibraryService.Engine`, linked update 26),
    `plugin-auth.json` is merged key by key. Old `astra-providers` files still restore (`BackupAccess` hands them to `ProviderBackupService`). Automatic backups (`AutoBackupService` / `AutoBackupWorker`,
    settings key `backup_auto`): daily, keep 10 per kind (auto / restore / update), `AstraPaths.AutoBackupsDir` = `~/.astra/backups/auto` (a path of linked update 5: C#, `cli/src/lib/paths.ts`, `desktop/src/shared/paths.ts`);
    without a passphrase a file has no secret; a changed Astra version earns an `update` backup (the database itself is copied before migrations by `MigrationRunner`, as before). **Sync** (`SyncService`,
    `SyncMerger`, `SyncWorker`, keys `backup_sync` / `backup_sync_state`, no migration): every few minutes each machine reads one sealed file (`astra-sync.astra-backup`) from a target (`SyncTargets`: folder,
    WebDAV, S3 with `S3Signer` — hand-written SigV4 over `AwsSigV4.SigningKey`, vectors from AWS —, private GitHub repo through the contents API), merges per document three-way against the last agreed state
    (`SyncMerger`: one side changed -> it wins; both -> the later change wins, a local change counting from when it was first seen, tie -> larger device id; deletes are tombstones; a document the remote lost
    without a tombstone is put back), pushes with a conditional write (ETag / blob sha, retried up to 3 times), then applies what others changed. Same passphrase and the same "include keys" on every machine;
    sign-ins sync only when asked. Conflicts are reported (`SyncState.Conflicts`). The merge knows nothing of I/O, so `SyncMergerTests` runs two devices against one remote. Admin API `/api/backup/*` and
    `/api/sync/*` (`BackupEndpoints`; everything that writes, reads a file or names an address is **local-origin only**; a keyless export may come from anywhere); DTOs `Astra.Api.Contracts/BackupDtos.cs`
    (+ `ContractsJsonContext.Backup.cs`; the settings documents are in `ServerJsonContext.Backup.cs`). Mirrors: `web/src/api` + `types.ts`, the web Settings "Backup & sync" components, zh/en `backup.*` / `sync.*` keys
    (+ `gen-desktop-i18n`), `astra backup …` / `astra sync …` (`cli`), the Avalonia settings group, and the website's `content/docs/console/settings.mdx` (+ a `backup.mdx` page, linked update 14). Tests:
    `BackupCatalogTests` (Data), `BackupFormatTests`, `SyncMergerTests`, `SyncTargetsTests`, `BackupRestoreApiTests`, `SyncApiTests`, `JsonRegistrationTests`.

39. **The AwAUI desktop client** (`src/Astra.Desktop.AwA`, memory `awaui-desktop-client`): what the Avalonia client keeps free of its UI framework (view models,
    prefs, tray and platform rules, brand icon data) is **linked** into it from `src/Astra.Desktop` (the csproj's `Compile Include` list), so those files must not
    gain an `Avalonia` using; everything drawn is written twice until `src/Astra.Desktop` is retired. A new page is a module line in both `Shell/AppModules.cs`
    (`ShellTests.Every_route_has_its_page_module…` fails otherwise), its scenes in both UiTests projects under the same names (the pictures are compared pairwise:
    `node scripts/visual/compare.mjs --web artifacts/visual/avalonia --avalonia artifacts/visual/awa --out <dir>`). The `AwAUI.*` packages move together (with
    `AwAUI.Headless` in the test project) and so do the `AwAUI.Arc*` ones. `Styles/app.css` is compiled by the build from the class names in the C# sources: a class name
    must appear there as a whole literal. Everything linked update 22 says about packaging names, the bundle id, the `astra` scheme, `--hidden` /
    `--after` and the shared files holds for it as well.

## Conventions

- C#: file-scoped namespaces, nullable enabled, records and primary constructors, XML doc
  comments on public types. Use C# 15 closed hierarchies (`closed record`/`closed class`),
  `union` declarations (or custom non-boxing `[Union]` structs on hot paths such as `SqlArg`)
  for fixed in-process variant sets (e.g. `ContentPart`, `UnifiedStreamEvent`, `ToolResultContent`,
  `DevicePoll`, `SyncWritePlan`, `HookOutcome`, `OptionValue`, `PluginDetail`, `TraceViewModel`,
  `ToolArguments`, `PaletteTarget`), and dispatch them with exhaustive `switch` expressions with
  no `_ =>` fallback arm; avoid kind-tag + nullable-field encodings, sentinel strings and
  nested-loop exit flags (use labeled `break`/`continue` instead). Wire DTOs stay flat.
- TypeScript is `strict` everywhere, but `noUncheckedIndexedAccess` is not: `tsconfig.base.json`
  sets it, `cli/tsconfig.json` and `packages/*` extend the base, `desktop/tsconfig.json` repeats
  the flag, and **`web/tsconfig.json` extends the base and turns it off**. Index an array or object without a guard freely in the
  web UI; in the CLI, desktop and shared packages a non-null assertion like `arr[0]!` is the
  expected form.
- Coding conventions are configuration, not prose: root `.editorconfig` (every editor: UTF-8, LF,
  final newline, 2 spaces, 4 for C#) carries the C# style and naming rules, and the build enforces
  the ones at `warning` (`EnforceCodeStyleInBuild` in `Directory.Build.props`): file-scoped
  namespaces, usings outside the namespace, `I`/`T` prefixes, PascalCase types, methods, events,
  constants, non-private static readonly fields and public/protected properties. Trap: on the
  command line IDE1006 enforces **every** naming rule defined in the file whatever its own severity,
  so a convention the tree does not fully follow (`_camelCase` private fields, `s_`/`t_` statics,
  Dapper rows' snake_case properties — exempted by the `[src/Astra.Data/**.cs]` section) is
  written as a comment there, not as a rule. Whitespace layout (IDE0055) is not gated.
- Formatting: root `.prettierrc` (100 cols, single quotes, semicolons, trailing commas) and
  `.prettierignore`; `pnpm format` / `pnpm format:check` run it over the TS/JS workspace. Most
  files predate it, so CI does not run the check yet — format the files you touch, otherwise
  match the surrounding code. ESLint: `web/` and `desktop/` have their own flat configs; `cli/`,
  `connect/` and `packages/*` inherit the root `eslint.config.js` and must declare
  `typescript-eslint` themselves (it resolves from the package, not the root).
- Tests: vitest with per-package configs — `cli/test`, `connect/test`, `desktop/tests`, `packages/update-core/test`, `packages/client-config/test`
  (node env, `include: ['test/**/*.test.ts']`), `web/src/test` (jsdom + testing-library, chosen in
  `web/vite.config.ts`). xunit on the .NET side, one test project
  per src project.
- The web UI is bilingual (zh/en); any user-visible string belongs in the i18n catalogs, not
  inline in components. The gateway is the exception: its client-facing error messages are Chinese
  (see Error and security boundaries).

## Generated files — do not edit by hand

- `web/dist`, `desktop/renderer`, `src/Astra.Server/wwwroot` — web build artifacts (all
  gitignored). `wwwroot` is not an SDK output: the server serves the UI from
  `<executable dir>/wwwroot` (`AstraApp.cs`), and `scripts/pack-platform.mjs --web-dist web/dist`
  is what puts it beside a published binary. A `pnpm --filter @aidotnet/web build` followed by a
  plain `dotnet run` therefore serves no UI.
- `npm/server-*/bin/`, `npm/desktop-*/app/` — outputs of `scripts/pack-platform.mjs` /
  `scripts/pack-desktop-avalonia.mjs` (the Electron-era `scripts/pack-desktop.mjs` is no longer run by `release.yml`).
- `docker-bin/<amd64|arm64>/` — the unpacked Linux server package staged by the `docker` job in
  `release.yml` for the root `Dockerfile` to `COPY` (gitignored). `docker/data/.gitkeep` is the
  only tracked file under `docker/`; it seeds the image's `/data` volume.
- `src/Astra.Core/Seed/models.json` — generated by `scripts/gen-seed.mjs` from models.dev.
  Regenerate rather than hand-edit; bump `SEED_VERSION` in the script when the seed changes.
  `SeedImporter` skips the import entirely when the stored seed version matches and never
  overwrites user-modified fields.
- `pnpm-lock.yaml` — change via `pnpm install`, never by hand.

## Known asymmetries and traps

- Server-binary resolution is close to aligned now, but not identical: the CLI resolves
  env > install.json > repo dev build > platform package (`cli/src/lib/binary.ts`, install path
  passed in from `server-lifecycle.ts`); desktop resolves install.json > `ASTRA_SERVER_BIN` >
  bundled server > dev build (`desktop/src/shared/resolveServerBinary.ts`, no platform-package
  fallback; install.json loses to the bundled server when its `serverVersion` is older). The
  desktop owns the service version at runtime: `ensureRunning` (`desktop/src/service.ts`) adopts a
  running server only when its version matches the resolved binary's recorded version
  (`shouldReplaceRunningServer`); a mismatching server — an older `astra serve`, a previous
  install — is stopped and replaced, so a packaged app always serves with its own bits (one it
  cannot stop is adopted, never doubled by a second server on a drifted port). Env/dev
  targets and unreadable versions adopt instead of killing. The
  standalone installers (dmg / NSIS / AppImage) ship the server under `resources/server`
  (macOS `Astra.app/Contents/Resources/server`): `scripts/package-desktop.mjs` copies `npm/server-*/bin` there.
  This paragraph describes the Electron shell's resolver; the Avalonia client ports it (`ServerBinaryResolver`,
  `ServiceHost.FindBundledServer`). `scripts/pack-desktop-avalonia.mjs` drops the server from
  the Windows/Linux npm desktop packages (npm rejects tarballs over ~200 MB with E413; the npm
  track uses the CLI-managed server); the signed macOS `.app` keeps it. After an
  update, the executor repoints `install.json` at the managed binary
  (`~/.astra/server/astra-server-<version>`), which is what makes both sides pick it up — keep
  that invariant when touching either resolver.
- `@aidotnet/update-core` is a source-only workspace package (`main`/`exports` point at
  `src/index.ts`). Consumers must bundle it (tsup/esbuild), not import it as compiled JS — both
  cli and desktop do this today via their devDependency.
- Release publish order matters: `@aidotnet/server-*` and `@aidotnet/desktop-*` packages must
  be on npm before the `astragate` / `@aidotnet/astra-gate` CLI tarballs, because the CLI's `optionalDependencies` resolve
  at install time (`.github/workflows/release.yml`), and the server-update manifest goes to the feed after all of
  them. Every package is published with `--tag <latest|preview>`: a prerelease published without a tag becomes
  `latest`. Scoped tarballs are named without `@`/`+`
  (`aidotnet-server-*.tgz`) and the workflow globs rely on that. The `docker` job runs after
  `publish` (it unpacks the `pkg-linux-*` artifacts), so an image never exists for an unreleased version.
- Update flow ownership: the server only checks the feed (`UpdateCheckWorker`,
  `GET /api/update/status`, `POST /api/update/check`) — in Docker with a container updater (`ASTRA_UPDATER_URL`,
  compose.yaml's `updater`: the maintained Watchtower fork, label-scoped, no schedule of its own) it also asks that updater to
  pull the image and recreate the container (`ContainerUpdater`, `POST /api/update/apply`, on its own while `UpdateAutoApply`;
  the image tag, not the channel setting, picks what is pulled); the server never holds the Docker socket. Other applies happen out of process in the CLI
  or desktop via `packages/update-core` (staged download → sha256 → swap → restart → rollback,
  state in `~/.astra/update-state.json`, executor never replaces a running binary in place).
  The desktop surfaces this to its web UI through the `updates` bridge (`astra:update-check` /
  `astra:update-apply` → `UpdateController.check` / `applyFromUi` in `desktop/src/update.ts`):
  the npm track's server-update check is gated on the running SERVER's version, not the app's (the
  apply gate always was), so a current app with an old server still offers the update. The dmg and
  installer tracks ship the server inside the app, so they never update a server on its own: they check
  the app (electron-updater / the download page) and the new app's bundled server replaces the old one
  at launch (`resolveServerBinary` drops a stale managed `install.json`). The Avalonia app keeps that rule
  (`UpdateCoordinator` per `UpdateTrack`): a dmg / installer app checks and replaces itself (`IDesktopUpdater`),
  and only the npm track and dev runs swap the server (`ServerUpdater`); a packaged app that updated the
  server alone is how app and server drifted apart before 2026-10-30.

## Ground rules for edits

- Keep diffs minimal and scoped to the task. Do not refactor, reformat, or "clean up" code your
  task did not touch; existing oddities are not license for unrelated changes. Higher-priority
  instructions and the task's own scope win over this file; inside that scope, keep the invariants
  above and prefer the smallest change that satisfies both. If the two cannot both hold, say so
  before changing code.
- Read current file contents before editing; this repo has scripts, CI, and packages that
  reference files across boundaries, so stale copies cause silent drift. That matters most in
  files a second consumer reads or a script writes (`cli/package.json`, the `npm/*` manifests,
  `packages/update-core`'s source-only entry points, the two market registry copies,
  `pnpm-lock.yaml`): a small edit there is rarely small, and the copy you did not touch is the
  one that ships. Reading the current contents and preserving edits you did not make is the only
  thing that makes concurrent work safe — a small diff does not.
- If a task cannot be done without violating an invariant above (for example, editing an applied
  migration), stop and explain the conflict before changing code.
- If you change a documented command, boundary, or linked-update step in this file's scope,
  update the corresponding guidance here in the same change. Do not commit, push or publish
  without being asked.

## Repository map

The detailed map is in `.agents/codemap/` (generated at 6324e30; it can lag behind the code — when
they disagree, trust the code and fix the page). Read the matching page before you change:
- a gateway request, its protocol conversion or billing → `.agents/codemap/flows/gateway-request.md`
- the trace spans, agent-turn linking or the 链路追踪 views → `.agents/codemap/flows/request-tracing.md`
- an admin `/api` call, its auth or the console client → `.agents/codemap/flows/admin-api-request.md`
- server startup, the port or `runtime.json` → `.agents/codemap/flows/server-startup.md`
- taking over or restoring a local AI client's config → `.agents/codemap/flows/client-config-takeover.md`
- installing or running a plugin → `.agents/codemap/flows/plugin-install-and-run.md`
- the MCP gateway (`/mcp`, its upstream servers or their OAuth) → `.agents/codemap/flows/mcp-gateway.md`
- Skills, the library or their links into a client → `.agents/codemap/flows/skill-library.md`
- a whole-installation backup, a restore, automatic backups or multi-machine sync → `.agents/codemap/flows/backup-and-sync.md`
- the Claude subscription through the local `claude` program, or the window warm-up → `.agents/codemap/flows/claude-bridge.md`
- a release, the update feed or the desktop/CLI updater → `.agents/codemap/flows/release-and-update.md`
- unsure where new code belongs → `.agents/codemap/architecture.md` (ownership table)
- a business term you do not recognise → `.agents/codemap/domain.md`

When you change a module's entry points, contracts or extension steps, update its page in the same change.

## Repository memory

`.agents/memory/` records context the code does not show: corrected approaches, decisions and their
reasons, traps, external resources. It is background; the rules are in this file.

**Before starting a task:** read `.agents/memory/MEMORY.md` and open the entries relevant to the task.
An entry describes the time it was written: verify any path, symbol or command it cites before relying
on it. If it conflicts with the code or this file, follow the code and this file, and fix or delete the
entry.

**Write an entry when it happens, not at the end of the task:**
- The user corrects your approach, or confirms a non-obvious one → `feedback`
- A decision is made or explained that affects later changes, or an approach is rejected → `project`
- You find a trap that is hard to see in the code and is not covered here → `project`
- The user mentions an external resource (dashboard, ticket, doc, monitoring) → `reference`

**Do not record:** what the code, git history, this file or `.agents/codemap/` already say; one-off task
state; secrets or personal data; unverified guesses.

**How:** update an existing entry before creating a new one; one fact per file, format in
`.agents/memory/README.md`; absolute dates; cite evidence (`path:Symbol`, commit or link); keep the
`MEMORY.md` line in sync; delete entries that turn out to be wrong. Anything about your own habits as an
individual goes in `.next-cowork/memory/` (not committed).

**Promotion:** when a `feedback` entry is confirmed again and holds for every contributor, suggest adding
it to this file — do not rewrite the rules here yourself. Memory changes appear in the diff; do not commit
them separately unless asked.
