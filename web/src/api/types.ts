// Astra admin API contract (server: src/Astra.Server/Api, JSON camelCase).
// Exception: `PricingSchedule` objects are passed verbatim in their storage format (snake_case keys,
// token types as keys) because users can edit them as raw JSON.
// Every mutating request (POST/PUT/PATCH/DELETE under /api) must send header `X-Astra-Admin: 1`.
// Errors: non-2xx with body `{ error: string, details?: unknown }`.

export const API_VERSION = "1.0";

// ---------- shared ----------
export type ApiProtocol = "openai-chat" | "openai-responses" | "anthropic" | "gemini";
export type TokenType =
  | "input" | "cache_read" | "cache_write_5m" | "cache_write_30m" | "cache_write_1h" | "cache_write_12h"
  | "input_audio" | "input_image"
  | "output" | "reasoning" | "output_audio" | "output_image" | (string & {});
export type Range = "today" | "7d" | "30d" | "90d" | "all";

export interface Page<T> { items: T[]; total: number; page: number; pageSize: number }

// GET /api/health -> { status: "ok" } ; GET /api/version -> VersionInfo
export interface VersionInfo { version: string; apiVersion: string }
// GET /api/auth/status ; POST /api/auth/login {password} ; POST /api/auth/logout ;
// POST /api/auth/password {password} (this machine only, never through a tunnel or from the network)
export interface AuthStatus {
  /** This request needs a session: it did not come from this machine (another device on the network, or a tunnel). */
  required: boolean; signedIn: boolean;
  /** The request came through Cloudflare (remote access tunnel). */
  remote: boolean;
  /** Remote, and the admin UI is kept local: signing in would not help. */
  adminBlocked: boolean;
}

// GET /api/server/listen -> ListenStatus ; PUT /api/server/listen {host} -> ListenStatus (this machine only;
// beyond loopback it needs an admin password; config.json changes, the running server only after a restart)
export interface ListenStatus {
  /** What the running server is bound to. */
  host: string;
  port: number;
  /** What the next start binds (config.json); differs from host until the service restarts. */
  configuredHost: string;
  /** ASTRA_HOST decides the address; it cannot be changed here. */
  hostFromEnvironment: boolean;
  passwordSet: boolean;
  /** Base URLs (no /v1) other devices can use while listening beyond loopback. */
  networkUrls: string[];
}

// GET /api/server/autostart -> AutostartStatus ; PUT /api/server/autostart {enabled} -> AutostartStatus (this machine
// only). The same login entry as `astra autostart`: LaunchAgent (macOS), systemd user unit (Linux), Run key (Windows).
export type AutostartMechanism = 'launchd' | 'systemd' | 'registry' | 'none';
export type AutostartUnsupported = 'container' | 'no-systemd' | 'platform';
export interface AutostartStatus {
  supported: boolean;
  enabled: boolean;
  mechanism: AutostartMechanism;
  /** Why it is not supported; absent when it is. */
  unsupported?: AutostartUnsupported | null;
  /** Where the entry lives (plist, unit file, Run key value, or the CLI's old scheduled task). */
  location?: string | null;
  /** The program the entry starts, when it can be read back. */
  program?: string | null;
  /** The caller is on the computer running Astra: only it may change the entry. */
  canChange: boolean;
}

// ---------- pricing (storage format, snake_case) ----------
export type PriceSet = Partial<Record<TokenType, number | null>> & { per_call?: Record<string, number> };
export interface ServiceTierRule { multiplier?: number | null; prices?: PriceSet | null }
export interface ContextTier {
  name: string; threshold_input_tokens: number;
  mode: "whole" | "progressive"; output_policy: "highest" | "base"; prices: PriceSet;
}
export interface TimeWindowRule {
  name: string; timezone: string; start: string; end: string; // "HH:mm", [start, end), end<=start crosses midnight
  days?: number[] | null;          // ISO weekdays 1=Mon..7=Sun (day the window starts)
  exclude_dates?: string[] | null; // "yyyy-MM-dd" in the window timezone (holidays)
  multiplier?: number | null; prices?: PriceSet | null;
}
export interface PricingSchedule {
  currency: "USD"; unit: "per_1m_tokens"; base: PriceSet;
  service_tiers?: Record<string, ServiceTierRule> | null;
  context_tiers?: ContextTier[] | null;
  time_windows?: TimeWindowRule[] | null;
  per_request?: number | null; notes?: string | null;
}

// ---------- models (system catalog; pricing differs per AI provider) ----------
export interface ModelCapabilities {
  vision?: boolean | null; tools?: boolean | null; reasoning?: boolean | null; promptCache?: boolean | null;
  audio?: boolean | null; pdf?: boolean | null; structuredOutput?: boolean | null;
}
export type ModelField = "displayName" | "family" | "aliases" | "contextWindow" | "maxOutputTokens" | "capabilities" | "pricing";
export interface Model {
  id: string; displayName: string; vendor: string; family?: string | null; aliases: string[];
  contextWindow?: number | null; maxOutputTokens?: number | null; capabilities: ModelCapabilities;
  /** Official (vendor) default pricing. */
  pricing?: PricingSchedule | null;
  source: "seed" | "sync" | "user"; userModifiedFields: ModelField[]; enabled: boolean;
  /** Price keys that have a provider-specific price for this model. */
  providerPriceKeys: string[];
  updatedAt: string;
}
/** System price of a model at one AI provider type (price key = provider template / models.dev provider id). */
export interface ModelPrice {
  priceKey: string; upstreamModelId?: string | null; pricing: PricingSchedule;
  source: "seed" | "sync" | "user"; userModified: boolean; updatedAt: string;
}
export interface ProviderOverrideRef { providerId: string; providerName: string; providerModelId: number; modelId: string; pricing: PricingSchedule }
export interface ModelDetail extends Model { providerPrices: ModelPrice[]; providerOverrides: ProviderOverrideRef[] }
// GET /api/models?search=&vendor= -> Model[]
// GET /api/models/{id} -> ModelDetail
// POST /api/models  body ModelInput -> Model           (source=user)
// PUT /api/models/{id} body ModelInput -> Model        (changed fields are added to userModifiedFields)
// DELETE /api/models/{id}
// POST /api/models/{id}/reset-field body {field: ModelField} -> Model   (restore seed value)
// PUT /api/models/{id}/prices/{priceKey} body {upstreamModelId?, pricing} -> ModelPrice
// DELETE /api/models/{id}/prices/{priceKey}
// GET /api/price-keys -> PriceKeyInfo[]   (all known price keys: from templates + existing prices)
export interface ModelInput {
  id?: string; displayName: string; vendor: string; family?: string | null; aliases?: string[];
  contextWindow?: number | null; maxOutputTokens?: number | null; capabilities?: ModelCapabilities;
  pricing?: PricingSchedule | null; enabled?: boolean;
}
export interface PriceKeyInfo { priceKey: string; label: string; templateIds: string[] }

// POST /api/models/sync/preview -> SyncPreview ; POST /api/models/sync/apply body {changeIds: string[]} -> {applied: number}
export interface SyncChange {
  id: string; modelId: string; priceKey?: string | null; kind: "new_model" | "field" | "price";
  field?: string | null; before?: unknown; after?: unknown; skippedBecauseUserModified: boolean;
}
export interface SyncPreview { source: string; fetchedAt: string; changes: SyncChange[] }

// POST /api/billing/simulate body BillingSimulateRequest -> BillingResult
export interface BillingSimulateRequest {
  pricing?: PricingSchedule | null;
  /** Alternatively price an existing model at a provider (uses the same resolver as the gateway). */
  modelId?: string; providerId?: string;
  usage: { tokens: Partial<Record<TokenType, number>>; calls?: Record<string, number>; serviceTier?: string | null };
  requestTimeUtc?: string; providerMultiplier?: number; locale?: "zh" | "en";
}
export interface BillingItem {
  tokenType: string; tokens: number; isPerCall: boolean; baseUnitPrice: number; unitPrice: number;
  multiplier: number; multiplierSources: string[]; tier: string; pricedAs: string; costNanos: number; note?: string | null;
}
export interface BillingTraceStep { code: string; args: Record<string, string> }
export interface BillingResult {
  items: BillingItem[]; totalNanos: number; totalUsd: number; priced: boolean;
  trace: BillingTraceStep[]; description: string;
  pricingSource: "system_default" | "provider_price" | "provider_override" | "none"; priceKey?: string | null;
}

// ---------- provider templates & providers ----------
export interface TemplateEndpoint { protocol: ApiProtocol; baseUrl: string; fullUrl?: boolean }
export interface ProviderTemplate {
  id: string; version: number; name: string; category: "official" | "subscription" | "coding" | "cn" | "aggregator" | "inference" | "custom" | "local";
  icon?: string | null; website?: string | null; apiKeyUrl?: string | null; docsUrl?: string | null;
  endpoints: TemplateEndpoint[]; preferredUpstreamProtocols: ApiProtocol[];
  auth: { scheme: AuthScheme }; authScheme: AuthScheme; requiresApiKey: boolean; models: string[];
  priceKey?: string | null; defaultPriceMultiplier?: number | null;
  variants?: { id: string; name: string; priceKey?: string | null; endpointsOverride?: TemplateEndpoint[] | null }[] | null;
  defaultHeaders?: Record<string, string> | null;
  /** Templates of the same service whose API keys this one's endpoints refuse (a plan key vs a pay-as-you-go key). */
  keyAlternatives?: string[] | null;
  /** The template's own settings (Vertex AI: settings.vertex = { project, location }). */
  settings?: Record<string, unknown> | null;
}
/** api-key: Azure's header; aws-sigv4: the secret is an IAM access key (JSON), requests are signed; gcp-service-account: the secret is a Google service account key file (JSON). */
export type AuthScheme = "bearer" | "x-api-key" | "x-goog-api-key" | "query-key" | "api-key" | "aws-sigv4" | "gcp-service-account" | "none" | "oauth-subscription" | "plugin";
// GET /api/provider-templates -> ProviderTemplate[]

export interface Provider {
  id: string; templateId?: string | null; templateVersion?: number | null; templateUpdateAvailable: boolean;
  name: string; icon?: string | null; category: string;
  endpoints: TemplateEndpoint[]; preferredUpstreamProtocols: ApiProtocol[]; authScheme: AuthScheme;
  hasApiKey: boolean; apiKeyMasked?: string | null; // e.g. "sk-…a1b2"
  extraHeaders: Record<string, string>; httpProxy?: string | null;
  priceMultiplier: number; priceKey?: string | null; adapterId?: string | null;
  /** settings.model_map (requested model id → provider model id) is written only through PUT /api/providers/{id}/model-map.
   *  settings.alias (text, at most 64 characters) is the short name that qualifies this provider's model ids; empty = the name. */
  settings: Record<string, unknown>;
  enabled: boolean; sortOrder: number; notes?: string | null; website?: string | null;
  modelCount: number; boundClients: string[]; createdAt: string; updatedAt: string;
  /** Balance / quota query settings (settings.quota is managed only through the quota endpoints). */
  quotaConfig: ProviderQuotaConfig;
  /** Last snapshot; on a failed query the previous plans stay and `error` / `errorCode` describe the failure. */
  quota?: ProviderQuotaSnapshot | null;
  quotaCheckedAtUtc?: string | null;
}

// ---------- provider import (from CC Switch / Alma / Claude Code / Codex / Magpie) ----------
export type ImportStatus = 'new' | 'same' | 'sameHost' | 'off' | 'skip';
export interface ImportCandidate {
  ref: string; source: string; name: string; fromApp?: string | null;
  endpoints: { protocol: ApiProtocol; baseUrl: string }[]; authScheme: AuthScheme;
  hasKey: boolean; keyMasked?: string | null; keyFingerprint?: string | null;
  models: string[]; headers: string[]; templateId?: string | null;
  status: ImportStatus; existing?: { id: string; name: string } | null;
  off: boolean; skipReason?: string | null; ignoredFields: string[];
  /** More than one: the provider would be created with a key list. */
  keyCount?: number;
}
export interface ImportSource {
  id: string; name: string; path?: string | null; found: boolean; error?: string | null; items: ImportCandidate[];
}
export interface ImportSelection { source: string; ref: string }
export interface ImportResult {
  added: { id: string; name: string }[]; skipped: { ref: string; reason: string }[];
}

// ---------- provider balance / quota query ----------
export type QuotaErrorCode =
  | "config" | "no_key" | "unauthorized" | "no_endpoint" | "rate_limited" | "upstream"
  | "timeout" | "network" | "not_json" | "too_large" | "empty";
/** One balance or usage window. Money plans carry remaining/total/used + unit; plan windows carry usedPercent. */
export interface ProviderQuotaPlan {
  name?: string | null; unit?: string | null; remaining?: number | null; total?: number | null; used?: number | null;
  usedPercent?: number | null; resetsAtUtc?: string | null; windowMinutes?: number | null; extra?: string | null;
}
export interface ProviderQuotaSnapshot {
  fetchedAtUtc?: string | null; template?: string | null; kind?: "balance" | "plan" | null;
  isValid?: boolean | null; invalidMessage?: string | null; planLabel?: string | null; plans?: ProviderQuotaPlan[] | null;
  error?: string | null; errorCode?: QuotaErrorCode | null; errorAtUtc?: string | null; failures?: number | null;
}
export interface ProviderQuotaRequest { method: "GET" | "POST"; url: string; auth: "provider" | "none"; headers?: Record<string, string> }
export interface ProviderQuotaConfig {
  enabled: boolean;
  /** null = the suggested template; "custom" = request + extract below. */
  template?: string | null; suggestedTemplate?: string | null; effectiveTemplate?: string | null;
  /** null = the global interval; 0 = never in the background. */
  intervalMinutes?: number | null; effectiveIntervalMinutes: number;
  timeoutSec: number; baseUrl?: string | null; params: Record<string, string>;
  /** Names of the stored secret parameters (values never leave the server). */
  secrets: string[];
  request?: ProviderQuotaRequest | null; extract?: Record<string, unknown> | null;
}
/** PUT body: omitted fields keep their value; secrets: "" removes one, an omitted name keeps it. */
export interface ProviderQuotaConfigInput {
  enabled?: boolean; template?: string | null; intervalMinutes?: number | null; timeoutSec?: number; baseUrl?: string | null;
  params?: Record<string, string>; secrets?: Record<string, string>;
  request?: ProviderQuotaRequest | null; extract?: Record<string, unknown> | null;
}
export interface ProviderQuotaState { config: ProviderQuotaConfig; snapshot?: ProviderQuotaSnapshot | null; checkedAtUtc?: string | null }
export interface ProviderQuotaTest {
  ok: boolean; errorCode?: QuotaErrorCode | null; error?: string | null; httpStatus?: number | null; url?: string | null;
  raw?: unknown; snapshot?: ProviderQuotaSnapshot | null; template?: string | null;
}
export interface QuotaTemplate {
  id: string; name: string; kind: "balance" | "plan"; appliesTo: string[]; hosts: string[];
  params: { name: string; secret: boolean; required: boolean }[];
  request: ProviderQuotaRequest; extract: Record<string, unknown>;
}
// GET /api/provider-quota/templates -> QuotaTemplate[]
// GET /api/providers/{id}/quota -> ProviderQuotaState
// POST /api/providers/{id}/quota -> ProviderQuotaState (400 {error, details:{errorCode}} for config / no_key)
// POST /api/providers/{id}/quota/test body ProviderQuotaConfigInput -> ProviderQuotaTest (nothing saved)
// PUT /api/providers/{id}/quota/config body ProviderQuotaConfigInput -> ProviderQuotaState
// GET /api/providers -> Provider[] ; GET /api/providers/{id} -> Provider
// POST /api/providers body ProviderCreate -> Provider
// PATCH /api/providers/{id} body Partial<ProviderUpdate> -> Provider  (apiKey: "" clears, omitted keeps)
// DELETE /api/providers/{id}  -> 204; the clients using it are unbound first (one left with none is disabled).
//   409 {error, details:{boundClients}} only when a client was bound to it in the meantime.
// POST /api/providers/{id}/duplicate -> Provider
// POST /api/providers/{id}/test body ProviderTestRequest -> text/event-stream of ProviderTestEvent
//   Validation failures (unknown provider, bad parameter) answer with plain JSON {error} instead.
// GET /api/providers/{id}/remote-models -> RemoteModel[]
// GET /api/providers/{id}/template-update -> {currentVersion, latestVersion, changes: string[]} ; POST same path -> Provider
// POST /api/providers/{id}/template-switch body {templateId, variantId?} -> Provider (API-key providers and service templates only)
// PUT /api/providers/order body {ids: string[]}
// priceKey: "" selects only official pricing; null/omitted inherits the template default.
export interface ProviderCreate {
  templateId?: string | null; variantId?: string | null; name?: string | null; apiKey?: string | null;
  endpoints?: TemplateEndpoint[] | null; authScheme?: AuthScheme | null; priceKey?: string | null;
  /** Model ids to add initially; defaults to the template's model list. */
  models?: string[] | null;
  /** The wizard's "more options"; each replaces the template's default. */
  preferredUpstreamProtocols?: ApiProtocol[] | null; extraHeaders?: Record<string, string> | null;
  httpProxy?: string | null; priceMultiplier?: number | null; notes?: string | null;
  /** Only the cloud groups are taken: `vertex` ({ project, location }) and `aws` ({ region?, service? }). */
  settings?: Record<string, unknown> | null;
}
export interface ProviderUpdate {
  name: string; apiKey: string; endpoints: TemplateEndpoint[]; preferredUpstreamProtocols: ApiProtocol[];
  authScheme: AuthScheme; extraHeaders: Record<string, string>; httpProxy: string | null; priceMultiplier: number;
  priceKey: string | null; settings: Record<string, unknown>; enabled: boolean; notes: string | null;
}
/** Body of one provider connection test; every field is optional (the server fills in the defaults). */
export interface ProviderTestRequest {
  modelId?: string | null;
  /**
   * Upstream protocol; defaults to the provider's preferred one. `openai-images` tests the model on the OpenAI Images API
   * (model + prompt only; needs an openai-chat / openai-responses endpoint) — it is not an `ApiProtocol`.
   */
  protocol?: ApiProtocol | 'openai-images' | null;
  stream?: boolean;
  prompt?: string | null;
  maxOutputTokens?: number;
  /** `openai-images` only: `auto` or WIDTHxHEIGHT; null leaves it to the upstream. */
  imageSize?: string | null;
  /** `openai-images` only: auto | low | medium | high | standard | hd; null leaves it to the upstream. */
  imageQuality?: string | null;
  /** `openai-images` only: `generate` (default) tests images/generations; `edit` uploads a small built-in picture to images/edits. */
  imageOperation?: 'generate' | 'edit' | null;
  /** `imageOperation: 'edit'` only: the picture to upload, base64 (PNG / JPEG / WebP, at most 4 MB); null uploads the built-in red circle. */
  imageInput?: string | null;
  /** Image tests only: also return the resulting pictures in the `done` event (`images`) — for one test looked at, not a batch. */
  imagePreview?: boolean;
  /** `openai-images` only: pictures to ask for, 1 to 4. */
  imageCount?: number;
}
/** The "done" event of a test stream: whether it worked, what it cost in time, and what came back. */
export interface ProviderTestDone {
  ok: boolean; error?: string | null; httpStatus?: number | null;
  /** Milliseconds to the upstream response headers; null when the request never reached one. */
  httpMs?: number | null;
  /** Milliseconds to the first token of the answer; null when the upstream sent none. */
  ttftMs?: number | null;
  totalMs?: number | null;
  text: string; reasoning: string;
  /** The upstream body as received (credentials redacted, truncated past 256 KiB). */
  raw: string; rawTruncated: boolean; contentType?: string | null;
  /** The upstream response headers, credentials redacted. */
  headers?: Record<string, string> | null;
  /** Image tests asked with `imagePreview`: the resulting pictures, base64 (never in `raw`, the request log or a capture). */
  images?: { mime: string; data: string }[] | null;
  responseModel?: string | null; requestId: string;
  usage?: { inputTokens: number; outputTokens: number; raw?: unknown } | null;
}
export interface RemoteModel { id: string; displayName?: string | null; linkedSystemModelId?: string | null; alreadyAdded: boolean }

export type FieldOrigin = "inherited" | "overridden" | "unset";
export interface ModelOverrides {
  displayName?: string | null; contextWindow?: number | null; maxOutputTokens?: number | null;
  capabilities?: ModelCapabilities | null; pricing?: PricingSchedule | null;
}
/** A provider's model: only modelId is required, everything else is inherited from the linked system model. */
export interface ProviderModel {
  id: number; providerId: string; modelId: string; systemModelId?: string | null; enabled: boolean; sortOrder: number;
  overrides: ModelOverrides;
  effective: { displayName: string; contextWindow?: number | null; maxOutputTokens?: number | null; capabilities: ModelCapabilities };
  origins: Record<"displayName" | "contextWindow" | "maxOutputTokens" | "capabilities" | "pricing", FieldOrigin>;
  pricingSource: BillingResult["pricingSource"]; priceKey?: string | null; multiplier: number;
  effectivePricing?: PricingSchedule | null;
}
// GET /api/providers/{id}/models -> ProviderModel[]
// POST /api/providers/{id}/models body {modelIds: string[]} -> ProviderModel[]   (auto-links system models)
// PATCH /api/providers/{id}/models/{pmId} body {systemModelId?, overrides?, enabled?} -> ProviderModel
//    (send overrides with a field set to null to "reset to inherited")
// DELETE /api/providers/{id}/models/{pmId}

// ---------- clients ----------
export type ClientKind =
  | "codex" | "claude-code" | "gemini-cli" | "opencode" | "claude-desktop" | "grok-build"
  | "pi" | "hermes-agent" | "minimax-code" | "copilot-cli" | "vscode-copilot"
  | "crush" | "qwen-code" | "droid" | "kimi-code" | "zed"
  | "vscode-insiders" | "vscodium" | "omp" | "mimo-code" | "deepseek-harness" | "workbuddy" | "workbuddy-ai" | "muse-code" | "nextcowork" | "paseo" | "zcode" | "tkcode"
  | "openchamber" | "deveco-code" | "stepcode" | "aside" | "omo" | "prime-agent" | "mu" | "mothx" | "penguin-harness" | "antigravity-cli" | "antigravity" | "dim" | "command-code" | "fx" | "goose"
  | "zoo-code" | "jetbrains-air" | "air-ide" | "copilot-jetbrains" | "codebuddy" | "qoder" | "qoder-cn" | "t3code" | "pencil" | "openpencil" | "raycast" | "obsidian"
  | "reasonix" | "morph" | "jcode" | "vibe" | "empryo" | "nanobot" | "miniq" | "paimon" | "cline" | "grok-app" | "atomcode" | "snow" | "ante" | "craft-agents" | "tuanjie-cowork"
  | "openchamber" | "deveco-code" | "stepcode" | "aside" | "omo" | "prime-agent" | "mu" | "mothx" | "penguin-harness" | "antigravity-cli" | "antigravity" | "dim" | "command-code" | "fx" | "goose" | "liveagent" | "openmausbot" | "astrbot" | "qwenpaw" | "openclaw" | "openbot" | "octopus";
/** How a managed client connects: through Astra's gateway or directly to one configured provider. */
export type ClientConnectionMode = 'gateway' | 'direct';
/** Machine-readable reason why a client/provider pair cannot use direct-provider mode. */
export type DirectRejectReason =
  | 'client_requires_gateway'
  | 'client_no_api_key'
  | 'auth_oauth_subscription'
  | 'auth_plugin'
  | 'auth_aws_sigv4'
  | 'auth_gcp_service_account'
  | 'auth_api_key_header'
  | 'missing_api_key'
  | 'full_url_unsupported'
  | 'auth_protocol_mismatch'
  | 'protocol_incompatible';
/** One provider bound to a client; the list order is the routing order (first = primary). */
export interface ClientBinding { providerId: string; accountId?: string | null }
/**
 * GET /api/clients/summary -> ClientSummary[]: name, enabled flag and primary binding from the database alone (no config
 * file, drift or install check). The desktop tray polls it; the console uses the full ClientInfo list.
 */
export interface ClientSummary {
  kind: string; name: string; enabled: boolean; providerId?: string | null; accountId?: string | null;
  connectionMode?: ClientConnectionMode;
}
export interface ClientInfo {
  kind: ClientKind; name: string; protocol: ApiProtocol;
  availability: "available" | "coming_soon"; availabilityReason?: string | null; mode: "switch" | "coexist";
  detection: { installed: boolean; configExists: boolean; version?: string | null; configPaths: string[] };
  status: "disabled" | "enabled" | "drifted"; enabled: boolean;
  /** providerId / accountId: the primary binding (first of `bindings`). */
  providerId?: string | null; accountId?: string | null; selectedModel?: string | null; extras: Record<string, unknown>;
  /**
   * Every bound provider in routing order: a request goes to the first one that serves the requested model id (one of
   * its enabled models, or its model mapping onto one), else to the first.
   */
  bindings?: ClientBinding[] | null;
  appliedAt?: string | null; warnings: string[]; requiresRestart: boolean;
  /** Enabled, not drifted, but Astra would now write different values (e.g. the gateway port changed). */
  configOutdated?: boolean;
  /** Token written into this client's config (as "<token>.<kind>"); "default" when never chosen. */
  tokenId?: string | null;
  install?: ClientInstall | null;
  /** Client-specific options this client supports (stored in extras.options); empty or absent = none. */
  options?: ClientOptionDescriptor[] | null;
  /** Config files the client cannot read as they are; POST /api/clients/{kind}/repair fixes them. */
  repairs?: ConfigRepair[] | null;
  /**
   * The protocols a model of this client can be configured with, the default first; absent when every model uses
   * `protocol`. Each model uses its native protocol (extras.models[id].protocols, preferred first) when the client speaks
   * it, unless the user chose another in extras.protocolOverrides.
   */
  protocols?: ApiProtocol[] | null;
  /** Connection mode written by Astra: "gateway" (default) or "direct" (direct to one provider). */
  connectionMode?: ClientConnectionMode;
  /** Whether this client kind supports direct-provider mode. */
  supportsDirectMode?: boolean;
}
/**
 * A file the client reads as strict JSON that holds a comment or a trailing comma (the first one at `line`). The repair
 * removes only those, after backing the file up.
 */
export interface ConfigRepair { file: string; problem: 'trailing-comma' | 'comment'; line: number }
/**
 * One client-specific option. scope "config": written into the client's own config on apply; "gateway": applied by the
 * gateway to that client's requests. type "bool" | "int" | "enum"; default "" = leave the client alone.
 * choices are allowed values for enums, or optional UI presets for integers (legacy custom numbers remain valid).
 */
export interface ClientOptionDescriptor {
  key: string; type: 'bool' | 'int' | 'enum'; default: string; scope: 'config' | 'gateway'; choices?: string[] | null;
}
/**
 * How the client is installed and kept up to date. latestVersion comes from the npm registry or the client's own
 * feed (only after POST /api/clients/check-updates). blocker: why install/update is unavailable — "npm-missing",
 * "vscode-missing", "script-missing" or "external-install" (installed another way, no updater of its own).
 */
export interface ClientInstall {
  method: "npm" | "vscode-extension" | "script" | "manual";
  package?: string | null; homepageUrl: string;
  installed: boolean; executable?: string | null; version?: string | null;
  latestVersion?: string | null; latestCheckedAt?: string | null; latestError?: string | null; updateAvailable: boolean;
  installCommand?: string | null; updateCommand?: string | null; updateVia?: "npm" | "self" | null;
  blocker?: "npm-missing" | "vscode-missing" | "script-missing" | "external-install" | "shadowed" | null; busy: boolean;
  /** npm's global directories are not writable for this user (root-owned): the npm command needs admin rights. */
  needsAdmin?: boolean;
  /** Astra can show the system's admin prompt (macOS osascript / Linux pkexec) and run npm elevated. */
  adminAvailable?: boolean;
  /** One-time terminal fix (`sudo chown -R "$(whoami)" …`) after which installs no longer need admin rights. */
  adminFixCommand?: string | null;
  /** Other copies of the command behind the one that runs (terminal PATH order); a newer one is shadowed. */
  otherCopies?: { path: string; version: string; newer: boolean }[] | null;
  /** The running copy is outside the user's terminal PATH (e.g. only in ~/.npm-global/bin). */
  notOnPath?: boolean;
  /**
   * What "uninstall" would run (npm uninstall -g for the npm copy that runs, code --uninstall-extension); null when
   * Astra will not uninstall it — script installs and apps (see homepageUrl), copies npm did not install, VS Code built-ins.
   */
  uninstallCommand?: string | null;
}
/**
 * hint — failed runs: "permission-denied" (npm -g cannot write its global directories), "admin-cancelled" (the admin
 * prompt was dismissed), "timeout"; succeeded runs that did not take effect: "shadowed" (the new version sits behind
 * an older copy on PATH), "unchanged", "not-on-path", "still-installed" (an uninstall left another copy). elevated: ran with admin rights (output may only arrive at the
 * end; cannot be stopped).
 */
export interface ClientInstallJob {
  kind: ClientKind; action: "install" | "update" | "uninstall"; state: "running" | "succeeded" | "failed" | "cancelled";
  command: string; startedAt: string; finishedAt?: string | null; exitCode?: number | null; log: string[];
  hint?: "permission-denied" | "admin-cancelled" | "timeout" | "shadowed" | "unchanged" | "not-on-path" | "still-installed" | null; elevated?: boolean;
}
// POST /api/clients/check-updates body {force?} -> ClientInfo[]
// POST /api/clients/{kind}/install body {action: "install"|"update"|"uninstall", elevated?} -> ClientInstallJob ; GET same path -> current/last job (404 none)
// (an uninstall of an enabled client first restores its original config, like POST …/disable)
// POST /api/clients/{kind}/install/cancel -> ClientInstallJob
/** tokenId: omitted keeps the client's current token (default token when it has none). */
export interface EnableRequest {
  providerId?: string | null; model?: string | null; extras?: Record<string, unknown> | null;
  tokenId?: string | null; connectionMode?: ClientConnectionMode | null; accountId?: string | null;
}
export interface ConfigChange { file: string; format: "toml" | "json" | "env" | "yaml"; keyPath: string; before?: string | null; after?: string | null }
export interface ConfigPreview { changes: ConfigChange[]; diffs: { file: string; unifiedDiff: string }[]; warnings: string[] }
export interface DisableResult { restored: string[]; drifted: string[]; client: ClientInfo }
/** `details` of a 409 because the provider a client would use is switched off; `pluginOff`: its plugin is turned off. */
export interface DisabledProviderDetails { providerId: string; providerName: string; pluginOff: boolean }
/** `details` of a 409 because a client/provider pair cannot use direct-provider mode. */
export interface DirectUnsupportedDetails { reason: DirectRejectReason; providerId?: string | null; providerName?: string | null }
export interface BackupInfo { id: string; createdAt: string; files: string[]; firstWrite: boolean }
// GET /api/clients -> ClientInfo[]
// PUT /api/clients/{kind}/binding body {providerId} -> ClientInfo      (sets the primary provider; takes effect immediately)
// PUT /api/clients/{kind}/bindings body {bindings: ClientBinding[]} -> ClientInfo   (full provider list in routing order)
// POST /api/clients/{kind}/preview-enable body EnableRequest -> ConfigPreview
// POST /api/clients/{kind}/enable body EnableRequest -> ClientInfo
//   Both (and PUT …/binding) answer 409 {error, details: DisabledProviderDetails} when the provider is switched off.
// POST /api/clients/{kind}/disable -> DisableResult
// POST /api/clients/{kind}/force-restore -> DisableResult
// POST /api/clients/{kind}/repair -> ClientInfo   (fixes every file in `repairs`; nothing to fix is not an error)
// GET /api/clients/{kind}/backups -> BackupInfo[] ; POST /api/clients/{kind}/backups/{id}/restore -> ClientInfo
// GET /api/clients/{kind}/models -> string[]   (enabled models of every bound provider, each id once, for model pickers)
//   (only the client's shortlist when it has one; ?all=true lists every model it can reach, for the shortlist editor)
// PUT /api/clients/{kind}/shortlist body {models: string[]} -> ClientInfo   (empty clears it; kept in extras.modelShortlist)

// ---------- profiles ----------
/** One client inside a saved profile. */
export interface ProfileClient {
  kind: string; name: string; enabled: boolean; bindings: ClientBinding[]; model?: string | null; modelShortlist: string[];
}
/** A named snapshot of every configured client. `active`: applied (or saved) last; `drifted`: the clients no longer match it. */
export interface Profile {
  id: string; name: string; createdAt: string; updatedAt: string; clients: ProfileClient[]; active: boolean; drifted: boolean;
}
export type ProfileAction = 'enable' | 'update' | 'disable' | 'store' | 'unchanged' | 'skipped' | 'failed';
/** `reason`: for a skipped client not-installed | unavailable | unknown-client | no-provider; for a failed one the error. */
export interface ProfileStep {
  kind: string; name: string; action: ProfileAction; reason?: string | null; changes: ConfigChange[];
  diffs: { file: string; unifiedDiff: string }[]; notes: string[];
}
export interface ProfileDrop { kind: string; what: 'provider' | 'account' | 'token'; id: string; reason: 'missing' | 'disabled' }
/** GET /api/profiles/{id}/preview (nothing written) and POST /api/profiles/{id}/apply (the outcome). */
export interface ProfilePlan { profile: Profile; steps: ProfileStep[]; dropped: ProfileDrop[] }
// GET /api/profiles -> Profile[] ; POST /api/profiles {name} saves the current state ; PUT /api/profiles/{id} {name?, overwrite?}
// DELETE /api/profiles/{id} ; {id} also accepts the profile's name

// ---------- Claude Code direct connection (Astra launcher only) ----------
export type ClaudeDirectMode = "gateway" | "direct";
/**
 * One subscription account of the "Claude subscription (Pro/Max)" provider that the launcher can sign in with:
 * the tokens stay in Astra and never leave this machine.
 */
export interface ClaudeDirectAccount {
  id: string; name: string; email?: string | null; plan?: string | null;
  status: AccountStatus; enabled: boolean; telemetryEnabled: boolean;
}
/** Which connection the Astra launcher uses; the user's default `claude` is never changed by this selection. */
export interface ClaudeDirectState { mode: ClaudeDirectMode; accountId?: string | null; accounts: ClaudeDirectAccount[] }
/** Body of the mode / account selection; telemetryEnabled is the statistics consent of that account. */
export interface ClaudeDirectSelect { mode: ClaudeDirectMode; accountId?: string | null; telemetryEnabled?: boolean }
/**
 * One request a Claude Code session made on its own direct connection and reported to us. This is client
 * telemetry, not gateway traffic — prompts, responses and tool arguments are never stored. Money is
 * integer nano-USD, estimated by the client itself. profileId carries the Astra account id.
 */
export interface ClaudeDirectRequest {
  id: string; profileId: string; sessionId: string; accountUuid?: string | null; model: string;
  occurredAtUtc: string; status: "success" | "error";
  inputTokens: number; outputTokens: number; cacheReadTokens: number; cacheCreationTokens: number;
  durationMs?: number | null; estimatedCostNanoUsd?: number | null;
}
// GET /api/clients/claude-code/direct -> ClaudeDirectState   (accounts = the Claude subscription accounts)
// PUT /api/clients/claude-code/direct body ClaudeDirectSelect -> ClaudeDirectState
//   (direct requires an active, enabled account and Claude Code's gateway take-over to be off; else 409)
// GET /api/clients/claude-code/direct/accounts/{id}/requests -> ClaudeDirectRequest[]   (newest first, at most 100)
// These endpoints answer a loopback caller only; a remote one gets 403 (and the panel shows why).

// ---------- tokens ----------
/** Usage of one token: `today` from the request log (server-local day), `total` from lifetime counters. */
export interface TokenStats {
  costUsd: number; requests: number; inputTokens: number; outputTokens: number; totalTokens: number;
  cacheReadTokens: number; cacheWriteTokens: number;
  /** cacheReadTokens / inputTokens; null without input. */
  cacheHitRate?: number | null;
  /** Weighted output speed: output tokens / generation seconds of successful requests; null without data. */
  tps?: number | null;
}
/** A one-time join link just made (`POST /api/tokens/{id}/invites`): `link` carries the code, is shown once and holds no key. */
export interface TokenInviteCreated { id: string; link: string; expiresAt: string }
/** A join code of a token without the code itself. */
export interface TokenInvite {
  id: string; status: 'pending' | 'used' | 'expired' | 'revoked'; createdAt: string; expiresAt: string;
  usedAt: string | null; usedIp: string | null;
}
export interface Token {
  id: string; name: string; isDefault: boolean; enabled: boolean;
  /** e.g. "sk-astra-AbC123…" — the plaintext only comes from /reveal. */
  keyMasked: string;
  /** Provider (and pinned subscription account) for direct calls with the bare token; null = direct calls rejected. */
  providerId?: string | null; accountId?: string | null;
  createdAt: string; updatedAt: string; lastUsedAt?: string | null;
  /** Enabled clients whose config uses this token. */
  clients: ClientKind[];
  today: TokenStats; total: TokenStats;
  /** Usage caps; null = unlimited. */
  limits?: TokenLimits | null;
  /** Client kinds the key may be used with; null = any, [] = direct calls only. */
  allowedClients?: ClientKind[] | null;
  /** Where the token stands against each budget of `limits`. */
  limitUsage: TokenBudgetUsage[];
  /** Requests let through during the last minute (what the RPM cap counts). */
  recentRequests: number;
  /** Provider pool of direct calls (issue #2); null = `providerId` alone. `providerId` then holds its first member. */
  pool?: TokenPool | null;
  /** Ids of the upstream MCP servers the token may use through the MCP gateway; a deleted server's id may linger. */
  mcpServers?: string[] | null;
}
export type TokenPoolStrategy = 'failover' | 'round_robin' | 'weighted' | 'tiered' | 'least_busy';
export type TokenPoolSticky = 'session' | 'off';
/** healthy | cooling (rate limited / key rejected) | open / half_open (circuit) | no_account | disabled | missing (deleted). */
export type PoolMemberHealthState = 'healthy' | 'cooling' | 'open' | 'half_open' | 'no_account' | 'disabled' | 'missing';
export interface PoolMemberHealth { state: PoolMemberHealthState; until?: string | null; reason?: string | null }
export interface TokenPoolMember {
  providerId: string;
  /** Pinned account of an account-based provider; null = the provider's own selection. */
  accountId?: string | null;
  weight: number;
  tier: number;
  missing: boolean;
  health: PoolMemberHealth;
}
export interface TokenPool {
  strategy: TokenPoolStrategy;
  sticky: TokenPoolSticky;
  failover: boolean;
  maxAttempts: number;
  members: TokenPoolMember[];
}
/** The `pool` field of POST / PATCH: an empty member list clears direct calls, one member is just `providerId`. */
export interface TokenPoolInput {
  strategy: TokenPoolStrategy;
  sticky: TokenPoolSticky;
  failover: boolean;
  maxAttempts: number;
  members: { providerId: string; accountId?: string | null; weight: number; tier: number }[];
}
export type TokenLimitMetric = 'cost' | 'requests' | 'tokens';
export type TokenLimitPeriod = 'day' | 'week' | 'month' | 'total';
/** One cap: at most `limit` (USD for cost, a count otherwise) per period of the usage time zone. */
export interface TokenBudget { metric: TokenLimitMetric; period: TokenLimitPeriod; limit: number }
export interface TokenLimits { budgets: TokenBudget[]; rpm?: number | null }
export interface TokenBudgetUsage extends TokenBudget {
  used: number; remaining: number; usedPercent: number; exhausted: boolean;
  /** When the period resets; null for "total". */
  resetsAt?: string | null;
}
export interface TokenMutationResult { token?: Token | null; rewritten: ClientKind[]; skipped: ClientKind[] }
// GET /api/tokens -> Token[]
// GET /api/tokens/{id} -> Token
// POST /api/tokens body {name, providerId?, accountId? | pool?} -> Token
// PATCH /api/tokens/{id} body {name?, enabled?, providerId?, accountId? | pool?, limits?, allowedClients?} -> Token   (never touches client configs; pool and providerId are exclusive, a providerId patch drops the pool)
// Self-service, authenticated by the key itself (no admin session): GET /v1/astra/key, /v1/dashboard/billing/{subscription,usage}
// POST /api/tokens/{id}/reset -> TokenMutationResult   (new key; rewrites the configs of its enabled clients)
// POST /api/tokens/{id}/reveal -> {token}
// DELETE /api/tokens/{id} -> TokenMutationResult       (default token: 409; clients move to the default token)

// ---------- requests & stats ----------
/** "pending" only ever comes from the live feed: the gateway is still handling the request (never stored). */
export type RequestStatus = "success" | "upstream_error" | "gateway_error" | "client_cancelled" | "blocked" | "pending";
// GET /api/requests -> RequestPage (totalCostNanoUsd sums every matching request, all pages)
export interface RequestPage extends Page<RequestSummary> { totalCostNanoUsd: number }
/** What the prompt was made of, estimated (character shares of the request body scaled to the reported prompt tokens). */
export interface ContextParts { system: number; tools: number; history: number; latest: number }
/** Prompt tokens (input + cache) against the model's window at request time; `fill` = promptTokens / window (null without either). */
export interface ContextUsage {
  promptTokens: number; window?: number | null; fill?: number | null; cacheReadTokens: number;
  outputTokens: number; maxOutput?: number | null; parts?: ContextParts | null;
}
export interface RequestSummary {
  id: string; startedAtUtc: string; clientKind?: string | null; providerId?: string | null; providerName?: string | null;
  inboundProtocol: ApiProtocol; upstreamProtocol?: ApiProtocol | null; passthrough: boolean;
  requestedModel?: string | null; upstreamModel?: string | null; systemModelId?: string | null; stream: boolean;
  /** Model id declared by the raw upstream response; absent for old logs or unreported models. */
  responseModel?: string | null;
  status: RequestStatus; httpStatus?: number | null; ttftMs?: number | null; totalMs?: number | null; outputTps?: number | null;
  /** Reasoning effort the client explicitly set (verbatim, e.g. "high" / "xhigh" / "none"); null = unset or an older log. Never inferred. */
  reasoningEffort?: string | null;
  /** Explicit mode: Anthropic thinking.type ("adaptive" | "enabled" | "disabled") or Gemini semantics ("auto" for -1, "disabled" for 0). */
  reasoningMode?: string | null;
  /** Raw thinking budget tokens the client set (Anthropic budget_tokens, Gemini thinkingBudget > 0); never mapped to a level. */
  reasoningBudgetTokens?: number | null;
  /** Input total includes cache reads and writes; output total includes reasoning. */
  totalInputTokens: number; totalOutputTokens: number;
  cacheReadTokens: number; cacheWriteTokens: number; reasoningTokens: number;
  costNanoUsd: number; usageSource: "reported" | "missing";
  /** Token that authenticated the request (current name, or the snapshot once the token was deleted). */
  tokenId?: string | null; tokenName?: string | null;
  /** Subscription account that served the request (after any failover); name is null once the account is deleted. */
  accountId?: string | null; accountName?: string | null;
  /** Came through remote access (Cloudflare) rather than from this machine or its network; absent in older test fixtures. */
  remote?: boolean;
  /** The caller's address when it isn't this machine (the visitor's, for tunnel requests). */
  clientIp?: string | null;
  /** The conversation (tracing; .plan/observability.md §3.1). */
  sessionKey?: string | null;
  /** Live feed only: what the model is producing — thinking | writing | tool:<name>. */
  stage?: string | null;
  /** Where the call sits in the agent's loop (tracing): its turn, main / sidechain / aux, the call before it. */
  turnId?: string | null;
  callKind?: TraceCallKind | null;
  parentRequestId?: string | null;
  /** Live feed only: when each stage began — "thinking@1530,writing@6020,tool:Bash@9100" (ms since arrival). */
  phases?: string | null;
  /** Smart routing's decision, for a request to the virtual model only. */
  routing?: RequestRouting | null;
  /** How full the model's context window was; null for rows logged before it was kept. */
  context?: ContextUsage | null;
  /** Live feed only: the upstream attempts so far (the last one may still be in flight). */
  attempts?: RequestAttempt[] | null;
  /** Live feed only: why the request was sent — the user's input or tool results. */
  cause?: RequestCause | null;
}
/**
 * One upstream send of a request (an upstream.attempt span): the provider and account it went to, its status, why another
 * attempt followed (rate_limited_failover | auth_failover | auth_refresh | provider_failover | compression_rejected | stale_reasoning), and
 * when it ran (ms from the request's arrival; no endMs while in flight).
 */
export interface RequestAttempt {
  providerId?: string | null;
  providerName?: string | null;
  accountId?: string | null;
  status?: number | null;
  retry?: string | null;
  startMs: number;
  endMs?: number | null;
  error?: string | null;
}
/** One tool result a request carries: the tool (from the call it answers), its error mark (null: the protocol has none), its size. */
export interface ToolResultInfo {
  name?: string | null;
  error?: boolean | null;
  chars: number;
}
/** Why a request was sent. prompt: the start of the user's message, only while the traceContent setting is on. */
export interface RequestCause {
  kind: 'user' | 'tool_result';
  toolResults: ToolResultInfo[];
  prompt?: string | null;
}
/**
 * How smart routing sent one request (requests.routing_json). source: judge (judged now) | pin | turn (a session's or
 * turn's decision, reused) | fallback | breaker. fallbackReason is set whenever the fallback grade was used — also on a
 * reused decision of a turn that fell back; adjustedFrom when the caller could not use the grade first decided.
 */
export interface RequestRouting {
  grade: string;
  model: string;
  source: string;
  mode: string;
  confidence?: number | null;
  fallbackReason?: string | null;
  adjustedFrom?: string | null;
  /** This request's own judge call; absent when it made none. */
  judgeMs?: number | null;
  /** Why the caller could not use adjustedFrom (a GradeProblem). */
  adjustedReason?: string | null;
  /** A routing group's decision (source 'group'; grade is group/<slug>): why the member that served it stood first. */
  reason?: string | null;
}
export interface RequestUsageItem {
  tokenType: string; tokens: number; isPerCall: boolean; unitPrice: string; baseUnitPrice?: string | null;
  tierApplied: string; pricedAs?: string | null; multipliers?: string[] | null; costNanoUsd: number; note?: string | null;
}
export interface RequestDetail extends RequestSummary {
  serviceTier?: string | null; errorType?: string | null; errorMessage?: string | null; upstreamRequestId?: string | null;
  ttfbMs?: number | null; generationMs?: number | null;
  usageRaw?: unknown; pricingSnapshot?: PricingSchedule | null; pricingSource?: string | null; priceKey?: string | null;
  billingTrace: BillingTraceStep[]; billingDescription?: string | null; usageItems: RequestUsageItem[];
  userAgent?: string | null;
  /**
   * Present only when debug body capture was on for this request. Each part is cut to its first `previewLimit` bytes;
   * `sizes` are the whole parts' sizes, and GET /api/requests/{id}/bodies/{part} serves a whole part as text.
   */
  bodies?: { clientRequest?: string | null; upstreamRequest?: string | null; upstreamRequestHeaders?: string | null;
    upstreamResponse?: string | null; clientResponse?: string | null; sizes?: Partial<Record<RequestBodyKey, number | null>>;
    previewLimit?: number } | null;
  /** Privacy guard outcome (plan §6.7); present when the guard produced a report for this request. */
  privacy?: PrivacyReport | null;
}
// GET /api/requests?from=&to=&client=&token=&provider=&model=&status=&page=1&pageSize=50 -> Page<RequestSummary>
// GET /api/requests/{id} -> RequestDetail (served from the live feed while the request is in flight)
// GET /api/requests/{id}/bodies/{part} -> text/plain: one whole captured part (REQUEST_BODY_PARTS)
/** The captured parts of a request, in display order, and the part names of their whole-body endpoint. */
export const REQUEST_BODY_PARTS = {
  clientRequest: 'client-request',
  upstreamRequest: 'upstream-request',
  upstreamRequestHeaders: 'upstream-request-headers',
  upstreamResponse: 'upstream-response',
  clientResponse: 'client-response',
} as const;
export type RequestBodyKey = keyof typeof REQUEST_BODY_PARTS;
/** One frame of GET /api/requests/live (SSE): the in-flight snapshot first, then every change. */
export interface RequestLiveEvent {
  /** started / updated: the row as it stands now; persisted: the row is in the database and list queries return it. */
  type: "started" | "updated" | "persisted";
  request: RequestSummary;
}
export interface StatsSummary {
  range: Range; costUsd: number; requests: number; successRate: number;
  inputTokens: number; outputTokens: number;
  cacheReadTokens: number; cacheWriteTokens: number; reasoningTokens: number;
  avgTtftMs?: number | null;
}
export interface TimeseriesPoint { bucket: string; key: string; costUsd: number; requests: number; tokens: number }
/** inputTokens already includes cacheReadTokens; hit rate = cacheReadTokens / inputTokens. */
export interface TopModel { model: string; costUsd: number; requests: number; tokens: number; inputTokens: number; cacheReadTokens: number }
/**
 * One provider over a range (GET /api/stats/providers): the requests it answered, plus provider-pool failovers away from
 * it (its failed attempts) and to it (requests it took over).
 */
export interface ProviderStat {
  providerId: string; name?: string | null; requests: number; successRequests: number; successRate: number; costUsd: number;
  inputTokens: number; outputTokens: number; avgTtftMs?: number | null; failoversOut: number; failoversIn: number;
}
/** One local day of the activity heatmap; days without requests are absent. */
export interface DailyActivity { day: string; requests: number }
/** Live request-log rate over a trailing window, per minute: requests (in-flight included), tokens (completed only), and the window's cache-hit ratio (null without input tokens). */
export interface RateStats { rpm: number; tpm: number; cacheHitRate?: number | null; windowSeconds: number }
/**
 * One local day of spending, per provider and then model, most expensive first (GET /api/stats/daily-bill; the overview's
 * "daily bill"). Only requests routed to a provider count (failed ones too), so the totals are the providers' sums. `toUtc` is the moment of
 * generation for today, else the end of the day.
 */
export interface DailyBill {
  date: string; tzOffsetMinutes: number; fromUtc: string; toUtc: string; generatedAtUtc: string;
  costUsd: number; requests: number; successRequests: number; inputTokens: number; outputTokens: number;
  providers: DailyBillProvider[];
}
export interface DailyBillProvider {
  providerId: string; name: string; costUsd: number; requests: number; inputTokens: number; outputTokens: number;
  models: DailyBillModel[];
}
/** `model` is the catalog model, else the one the client asked for. */
export interface DailyBillModel { model: string; costUsd: number; requests: number; inputTokens: number; outputTokens: number }
// GET /api/stats/summary?range=&client=&token= -> StatsSummary
// GET /api/stats/timeseries?range=&groupBy=day|hour&by=model|provider|client|token&client=&token=&tzOffset= -> TimeseriesPoint[]
//    (tzOffset = viewer's UTC offset in minutes; buckets are local "yyyy-MM-dd" / "yyyy-MM-ddTHH:00")
// GET /api/stats/top-models?range=&limit=10&client=&token= -> TopModel[]
// GET /api/stats/activity-heatmap?days=365&client=&token=&tzOffset= -> DailyActivity[]
//    (a fixed window ending today, 30-730 days; it ignores the range selector's 今天/7d/30d/90d)
// GET /api/stats/daily-bill?date=yyyy-MM-dd&tzOffset= -> DailyBill (date defaults to today in that offset)
// GET /api/stats/rate?window=60&client=&token=&provider=&model=&status= -> RateStats
//    (a trailing window in seconds, 10-600; filters mirror /api/requests)
// `client` (a ClientKind) / `token` (a token id) narrow any stats call to those requests.

// ---------- privacy guard (M11) ----------
export type PrivacyAction = "off" | "warn" | "block" | "redact";
export interface PrivacyCustomRule { id: string; name: string; pattern: string; enabled: boolean }
export interface PrivacySettingsDto {
  enabled: boolean; dryRun: boolean; restoreResponses: boolean; defaultAction: PrivacyAction;
  /** Store masked match samples in the per-request report (originals are never stored either way). */
  recordSamples: boolean;
  /** Store the matched values themselves instead of masked previews (off by default; only while recordSamples is on). */
  recordFullSamples: boolean;
  /** Category (or custom rule id) → action override. */
  categoryActions: Record<string, PrivacyAction>;
  /** Client kind → default action for that client's requests. */
  clientDefaults: Record<string, PrivacyAction>;
  customRules: PrivacyCustomRule[];
}
export interface PrivacyRuleInfo { id: string; category: string; description: string }
export interface PrivacyOverview { settings: PrivacySettingsDto; rules: PrivacyRuleInfo[] }
// GET /api/privacy -> PrivacyOverview ; PUT /api/privacy body PrivacySettingsDto -> PrivacySettingsDto
export interface PrivacyHit {
  ruleId: string; category: string; action: Exclude<PrivacyAction, "off">; count: number;
  /** Masked previews of the matched values (e.g. "john••••om"); empty when sample recording is off. */
  samples?: string[];
}
/** `maskedText`: the input as a real request would carry it (placeholders in place of the matches); absent when nothing would be redacted. */
export interface PrivacyDryRunResult { blocked: boolean; hits: PrivacyHit[]; wouldRedact: number; categories: string[]; maskedText?: string | null }
/** Per-request guard outcome, stored in requests.privacy_json (originals of redacted values are never kept). */
export interface PrivacyReport { dryRun: boolean; blocked: boolean; redactions: number; hits: PrivacyHit[] }
// POST /api/privacy/dry-run body {text?, json?, clientKind?} -> PrivacyDryRunResult
// Every request also carries `privacy` in requests.privacy_json (hits/actions; originals are never stored).
/** One request that produced a guard outcome (privacy interception log). */
export interface PrivacyEvent {
  id: string; startedAtUtc: string; clientKind?: string | null; providerId?: string | null; providerName?: string | null;
  requestedModel?: string | null; status: RequestStatus; dryRun: boolean; blocked: boolean; redactions: number; hits: PrivacyHit[];
}
export interface PrivacyCategoryStat {
  category: string; requests: number; hits: number;
  warnHits: number; blockHits: number; redactHits: number;
}
// GET /api/privacy/events?from=&to=&client=&provider=&category=&action=&blocked=&page=1&pageSize=50 -> Page<PrivacyEvent>
export interface PrivacyEventStats { events: number; blocked: number; dryRun: number; redactions: number; categories: PrivacyCategoryStat[] }
// GET /api/privacy/events/stats?range=&client=&provider=&category=&action= -> PrivacyEventStats

// ---------- subscription accounts (M12) ----------
export type AccountStatus = "active" | "expired" | "revoked";
export interface QuotaWindow { usedPercent?: number; windowMinutes?: number; resetsAtUtc?: string | null }
export interface AccountQuota {
  fetchedAtUtc?: string | null;
  session?: QuotaWindow | null;   // Claude 5h / Codex primary window
  weekly?: QuotaWindow | null;    // Claude 7d / Codex secondary window
  credits?: { usedPercent?: number; resetsAtUtc?: string | null; monthlyLimit?: number | null; prepaidBalance?: number | null } | null; // Grok / Copilot premium requests
  planLabel?: string | null;
  /** GitHub Copilot: premium-request quota (Copilot bills premium requests, not tokens). */
  entitlement?: number | null;
  remaining?: number | null;
  overageUsed?: number | null;
  overagePermitted?: boolean | null;
  /** Copilot login reported by /copilot_internal/user. */
  account?: string | null;
}
export interface ProviderAccount {
  id: string; providerId: string; displayName: string; accountEmail?: string | null; plan?: string | null;
  status: AccountStatus; expiresAtUtc?: string | null; lastRefreshAtUtc?: string | null; createdAt: string;
  quota?: AccountQuota | null;
  /** codex 的额度重置卡快照（列表接口实时刷新）。 */
  credits?: ResetCreditList | null;
  /** User switch: a disabled account is never used for requests. */
  enabled: boolean;
  /** The account requests go to right now (unless a client / token pins another one). */
  isCurrent: boolean;
  /** Failover order (ascending); the list comes back sorted by it. */
  sortOrder: number;
  /** Rate-limited until then (automatic failover skips it meanwhile). */
  cooldownUntilUtc?: string | null;
  lastError?: string | null;
  /** oauth = a login (refreshable or long-lived token); api_key = a static key (never refreshed). */
  kind?: AccountKind;
  /** How the account was added; null for accounts older than the field. */
  source?: AccountSource | null;
  /** The account's own proxy; null = the provider's proxy, else the system proxy. */
  httpProxy?: string | null;
  /** Masked key of an api_key account (the key itself never crosses the wire). */
  keyMasked?: string | null;
  /** api_key accounts (a provider's key list): share of balanced traffic, 1-1000 (default 1). */
  weight?: number;
  /** api_key accounts: the one wire protocol the key is used for (null / absent = all). */
  protocol?: ApiProtocol | null;
  /** api_key accounts: the user's note. */
  notes?: string | null;
  /** claude_bridge accounts: the claude sign-in's config directory ("" = claude's default one). */
  claudeConfigDir?: string | null;
  /** The account's own warm-up setting (mode / times / weekdays) and the last warm-up; absent = follows the global one. */
  warmup?: { mode?: string; times?: string[]; weekdays?: number[]; last?: { at: string; result: string; message?: string } } | null;
}

/** POST /api/providers/{id}/keys: a provider's key list (settings.key_pool is true once it exists). Every write answers with the whole list. */
export interface ProviderKeyAdd {
  key: string; name?: string; protocol?: ApiProtocol; weight?: number; httpProxy?: string; notes?: string; enabled?: boolean;
}
// PATCH /api/providers/{id}/keys/{keyId}: omitted fields keep their value, "" clears protocol / httpProxy / notes, `key` replaces the secret
export interface ProviderKeyPatch {
  name?: string; key?: string; enabled?: boolean; protocol?: ApiProtocol | ''; weight?: number; httpProxy?: string; notes?: string;
}
// GET /api/providers/{id}/keys -> ProviderAccount[]  (empty while the provider holds its single key in the row)
// PUT /api/providers/{id}/keys/order body {ids}; POST /api/providers/{id}/keys/{keyId}/activate; DELETE /api/providers/{id}/keys/{keyId}

/** Finished requests, with the cost saved by model billing at request time (integer nano-USD). */
export interface ProviderUsageTotals {
  requests: number;
  inputTokens: number;
  outputTokens: number;
  /** Input + output; cache and reasoning tokens are already included. */
  tokens: number;
  costNanoUsd: number;
}

export interface ProviderAccountUsage {
  /** Omitted / null for a provider's own API key. */
  accountId?: string | null;
  total: ProviderUsageTotals;
  today: ProviderUsageTotals;
}

/** GET /api/providers/{id}/usage; today follows the configured usage time zone. */
export interface ProviderUsage {
  day: string;
  timeZone: string;
  accounts: ProviderAccountUsage[];
}

export type AccountKind = "oauth" | "api_key" | "plugin" | "claude_bridge";
export type AccountSource = "login" | "local" | "token" | "batch" | "plugin" | "claude_bridge";
/** How a provider's accounts (logins, plugin sign-ins, API keys) are chosen; smart / pace / usage look at the quota each has left. */
export type SwitchMode = 'manual' | 'failover' | 'balanced' | 'smart' | 'pace' | 'usage';

// ---------- Claude bridge and window warm-up (linked update 36) ----------
/** GET|PUT /api/claude-bridge[/settings]: how the claude program is run. */
export interface ClaudeBridgeSettings { binaryPath?: string | null; maxRuns: number; idleMinutes: number }
export interface ClaudeRun { id: string; pid?: number | null; model: string; state: 'busy' | 'idle' | 'parked'; since: string; configDir: string }
export interface ClaudeBridgeStatus {
  found: boolean; path?: string | null; version?: string | null; source?: 'settings' | 'path' | 'installer' | null;
  settings: ClaudeBridgeSettings; runs: ClaudeRun[]; claudeProviderId?: string | null; clientPolicy?: 'claude-code-only' | 'any' | null;
}
/** GET /api/claude-bridge/accounts/{id}/signin — who `claude auth status` says is signed in. */
export interface ClaudeSignIn { known: boolean; loggedIn: boolean; email?: string | null; plan?: string | null; method?: string | null; organization?: string | null; error?: string | null }
export interface ClaudeBridgeLogin { url?: string | null; state: 'waiting' | 'done' | 'failed' | 'none'; message?: string | null }
export type WarmupMode = 'daily' | 'auto' | 'off';
/** GET|PUT /api/warmup. Weekdays: 0 = Sunday … 6 = Saturday, empty = every day. */
export interface WarmupSettings { enabled: boolean; mode: WarmupMode; times: string[]; weekdays: number[]; claude: boolean; codex: boolean; timeZone: string }
export interface WarmupAccount {
  providerId: string; providerName: string; accountId: string; accountName: string; family: 'claude' | 'codex';
  mode: 'inherit' | WarmupMode; times?: string[] | null; weekdays?: number[] | null;
  lastAt?: string | null; lastResult?: 'ok' | 'skipped' | 'failed' | null; lastMessage?: string | null; nextAt?: string | null; warmed: boolean;
}
export interface WarmupRun { accountId: string; result: 'ok' | 'skipped' | 'failed'; message?: string | null; at: string }
/** Who may use a subscription provider and how its accounts switch. */
export interface SubscriptionPolicy {
  clientPolicy: 'claude-code-only' | 'any';
  switchMode: SwitchMode;
  /** Claude Pro/Max subscription: the client policy is shown (and defaults to Claude Code only). */
  claudeSubscription: boolean;
  /** Non-Claude-Code callers present a Claude Code identity (see the gateway's ClaudeCodeMimicry). */
  mimicClaudeCode: boolean;
}
// GET|PUT /api/providers/{id}/subscription-policy  (PUT body: Partial<{clientPolicy, switchMode, mimicClaudeCode}>) -> SubscriptionPolicy
// POST /api/provider-accounts/{id}/activate -> ProviderAccount[]   (409 {error, status} when the login is dead)
// PATCH /api/provider-accounts/{id} body {enabled?, displayName?, httpProxy? ("" clears)} -> ProviderAccount[]
// PUT /api/providers/{id}/accounts/order body {ids} -> ProviderAccount[]
/** One rate-limit reset card (codex); `status` is available | redeemed | expired. */
export interface ResetCredit {
  id: string; reset_type?: string | null; is_supported_by_plan?: boolean | null; status: string;
  granted_at?: string | null; expires_at?: string | null; redeemed_at?: string | null;
  title?: string | null; description?: string | null;
}
export interface ResetCreditList {
  credits?: ResetCredit[] | null; available_count?: number | null; total_earned_count?: number | null;
  history_enabled?: boolean | null;
}
// GET /api/provider-accounts/{id}/reset-credits -> ResetCreditList
export interface ResetCreditResult { account: ProviderAccount; quota?: AccountQuota | null }
// POST /api/provider-accounts/{id}/reset-credits/{creditId}/consume -> ResetCreditResult
// GET /api/providers/{id}/accounts -> ProviderAccount[]   (tokens never leave the server)
// POST /api/provider-accounts/{id}/refresh -> ProviderAccount (409 {error, status} when refresh failed)
// POST /api/provider-accounts/{id}/quota -> ProviderAccount (501 {error} when the family has no probe)
// DELETE /api/provider-accounts/{id}
export type SubscriptionLoginStart =
  | { mode: "pkce"; state: string; authorizeUrl: string }
  | { mode: "device"; state: string; userCode: string; verificationUrl?: string | null; interval: number }
  // Server-mediated flow (ZAI CLI): open the authorize URL, then the server polls until done.
  | { mode: "cli"; state: string; authorizeUrl: string; interval: number }
  // Manual paste (Claude): the client's registered redirect_uri is not a loopback address, so the
  // authorization page shows the code and the user pastes it back to finish the login.
  | { mode: "paste"; state: string; authorizeUrl: string };
// POST /api/providers/{id}/accounts/login body {accountId?, httpProxy?} -> SubscriptionLoginStart
//   (httpProxy becomes the new account's own proxy; 400 {error} when it is not a valid proxy URL)
//   (400 {error, needsVerification: true} while the provider's OAuth flow is unverified)
// POST /api/providers/{id}/accounts/login/{state}/complete body {code} -> {status:"done", account}
//   (400 {status:"error", error} when the pasted code could not be exchanged)
export type SubscriptionPollResult =
  | { status: "pending" | "slow_down" }
  | { status: "done"; account: ProviderAccount }
  | { status: "expired" | "denied" | "error"; error?: string | null };
// POST /api/providers/{id}/accounts/login/{state}/poll -> SubscriptionPollResult
/** A `codex login` already present on this machine (~/.codex/auth.json); tokens never cross the wire. */
export interface LocalCodexLogin {
  available: boolean; accountEmail?: string | null; plan?: string | null; detail?: string | null;
}
// GET /api/subscription/codex/local-login -> LocalCodexLogin
export interface ImportedCodexAccount {
  account: ProviderAccount; quota?: AccountQuota | null;
  /** Set when the account was imported but its first verification failed. */
  warning?: string | null;
}
// POST /api/providers/{id}/accounts/import-codex -> ImportedCodexAccount
/**
 * A GitHub authorization already present on this machine (the VS Code GitHub session, GH_TOKEN, or the
 * Copilot plugin config) that could back a Copilot account; the token itself never crosses the wire.
 */
export interface LocalCopilotLogin {
  available: boolean; source?: string | null; detail?: string | null;
}
// GET /api/subscription/copilot/local-login -> LocalCopilotLogin
export interface ImportCopilotRequest {
  /** A GitHub token the user pasted; omitted/empty means "probe this machine". */
  token?: string | null;
  /** Adopts the token into an existing account row instead of creating a new one. */
  accountId?: string | null;
}
// POST /api/providers/{id}/accounts/import-copilot body ImportCopilotRequest -> ImportedCodexAccount
export interface BatchCopilotImportRequest {
  /** GitHub tokens, one per line (commas / whitespace also separate; `#` lines are comments). */
  tokens: string;
}
export type BatchImportStatus = "imported" | "updated" | "duplicate" | "invalid_format" | "failed" | "ready";
/** What an import entry was recognised as. */
export type CredentialKind =
  | "refresh_token" | "setup_token" | "api_key" | "github_token" | "copilot_token" | "claude_credentials" | "codex_auth_json";
export interface BatchImportItem {
  /** 1-based position in the parsed input. */
  index: number;
  /** The masked token (first / last four characters); the full token is never returned. */
  source: string;
  status: BatchImportStatus;
  /** Failure / duplicate reason, or a warning on an imported account. */
  message?: string | null;
  account?: ProviderAccount | null;
  kind?: CredentialKind | null;
}
export interface BatchImportResult {
  items: BatchImportItem[]; imported: number; duplicates: number; failed: number;
}
// POST /api/providers/{id}/accounts/import-copilot/batch body BatchCopilotImportRequest -> BatchImportResult
/** What a provider's account import accepts; `formats` are ids the UI turns into hints. */
export interface AccountImportInfo { supported: boolean; apiKey: boolean; formats: string[]; maxBatch: number }
// GET /api/providers/{id}/accounts/import-info -> AccountImportInfo
export interface AccountImportRequest {
  /** One entry per line, or a credentials JSON document. */
  text: string;
  /** Read every entry as an API key. */
  asApiKey?: boolean;
  /** Classify and de-duplicate only (status "ready"); nothing is sent upstream or written. */
  dryRun?: boolean;
  /** Proxy for the imported accounts (empty = follow the provider). */
  httpProxy?: string;
}
// POST /api/providers/{id}/accounts/import body AccountImportRequest -> BatchImportResult
//   (dry run: `imported` counts the entries that would be imported)
//   (400 {error} when empty, over 200 tokens, or the provider is not GitHub Copilot)
// POST /api/providers/{id}/accounts/export -> AccountExport (plaintext credentials, one per line, each after a `# name` comment;
//   the text is what the import above reads back; `skipped` = accounts with nothing exportable, e.g. plugin sign-ins)
export interface AccountExport { text: string; count: number; skipped: number }

// ---------- settings ----------
export type QualifyScope = "all" | "shared";
export type RequestCompression = "default" | "zstd" | "gzip" | "br" | "deflate" | "none";
export interface Settings {
  locale: "zh" | "en"; debugBodies: boolean; bodyRetentionDays: number; requestRetentionDays: number | null;
  /** Record conversation content in traces: tool-call arguments, the start of the prompt and of the reply (off by default). */
  traceContent?: boolean;
  effortBudgets: { low: number; medium: number; high: number }; streamIdleTimeoutSec: number;
  /** Keep the system from idle sleep while gateway requests are in flight; released ~30 s after the last one (off by default). */
  preventSleep?: boolean;
  /** A client bound to several providers retries a failed request on the next bound provider serving the model (default on). */
  clientProviderFailover?: boolean;
  /** Copilot refused a Responses request's reasoning from an earlier session: resend once without its encrypted content (default on). */
  stripStaleReasoning?: boolean;
  /** Largest request body the gateway accepts, in MiB (1-1024, default 64). */
  maxRequestBodyMb?: number;
  /** Provider-qualified model ids (`model@alias`): model lists tell providers apart and a qualified id goes to that provider (off by default). */
  providerQualifiedModels?: boolean;
  /** Sidebar entries hidden from the menu (the pages still open by address); Settings cannot be hidden. */
  hiddenNav?: string[];
  /** Between a model id and its provider's alias while providerQualifiedModels is on (1-8 characters, no whitespace; default "@"). */
  modelProviderSeparator?: string;
  /** Which ids carry the alias while providerQualifiedModels is on: only those several providers serve ("shared", default) or every one ("all"). */
  modelQualifyScope?: QualifyScope;
  /** Currency amounts are shown in (ISO code; default USD). Money stays USD underneath; a currency needs a rate in currencyRates. */
  displayCurrency?: string;
  /** Exchange rates typed by the user: code to units of that currency per 1 USD (decimal strings). Astra never fetches rates. */
  currencyRates?: Record<string, string>;
  /** Release channel for updates: stable (default) or the opt-in preview channel (previews plus every stable). */
  updateChannel: "stable" | "preview"; updateAutoCheck: boolean;
  /** Request body coding for providers that compress (e.g. ChatGPT subscription's zstd): default = each provider's own; none = off. */
  requestCompression: RequestCompression;
  /** false = gateway calls work without a token (served via the default token). */
  requireGatewayKey: boolean;
  /** Background balance / quota refresh of API-key providers, minutes (0 = off; providers may override). */
  quotaAutoIntervalMinutes: number;
  /** Background quota refresh of subscription accounts, minutes (0 = off, otherwise at least 10). */
  subscriptionQuotaIntervalMinutes: number;
  /** Time zone token budgets' days / weeks / months follow; null = the server's local zone. */
  usageTimeZone: string | null;
  /** Read-only: the zone actually in use. */
  effectiveUsageTimeZone: string;
  /** Outbound proxy: system = env vars, then the OS setting; custom = proxyUrl; direct = never. Providers' own proxy wins. */
  proxyMode: ProxyMode; proxyUrl: string | null; proxyUsername: string | null; hasProxyPassword: boolean;
  /** NO_PROXY-style hosts, comma separated, that stay direct in custom mode. */
  proxyBypass: string | null;
  /** Plugin market registry: null = the Astra site's (pluginMarketDefaultUrl), "" = only the cached and built-in copies. */
  pluginMarketUrl: string | null;
  /** Read-only: the registry used while pluginMarketUrl is null. */
  pluginMarketDefaultUrl: string;
  /** Read-only here (changed via CLI / config.json): */
  port: number; host: string; dataDir: string; gatewayBaseUrl: string;
}
export type ProxyMode = "system" | "custom" | "direct";
/** proxyPassword is write-only (null / "" clears it); reads only report hasProxyPassword. */
export type SettingsPatch = Partial<Settings> & { proxyPassword?: string | null; updateAutoApply?: boolean };
// GET /api/settings -> Settings ; PATCH /api/settings body SettingsPatch -> Settings

/** POST /api/settings/proxy/test body. Null / omitted proxy fields mean the saved settings; the password is never echoed back. */
export interface ProxyTestRequest {
  mode?: ProxyMode;
  url?: string | null;
  username?: string | null;
  password?: string | null;
  useSavedPassword?: boolean;
  bypass?: string | null;
  target?: string;
}

/** POST /api/settings/proxy/test result: the effective path and the probe's outcome. */
export interface ProxyTestResult {
  success: boolean;
  mode: ProxyMode;
  source: "custom" | "environment" | "system" | "direct";
  proxy: string | null;
  bypassed: boolean;
  target: string;
  statusCode: number | null;
  latencyMs: number;
  errorStage: "timeout" | "dns" | "connect" | "tls" | "proxy" | "http" | "network" | null;
  error: string | null;
  egressIp: string | null;
}

// ---------- remote access (Cloudflare Tunnel) ----------
// GET /api/tunnel -> TunnelStatus ; PUT /api/tunnel body TunnelConfig -> TunnelStatus ;
// POST /api/tunnel/start | /api/tunnel/stop -> TunnelStatus
export type TunnelMode = "quick" | "named";
export type TunnelState = "off" | "downloading" | "starting" | "connected" | "reconnecting";
export interface TunnelStatus {
  /** False inside a container: cloudflared runs as a sidecar there. */
  supported: boolean;
  /** Switched on (and started again with the server). */
  enabled: boolean;
  state: TunnelState;
  /** The address remote clients use; a quick tunnel's is known once cloudflared reports it. */
  publicUrl?: string | null;
  error?: string | null;
  connectedAt?: string | null;
  mode: TunnelMode;
  hostname?: string | null;
  hasToken: boolean;
  allowAdmin: boolean;
  /** Where a named tunnel's public hostname must point in the Cloudflare dashboard. */
  originUrl: string;
  cloudflared: {
    path?: string | null; version?: string | null; downloading: boolean; progress?: number | null;
    error?: string | null; asset?: string | null;
    /** Host being downloaded from right now. */
    source?: string | null;
    /** path is the user's own cloudflared (setting or ASTRA_CLOUDFLARED), not the downloaded copy. */
    installed?: boolean;
    /** ASTRA_CLOUDFLARED chose it; the settings have no effect. */
    fromEnvironment?: boolean;
  };
  download: { downloadSource: TunnelDownloadSource; downloadBaseUrl?: string | null; cloudflaredPath?: string | null };
  checks: { passwordSet: boolean; blocker?: string | null };
  /** cloudflared's recent output, oldest first. */
  log: string[];
}
/** Partial update; token is write-only ("" clears it). */
/** auto = GitHub, then the Astra site's mirror; custom = downloadBaseUrl ({base}/{version}/{asset}). */
export type TunnelDownloadSource = "auto" | "github" | "astra" | "custom";
/** cloudflaredPath ("" = back to the downloaded copy) is accepted from this machine only. */
export interface TunnelConfig {
  mode?: TunnelMode; hostname?: string | null; token?: string; allowAdmin?: boolean;
  downloadSource?: TunnelDownloadSource; downloadBaseUrl?: string | null; cloudflaredPath?: string;
}
// POST /api/tunnel/cloudflared/detect -> a cloudflared on PATH (nothing saved); both null when none
export interface DetectedCloudflared { path?: string | null; version?: string | null }

// ---------- update feed ----------
// GET /api/update/status ; POST /api/update/check ; POST /api/update/apply (Docker with a container updater)
export interface UpdateStatus {
  current: string; available?: string | null; lastCheckAt?: string | null; notes?: string | null;
  error?: string | null; channel: "stable" | "preview"; autoCheck: boolean; feedConfigured: boolean;
  /** A Docker deployment with a container updater beside it (ASTRA_UPDATER_URL): the server installs updates itself. */
  containerUpdater?: boolean;
  /** With a container updater: install a newer version as soon as a check finds it. */
  autoApply?: boolean;
  /** The last request to the container updater: the version, when, and why it failed (updater-unreachable / updater-unauthorized / updater-http-N). */
  applyVersion?: string | null; applyRequestedAt?: string | null; applyError?: string | null;
}


// ---------- plugins (magpie-compatible: provider plugins, gateway middleware, agents, pi extensions) ----------
export type PluginKind = "provider" | "middleware" | "agent" | "pi" | "v2" | "ui" | "hooks";

/** A gateway middleware's hooks and counters, or why it didn't load. */
export interface MiddlewareState {
  hooks: string[]; events?: string[] | null; error?: string | null; calls: number; avgMicros: number; failures: number;
  lastError?: string | null;
}

/** The client a plugin adds (kind "plugin-<id>" on the Clients page), or why it didn't load. */
export interface PluginAgent { id?: string | null; kind?: string | null; name?: string | null; error?: string | null }

export interface Plugin {
  spec: string; name: string; shortName: string; version?: string | null; enabled: boolean; kinds: PluginKind[];
  source?: string | null; options?: Record<string, unknown> | null; optionsExample?: Record<string, unknown> | null;
  icon?: string | null; isPath: boolean; error?: string | null; middleware?: MiddlewareState | null; agent?: PluginAgent | null;
  /** A plain status, not an error: 'hooks-unsupported' = the package only declares magpie.hooks, which Astra does not drive yet. */
  notice?: string | null;
}

/** Bun, which provider plugins run on: where it is, whether it is being fetched, why the last fetch failed. */
export interface BunStatus { path?: string | null; version?: string | null; downloading: boolean; error?: string | null; target?: string | null }

// GET /api/plugins
/** off: ASTRA_PLUGINS=off on the server — none runs, none can be installed. */
export interface PluginList { plugins: Plugin[]; preferences: Record<string, string>; runtime: BunStatus; off?: boolean }

/** An install / update / removal, followed until it ends (GET /api/plugins/jobs/{id}). */
export interface PluginJob {
  id: string; action: string; target: string; state: "running" | "succeeded" | "failed"; startedAt: string;
  finishedAt?: string | null; log: string[]; error?: string | null; result?: string | null;
}

/** How the plugin host fared: the plugins it loaded, the provider ids each signs in to. */
export interface PluginHostStatus {
  running: boolean; startError?: string | null; goneReason?: string | null;
  plugins: { spec: string; error?: string | null; provides: string[]; servedBy: Record<string, string> }[];
  /** What plugins showed lately (their toasts), newest first. */
  recent?: { at: string; variant: string; title: string; message: string }[];
}

// GET /api/plugins/market — the registry of the plugin market (by default the Astra site's)
export interface MarketTarball { version: string; url: string; sha256: string; sha512?: string | null; size: number }
export interface MarketListing {
  package: string; name: string; icon?: string | null; kind: PluginKind; providers: string[]; replaces?: string | null;
  summary: Record<string, string>; latest?: string | null; description?: string | null; license?: string | null;
  /** What adding it installs when that isn't the package (github:owner/repo). */
  spec?: string | null;
  /** astra = published on the site, upstream = the community registry's list. */
  origin: "astra" | "upstream";
  author?: string | null; homepage?: string | null; repository?: string | null; tags: string[];
  /** The oldest Astra that can run it. */
  minAstraVersion?: string | null;
  /** Versions the market hosts itself, newest first; empty = installed from npm (or spec). */
  tarballs: MarketTarball[];
  /** 2 for a v2 plugin (registry pluginsV2): its permissions are asked for once it is installed. */
  apiVersion?: number;
  permissions?: string[] | null;
  /** The v1 plugins a v2 plugin takes over from (the update reminder). */
  replacesV1?: string[] | null;
  notes?: Record<string, string> | null;
}

// GET /api/plugins/search?q= — searched by the registry's host: its own entries, then npm and GitHub
export interface MarketSearchResult {
  spec: string; name: string; description?: string | null; version?: string | null; source: "astra" | "npm" | "github"; kind: PluginKind; stars: number;
}

/** A way a plugin provider signs in: "oauth" (a browser page) or "api" (a key). */
export interface PluginAuthMethod { index: number; type: "oauth" | "api" | string; label: string; placeholder?: string | null }

/** A question a sign-in method asks before it starts. */
export interface PluginPrompt {
  type: "text" | "select"; key: string; message: string; placeholder?: string | null;
  options?: { label: string; value: string; hint?: string | null }[] | null;
}

/** A browser sign-in under way: open the page; then paste the code it shows, or wait for the plugin to notice. */
export interface PluginSignIn {
  id: string; state: "waiting" | "done" | "failed"; url?: string | null; instructions?: string | null; pasteCode: boolean;
  deviceCode?: string | null; account?: string | null; error?: string | null;
  /** The plugin's own CLI already opened the page: the console must not open it again. */
  opened?: boolean;
}

/** An account's allowance, as the plugin tells it. A moment is ISO text, epoch seconds or epoch milliseconds (design/plugin-v2 08); the v1 host's is ISO. */
export interface PluginUsage {
  plan?: string | null; until?: number | string | null; error?: string | null; user?: string | null;
  windows?: { name: string; used?: number | null; resetsAt?: number | string | null; display?: string | null; amount?: number | null; limit?: number | null; unit?: string | null; aside?: boolean | null }[] | null;
}

/** A plugin provider's daily check-in: whether its plugin presses one, whether it is on, each account's result today. */
export interface PluginCheckinState {
  supported: boolean; on: boolean;
  accounts: { accountId: string; account: string; day?: string | null; outcome?: "claimed" | "done" | "ineligible" | "inactive" | "captcha" | "failed" | null; message?: string | null; credit?: number | null; streak?: number | null; at?: string | null }[];
}

// GET /api/plugins/import-magpie ; POST /api/plugins/import-magpie {signIns?} -> PluginJob
export interface MagpieImportPreview {
  found: boolean; path: string; signIns: number; error?: string | null;
  plugins: { spec: string; off: boolean; hasOptions: boolean; installed: boolean }[];
}

// ---------- alerts & webhooks ----------
// GET/POST /api/webhooks, PATCH/DELETE /api/webhooks/{id}, POST /{id}/secret, POST /{id}/test, GET /{id}/deliveries
// POST /api/webhook-deliveries/{id}/redeliver
// GET /api/alerts/events, GET/POST /api/alerts/rules, PATCH/DELETE /api/alerts/rules/{id}, GET /api/alerts/states?firing=
/** generic = Astra's signed JSON; the others render the alert as that platform's bot message. */
export type WebhookFormat = 'generic' | 'feishu' | 'dingtalk' | 'wecom' | 'slack' | 'discord';
/** A delivery target; the secret only as hasSecret, custom headers by name only. */
export interface Webhook {
  id: string; name: string; url: string; format: WebhookFormat; enabled: boolean; timeoutSec: number; useProxy: boolean; hasSecret: boolean;
  headerNames: string[]; createdAt: string; updatedAt: string;
}
/** Create / secret reset: a generated (generic) secret is shown this once; null for bot formats. */
export interface WebhookSecret { webhook: Webhook; secret?: string | null }
export type WebhookDeliveryStatus = 'pending' | 'success' | 'failed';
export interface WebhookDelivery {
  id: string; webhookId: string; ruleId?: string | null; event: string; status: WebhookDeliveryStatus; attempts: number;
  nextAttemptAt?: string | null; httpStatus?: number | null; error?: string | null; responseSnippet?: string | null;
  payload?: Record<string, unknown> | null; createdAt: string; finishedAt?: string | null;
}
export type AlertSubjectType = 'provider' | 'account' | 'token';
export interface AlertParam { name: string; kind: 'number' | 'choice' | 'text'; choices?: string[] | null; default?: number | null; required: boolean }
export interface AlertEvent { id: string; subjectType: AlertSubjectType; params: AlertParam[] }
export interface AlertRule {
  id: string; name: string; enabled: boolean; event: string;
  /** Subject ids; null = every subject of the event's type. */
  subjects?: string[] | null;
  condition: Record<string, string | number>;
  notifyResolved: boolean; repeatMinutes?: number | null; cooldownMinutes: number; webhookIds: string[];
  /** Subjects the rule is firing for right now. */
  firing: number;
  createdAt: string; updatedAt: string;
}
export interface AlertState {
  ruleId: string; ruleName: string; event: string; subjectType: AlertSubjectType; subjectId: string; subjectName: string;
  state: 'firing' | 'ok'; value?: Record<string, unknown> | null; changedAt: string; lastNotifiedAt?: string | null;
}

// ---------- token self-service (GET /v1/astra/key, authenticated by the token itself) ----------
export interface KeyUsage { requests: number; successRequests: number; costUsd: number; inputTokens: number; outputTokens: number }
export interface KeyInfo {
  name: string; keyPrefix: string; enabled: boolean; allowedClients?: string[] | null; directCall: boolean; timeZone: string;
  limits: (TokenBudgetUsage & { unit: string })[];
  rpm?: { limit: number; used: number } | null;
  usage: { today: KeyUsage; week: KeyUsage; month: KeyUsage; total: KeyUsage };
  daily: (KeyUsage & { day: string })[];
}

/** Why a request failed, as a token holder may see it (never the message, which can name the upstream). */
export type KeyErrorCategory =
  | 'cancelled' | 'blocked' | 'limit' | 'timeout' | 'rate_limited' | 'auth' | 'unavailable' | 'invalid_request' | 'unsupported' | 'internal' | 'other';
/** One request of the holder's own log (GET /v1/astra/key/requests): metadata only, `model` is what the client asked for. */
export interface KeyRequest {
  id: string; time: string; model?: string | null; client?: string | null; stream: boolean;
  status: Exclude<RequestStatus, 'pending'>; httpStatus?: number | null; errorCategory?: KeyErrorCategory | null;
  inputTokens: number; outputTokens: number; cacheReadTokens: number; cacheWriteTokens: number; reasoningTokens: number;
  costUsd: number; ttftMs?: number | null; totalMs?: number | null;
}
export interface KeyRequestPage { items: KeyRequest[]; nextBefore?: string | null }
export type KeyStatsRange = 'today' | '7d' | '30d' | '90d';
export interface KeyUsageBy { requests: number; successRequests: number; costUsd: number; inputTokens: number; outputTokens: number; avgTtftMs?: number | null }
/** GET /v1/astra/key/stats?range= — the holder's statistics in the usage time zone. */
export interface KeyStats {
  range: KeyStatsRange; timeZone: string; from: string; retentionDays?: number | null;
  summary: {
    requests: number; successRequests: number; successRate: number; costUsd: number; inputTokens: number; outputTokens: number;
    cacheReadTokens: number; cacheWriteTokens: number; reasoningTokens: number; avgTtftMs?: number | null;
  };
  series: { bucket: string; requests: number; costUsd: number; inputTokens: number; outputTokens: number }[];
  models: (KeyUsageBy & { model?: string | null })[];
  clients: (KeyUsageBy & { client?: string | null })[];
  errors: { category: KeyErrorCategory; count: number }[];
}

// ---------------------------------------------------------------- traces (/api/traces, .plan/observability.md §4)

export type TraceRange = 'live' | '1h' | '24h';
export type TraceCallKind = 'main' | 'sidechain' | 'aux';
export type TraceLinkSource = 'new_turn' | 'tool_call' | 'session' | 'inferred';
export type TraceSpanStatus = 'ok' | 'error' | 'unset';

export interface TraceSpan {
  requestId: string;
  spanId: string;
  parentSpanId?: string | null;
  /** gateway.request | gateway.route | gateway.body | gateway.middleware | gateway.privacy | gateway.resolve | gateway.encode | upstream.attempt | gateway.response */
  name: string;
  kind: 'server' | 'internal' | 'client';
  /** Microseconds from the request's arrival. */
  startUs: number;
  durationUs: number;
  status: TraceSpanStatus;
  statusMessage?: string | null;
  attributes?: Record<string, string | number | boolean> | null;
  events?: { name: string; offset_us: number; attributes?: Record<string, string | number | boolean> }[] | null;
}

/** One gateway call with its agent links. */
export interface TraceCall {
  id: string;
  startedAtUtc: string;
  clientKind?: string | null;
  providerId?: string | null;
  providerName?: string | null;
  accountId?: string | null;
  accountName?: string | null;
  inboundProtocol: ApiProtocol;
  upstreamProtocol?: ApiProtocol | null;
  passthrough: boolean;
  stream: boolean;
  requestedModel?: string | null;
  upstreamModel?: string | null;
  responseModel?: string | null;
  status: RequestStatus;
  httpStatus?: number | null;
  errorType?: string | null;
  errorMessage?: string | null;
  ttfbMs?: number | null;
  ttftMs?: number | null;
  totalMs?: number | null;
  generationMs?: number | null;
  outputTps?: number | null;
  totalInputTokens: number;
  totalOutputTokens: number;
  cacheReadTokens: number;
  reasoningTokens: number;
  costNanoUsd: number;
  upstreamRequestId?: string | null;
  traceId?: string | null;
  parentSpanId?: string | null;
  sessionKey?: string | null;
  chainKey?: string | null;
  turnId?: string | null;
  parentRequestId?: string | null;
  step?: number | null;
  callKind?: TraceCallKind | null;
  linkSource?: TraceLinkSource | null;
  finishReason?: string | null;
  toolCalls: number;
  reasoningEffort?: string | null;
  reasoningMode?: string | null;
}

export interface TraceRequest {
  request: TraceCall;
  inFlight: boolean;
  spans: TraceSpan[];
  parent?: TraceCall | null;
  children: TraceCall[];
}

export interface TraceSession {
  sessionKey: string;
  clientKind?: string | null;
  firstAtUtc: string;
  lastAtUtc: string;
  requests: number;
  turns: number;
  errors: number;
  costNanoUsd: number;
  inputTokens: number;
  outputTokens: number;
  providerIds: string[];
  active: boolean;
}

export interface TraceTurn {
  turnId: string;
  startedAtUtc: string;
  requests: number;
  errors: number;
  costNanoUsd: number;
  durationMs: number;
}

export interface TraceSessionDetail {
  session: TraceSession;
  turns: TraceTurn[];
  turnId?: string | null;
  calls: TraceCall[];
  spans: TraceSpan[];
}

export interface TraceStage {
  name: string;
  p50Us?: number | null;
  p95Us?: number | null;
  samples: number;
}

export interface TraceAccount {
  id: string;
  name: string;
  /** ok | cooldown | expired | revoked | disabled */
  status: string;
  enabled: boolean;
  cooldownUntilUtc?: string | null;
  seenAtUtc?: string | null;
  remainingRequests?: string | null;
  remainingTokens?: string | null;
  limitRequests?: string | null;
  /** Upstream attempts this account made in the window, and how many failed. */
  attempts?: number;
  errors?: number;
}

export interface TraceProviderNode {
  providerId: string;
  name: string;
  icon?: string | null;
  templateId?: string | null;
  requests: number;
  errors: number;
  attempts: number;
  rateLimited: number;
  failovers: number;
  perMinute: number;
  ttfbP95Ms?: number | null;
  accounts: TraceAccount[];
}

export interface TraceClientNode {
  clientKind?: string | null;
  requests: number;
  errors: number;
  perMinute: number;
  activeSessions: number;
}

export interface TraceTopology {
  range: TraceRange;
  windowMinutes: number;
  gateway: {
    requests: number;
    errors: number;
    inFlight: number;
    overheadP50Us?: number | null;
    overheadP95Us?: number | null;
    failovers: number;
    stages: TraceStage[];
  };
  clients: TraceClientNode[];
  providers: TraceProviderNode[];
}

// ---------- smart routing (plan §5.7) ----------

/** The wire dialect of the judge: TypeSafe System One (Jev, and the hosts that serve it) or OpenAI Decisions. */
export type JudgeProtocol = 'typesafe' | 'openai';
/** When the judge is asked: once per session (the default) or for every new user turn. */
export type RoutingMode = 'session' | 'turn';

export interface SmartRoutingJudge {
  protocol: JudgeProtocol;
  /** The saved address; null/absent = the dialect's own. */
  baseUrl?: string | null;
  effectiveBaseUrl: string;
  hasApiKey: boolean;
  apiKeyMasked?: string | null;
  model: string;
  timeoutMs: number;
  /** Replaces the built-in question; null/absent = built-in. */
  instructions?: string | null;
}

/** One rung of the ladder, cheapest first: what the judge reads, and the model its requests go to. */
export interface SmartRoutingGrade {
  id: string;
  name: string;
  description: string;
  model: string;
  /** The provider the model was picked from, which the grade's requests go to; null while no provider serves the model. */
  providerId?: string | null;
}

export interface SmartRoutingRules {
  mode: RoutingMode;
  sessionTtlMinutes: number;
  fallbackGrade: string;
  minConfidence: number;
  contextTurns: number;
  maxChars: number;
}

export interface JudgeProtocolInfo {
  id: JudgeProtocol;
  defaultBaseUrl: string;
  defaultModel: string;
}

/**
 * The last fresh decisions under the current settings (a decision a session or turn keeps is not counted again):
 * outcomes maps "judge" — routed as the judge said — and each fallback reason ("timeout", "low_confidence", "breaker" …) to a count.
 */
export interface SmartRoutingRecent {
  total: number;
  outcomes: Record<string, number>;
  /** Median time of the judge calls that answered; null when none did. */
  medianJudgeMs?: number | null;
  lastFallback?: string | null;
  lastFallbackAt?: string | null;
}

/** GradeProblems: why a caller cannot use a grade. */
export type GradeProblem = 'token_limited' | 'provider_missing' | 'provider_off' | 'claude_code_only' | 'model_not_served';

/** A caller (client kind, or token name) that cannot use grade, why, and the grade it was given instead. */
export interface SmartRoutingUnreachable {
  caller: string;
  grade: string;
  model: string;
  /** null when the caller could use no grade at all. */
  usedGrade?: string | null;
  count: number;
  lastAt: string;
  /** Absent from a server built before reasons were reported. */
  reason?: GradeProblem | string;
  providerName?: string | null;
}

export interface SmartRouting {
  enabled: boolean;
  virtualModel: string;
  judge: SmartRoutingJudge;
  grades: SmartRoutingGrade[];
  rules: SmartRoutingRules;
  /**
   * breakerOpen: the judge kept failing and is being left alone for a while; pins: sessions holding a grade. recent and
   * unreachable are absent from a server built before them.
   */
  status: { breakerOpen: boolean; pins: number; recent?: SmartRoutingRecent; unreachable?: SmartRoutingUnreachable[] };
  defaultInstructions: string;
  protocols: JudgeProtocolInfo[];
}

/** Partial update: what is left out stays. judge.apiKey is write-only ("" clears it); grades replaces the whole list. */
export interface SmartRoutingJudgeUpdate {
  protocol?: JudgeProtocol;
  baseUrl?: string;
  apiKey?: string;
  model?: string;
  timeoutMs?: number;
  instructions?: string;
}
export interface SmartRoutingUpdate {
  enabled?: boolean;
  virtualModel?: string;
  judge?: SmartRoutingJudgeUpdate;
  grades?: SmartRoutingGrade[];
  rules?: Partial<SmartRoutingRules>;
}
export interface SmartRoutingTestRequest {
  text: string;
  /** The judge and grades as they are being edited (unsaved); what is left out is taken from the saved ones. */
  judge?: SmartRoutingJudgeUpdate;
  grades?: SmartRoutingGrade[];
}
export interface SmartRoutingTestResult {
  ok: boolean;
  grade?: string | null;
  gradeName?: string | null;
  model?: string | null;
  confidence?: number | null;
  /** The confidence reaches rules.minConfidence: a request would go to model rather than the fallback grade. */
  confident?: boolean | null;
  probabilities?: Record<string, number> | null;
  judgeModel?: string | null;
  latencyMs: number;
  inputTokens: number;
  outputTokens: number;
  /** timeout | network | auth | rate_limited | overloaded | bad_request | bad_response */
  failure?: string | null;
  message?: string | null;
  /**
   * How long a request would have waited for this answer: the timeout, plus the connect allowance when the call had to
   * open its connection (newConnection). The test waits longer; latencyMs above this means a request would have fallen back.
   */
  limitMs: number;
  newConnection: boolean;
}
/** A model id a grade can be given, with the provider that serves it. */
export interface RoutingModel {
  id: string;
  name: string;
  providerId: string;
  providerName: string;
}
/** One reason a save was refused (error.details.problems); code is stable, message is the server's English. */
export interface RoutingProblem {
  code: string;
  message: string;
  field?: string | null;
}

// ---------- routing groups (magpie parity): virtual models group/<slug> ----------

export type RoutingGroupMode = 'smart' | 'order' | 'rotate' | 'usage' | 'pace' | 'weight';
export type RoutingGroupStays = 'auto' | 'session' | 'turn' | 'off' | 'strict';
/** A provider/model target (provider is a provider id on read; id, alias or name on write) or another group (its slug). */
export interface RoutingGroupMember {
  provider?: string | null;
  model?: string | null;
  group?: string | null;
  weight: number;
}
export interface RoutingGroup {
  id: string;
  slug: string;
  /** The model id clients use: group/<slug>. */
  modelId: string;
  name: string;
  mode: RoutingGroupMode;
  stays: RoutingGroupStays;
  enabled: boolean;
  listed: boolean;
  members: RoutingGroupMember[];
  createdAt: string;
  updatedAt: string;
}
/** POST (name required) / PATCH body; omitted fields stay, members replaces the list; the slug never changes. */
export interface RoutingGroupWrite {
  name?: string;
  slug?: string;
  mode?: RoutingGroupMode;
  stays?: RoutingGroupStays;
  enabled?: boolean;
  listed?: boolean;
  members?: RoutingGroupMember[];
}
export type RoutingGroupHealth = 'healthy' | 'cooling' | 'open' | 'half_open' | 'no_account' | 'off' | 'missing' | 'group';
export interface RoutingGroupMemberStatus {
  key: string;
  providerId?: string | null;
  providerName?: string | null;
  model?: string | null;
  group?: string | null;
  weight: number;
  health: RoutingGroupHealth;
  coolingUntil?: string | null;
  /** The fullest quota window's used share; null when no figure is known (or it is stale). */
  usedPercent?: number | null;
  window?: string | null;
  resetsAt?: string | null;
  /** Share of that window left per hour until it renews. */
  pace?: number | null;
  lastUsed?: string | null;
  recent: number;
  /** model_missing | provider_missing | provider_off | group_missing */
  problem?: string | null;
}
export interface RoutingGroupStatus {
  id: string;
  slug: string;
  lastDecisionAt?: string | null;
  lastReason?: string | null;
  members: RoutingGroupMemberStatus[];
}

/** One tool call a response made; arguments (JSON text, cut at 4 KB) only while the traceContent setting was on. */
export interface TraceToolCall {
  name: string;
  id?: string | null;
  arguments?: string | null;
}

/** One request of the 链路追踪 activity feed (GET /api/traces/activity): why it was sent, where it went, what came back. */
export interface TraceActivity {
  request: RequestSummary;
  step?: number | null;
  finishReason?: string | null;
  errorMessage?: string | null;
  toolCallCount: number;
  cause?: RequestCause | null;
  attempts: RequestAttempt[];
  reasoningMs?: number | null;
  reasoningChars?: number | null;
  textChars?: number | null;
  reply?: string | null;
  toolCalls: TraceToolCall[];
}

// ---------- MCP gateway (issue #29) ----------

export type McpTransport = 'http' | 'sse';
export type McpAuthType = 'none' | 'header' | 'oauth';
/** What the last contact with an upstream showed. */
export type McpServerStatus = 'unknown' | 'ok' | 'needs_auth' | 'auth_error' | 'unreachable' | 'version_unsupported';

export interface McpOAuthState { authorized: boolean; issuer?: string | null; scope?: string | null; updatedAt?: string | null }

/** An upstream MCP server. Header values are never returned, only their names. */
export interface McpServer {
  id: string; slug: string; name: string; transport: McpTransport; url: string; authType: McpAuthType;
  headerNames: string[]; enabled: boolean; timeoutSeconds: number;
  status: McpServerStatus; statusMessage?: string | null;
  /** The protocol version the last connection settled on, e.g. "2026-07-28" or "2025-11-25". */
  protocolVersion?: string | null; checkedAt?: string | null;
  oauth?: McpOAuthState | null;
  /** How many gateway tokens may use the server. */
  boundTokens: number; createdAt: string; updatedAt: string;
}

/** Body of a create / patch. `headers`: name → value; a name whose value is null keeps the stored value. */
export interface McpServerInput {
  name?: string; slug?: string; url?: string; transport?: McpTransport; authType?: McpAuthType;
  headers?: Record<string, string | null>; enabled?: boolean; timeoutSeconds?: number;
}

export interface McpTestResult { ok: boolean; status: McpServerStatus; message?: string | null; protocolVersion?: string | null; toolCount: number; tools: string[] }
export interface McpGatewaySettings { enabled: boolean; allowedOrigins: string[]; endpoint: string; allowRemoteAdmin: boolean }
/** Where to authorize Astra at an upstream; null `authorizationUrl` = nothing to do (`message` says why). */
export interface McpOAuthStart { authorizationUrl?: string | null; message?: string | null }
export type McpErrorCategory = 'tool' | 'needs_auth' | 'unreachable' | 'timeout' | 'needs_input' | 'protocol';
export interface McpCall {
  id: number; at: string; tokenId: string; tokenName?: string | null; serverId: string; serverSlug: string; tool: string;
  durationMs: number; ok: boolean; errorCategory?: McpErrorCategory | null; frontEra?: 'modern' | 'legacy' | null;
}

// ---------- provider backup (issue #33) ----------
export type BackupSecrets = 'none' | 'passphrase' | 'plaintext';
/** The exported file as the server wrote it; the page only reads `secrets` and `providers.length`, everything else is passed back untouched. */
export interface BackupFile {
  format: string; version: number; secrets: BackupSecrets; providers: unknown[]; [key: string]: unknown;
}
export type BackupItemStatus = 'new' | 'sameHost' | 'same' | 'invalid';
export interface BackupPreviewItem {
  index: number; name: string; status: BackupItemStatus; modelCount: number; endpoints?: { protocol: string; baseUrl: string }[];
  authScheme?: string; hasKey: boolean; keyMasked?: string | null; existing?: { id: string; name: string }; error?: string; ignored: string[];
}
export interface BackupPreview { secrets: BackupSecrets; items: BackupPreviewItem[] }
export interface BackupImportResult { added: { id: string; name: string }[]; skipped: { index: number; reason: string }[] }
export interface WebDavStatus { configured: boolean; url: string; username: string; hasPassword: boolean; folder: string }

// ---------- the MCP gateway entry in Claude Code / Codex (issue #34) ----------
export type ClientMcpState = 'missing' | 'applied' | 'drifted' | 'conflict';
/** Where a client stands with the `astra` MCP entry; never carries the token's key. */
export interface ClientMcpEntry {
  kind: ClientKind; state: ClientMcpState; file: string; url?: string | null; tokenId?: string | null; tokenName?: string | null;
  gatewayEnabled: boolean; gatewayUrl: string; error?: string | null;
}

/** Where an MCP server definition stands in one client; `wanted` = it is meant to be there. */
/** `project` is the project directory the entry is in (empty for the client's own file); `state` is `project-missing` when that directory is gone. */
export interface LocalMcpPlacement { kind: ClientKind; wanted: boolean; state: ClientMcpState | 'project-missing'; file: string; error?: string | null; project?: string }
export type LocalMcpTransport = 'stdio' | 'http';
/**
 * An MCP server Astra writes into clients' own MCP lists (a local stdio command or a remote address); Astra never runs or proxies it.
 * Environment and header values never come back, only their names.
 */
export interface LocalMcpServer {
  id: string; name: string; transport: LocalMcpTransport; command: string; args: string[]; envNames: string[]; url: string; headerNames: string[];
  enabled: boolean; clients: ClientKind[]; placements: LocalMcpPlacement[]; projects?: string[] | null;
}
/** `env` / `headers`: omitted keeps the stored values on update; an empty object clears them. */
export interface LocalMcpServerInput {
  name: string; transport?: LocalMcpTransport; command?: string; args?: string[]; env?: Record<string, string>; url?: string;
  headers?: Record<string, string>; enabled?: boolean; clients?: ClientKind[]; projects?: string[];
}
/** An entry already in a client's MCP list that Astra did not write. */
export interface LocalMcpCandidate { kind: ClientKind; name: string; transport: LocalMcpTransport; summary: string; importable: boolean; reason?: string | null; taken: boolean }
export interface LocalMcpImportResult { imported: LocalMcpServer[]; skipped: { kind: ClientKind; name: string; reason: string }[] }

// ---------- the resource library: Skills (.plan/resources-library.md) ----------
export interface SkillTarget { kind: ClientKind; supported: boolean; detected: boolean; dir?: string | null; readsShared: boolean; alsoReads: ClientKind[] }
/** `own`, `via-shared`, `via-<kind>` (through another client's folder) or `off`. */
export interface SkillClient { kind: ClientKind; state: string; how?: 'symlink' | 'junction' | 'copy' | null; modified: boolean }
/** `target` is `shared`, a client kind or `project` (a link inside `project`, whose directory may be gone: `projectMissing`). */
export interface SkillPlacement { path: string; target: string; how: string; origin: string; modified: boolean; missing: boolean; project?: string; projectMissing?: boolean }
export interface Skill {
  name: string; description: string; sourceKind: 'migrated' | 'local' | 'git'; sourceJson?: string | null; updatedAt: string;
  clients: SkillClient[]; placements: SkillPlacement[];
}
export interface FoundSkillLocation { path: string; target: string; hash: string; modified: string }
/** `unmanaged` is a real folder (can be migrated); `external` is a link to somewhere else (shown only). */
export interface FoundSkill {
  name: string; kind: 'unmanaged' | 'external'; locations: FoundSkillLocation[]; conflict: boolean; inLibrary: boolean; skillsCli: boolean; linkTarget?: string | null;
}
export interface SkillProjectDir { dir: string; clients: ClientKind[] }
export interface SkillLibrary { targets: SkillTarget[]; skills: Skill[]; found: FoundSkill[]; libraryDir: string; sharedDir: string; canCreate: boolean; projectDirs?: SkillProjectDir[] | null }
export interface SkillSwitchResult { done: boolean; needsConfirm: boolean; affected: ClientKind[] }
export interface SkillOutcome { name: string; ok: boolean; reason?: string | null }
export interface SkillMigratePreviewItem { name: string; locations: FoundSkillLocation[]; conflict: boolean; inLibrary: boolean; skip?: string | null }
export interface SkillMigrateItem { name: string; keep?: string | null }
export type SkillCandidateStatus = 'new' | 'exists' | 'differs' | 'invalid';
export interface SkillCandidate { name: string; description: string; status: SkillCandidateStatus; reason?: string | null }
export interface SkillProbeResult { probeId: string; skills: SkillCandidate[] }
export interface SkillProbeRequest { kind: 'git' | 'local'; source: string; ref?: string }
export interface SkillUpdate { name: string; url: string; ref?: string | null; current?: string | null; latest?: string | null; behind: boolean; edited: boolean; error?: string | null }
export interface SkillMarketEntry { source: string; skillId: string; name: string; installs: number; installed: boolean }
export interface SkillMarketResult { skills: SkillMarketEntry[]; registry: string; error?: string | null }
export interface SkillMarketSource { url: string; default: string }
/** `why` is `shared` (reads the shared directory) or `own` (the user's own astra-skills entry is there) when the router cannot be turned on. */
export interface SkillRouterClient { kind: ClientKind; supported: boolean; enabled: boolean; why?: 'shared' | 'own' | null; listed: number; entry?: string | null }

// ---------- the resource library: instructions, sub-agents, commands, hooks, environment variables (migration 0028) ----------
export type ResourceKind = 'instruction' | 'agent' | 'command' | 'hook' | 'env';
/** URL segment of each kind: /api/library/<segment>. */
export type ResourceSegment = 'instructions' | 'agents' | 'commands' | 'hooks' | 'env';
export interface ResourceTarget { client: ClientKind; project: string }
/** `applied`, `drifted` (changed since Astra wrote it), `missing`, `conflict`, `project-missing`, `unsupported`, `pending` or `off`. */
export type ResourceState = 'applied' | 'drifted' | 'missing' | 'conflict' | 'project-missing' | 'unsupported' | 'pending' | 'off';
export interface ResourceTargetState { client: ClientKind; project: string; state: ResourceState; path?: string | null; message?: string | null }
export interface ResourceItem {
  id: string; kind: ResourceKind; name: string; description: string; body: string; event?: string | null; matcher?: string | null; timeout: number;
  model?: string | null; enabled: boolean; targets: ResourceTargetState[]; updatedAt: string; lastError?: Record<string, string> | null;
}
export interface ResourceClient { kind: ClientKind; detected: boolean; path?: string | null; project: boolean }
export interface LibraryProject { path: string; name: string; exists: boolean }
export interface ResourceLibrary { kind: ResourceKind; clients: ResourceClient[]; items: ResourceItem[]; projects: LibraryProject[]; canWrite: boolean }
export interface ResourceInput {
  name: string; description?: string; body?: string; event?: string; matcher?: string; timeout?: number; model?: string; enabled?: boolean; targets?: ResourceTarget[];
}

// ---------- plugins v2 (design/plugin-v2): /api/plugins/v2 ----------
export interface PluginV2Route { path: string; view: string }
export interface PluginV2Page { plugin: string; id: string; title: string; icon?: string | null; nav: 'overview' | 'gateway' | 'resources' | 'tools' | 'plugins'; routes: PluginV2Route[] }
export interface PluginV2Slot { plugin: string; slot: string; view: string; title?: string | null }
export interface PluginV2MenuItem { plugin: string; menu: string; command: string; title: string; icon?: string | null }
export interface PluginV2Command { plugin: string; id: string; title: string; icon?: string | null; keybinding?: string | null }
export interface PluginV2Contributions {
  pages: PluginV2Page[]; slots: PluginV2Slot[]; menus: PluginV2MenuItem[]; commands: PluginV2Command[];
  settings: { plugin: string; view: string }[]; hooks: string[]; jobs: string[];
  /** 2.1 (design/plugin-v2 08): flows shown in a sheet, providers (their row ids) and clients (their kinds) */
  flows?: PluginV2Flow[] | null; providers?: PluginV2ProviderEntry[] | null; clients?: string[] | null;
}
export interface PluginV2Flow { plugin: string; id: string; view: string; title: string }
export interface PluginV2ProviderEntry { plugin: string; id: string; name: string; providerId: string; signInFlow?: string | null }
/** A settings field of a plugin's configuration (titles already in the caller's language). */
export interface PluginV2SettingField {
  name: string; type: 'string' | 'number' | 'integer' | 'boolean' | 'array' | 'object'; title: string; description?: string | null;
  default?: unknown; secret: boolean; widget?: string | null; unit?: string | null; minimum?: number | null; maximum?: number | null;
  pattern?: string | null; itemsType?: string | null; required: boolean; enum?: string[]; enumTitles?: string[];
}
export interface PluginV2Configuration { properties: PluginV2SettingField[]; groups: { title?: string | null; properties: string[] }[] }
export interface PluginV2 {
  id: string; spec: string; version: string; name: string; description?: string | null; icon?: string | null; publisher?: string | null;
  homepage?: string | null; license?: string | null; permissions: string[]; optionalPermissions: string[]; granted: string[]; missing: string[];
  /** Permissions that see or change the conversation, or reach the network: marked on the plugin page. */
  sensitive: string[];
  enabled: boolean; running: boolean; healthy: boolean; problem?: string | null; lastError?: string | null;
  contributes: PluginV2Contributions; configuration?: PluginV2Configuration | null; settings: Record<string, unknown>; secretsSet: string[];
  counters: Record<string, number>; warnings: string[]; dev: boolean; replaces: string[];
}
export interface PluginPermissionRequest { id: string; plugin: string; pluginName: string; permissions: string[]; at: string }
export interface PluginV2List { plugins: PluginV2[]; contributions: PluginV2Contributions; requests: PluginPermissionRequest[] }
export interface PluginV2Detail {
  plugin: PluginV2; activity: { at: string; call: string; target?: string | null; outcome: string }[];
  lines: { at: string; level: string; text: string }[];
}
/** A v1 plugin's v2 successor in the market: the update reminder (design/plugin-v2 07 §3). */
export interface PluginSuccessor {
  spec: string; v1Name: string; id: string; package: string; version: string; name: string; notes?: string | null; permissions: string[]; sensitive: string[];
}
export interface PluginV2Notification { id: number; plugin: string; title: string; body?: string | null; tone: string; at: string }

// ---------- built-in tools (web search, fetch, images; linked update 34) ----------

export interface SearchKey { id: string; masked: string; enabled: boolean; resting?: string | null; restUntil?: string | null }
export type SearchPick = 'turns' | 'order';
export interface SearchApi {
  vendor: string; name: string; enabled: boolean; pick: SearchPick; url?: string | null; keysUrl?: string | null; keyOptional: boolean;
  needsUrl: boolean; plugin: boolean; available: boolean; canReadQuota: boolean; keys: SearchKey[];
}
export interface SearchVendor { vendor: string; name: string; keysUrl?: string | null; keyOptional: boolean; needsUrl: boolean; plugin: boolean }
export interface SearchKeyQuota {
  keyId: string; known: boolean; unlimited: boolean; used: number; limit: number; of?: 'key' | 'plan' | null; plan?: string | null;
  paygoLeft: number; usedUp: boolean; error?: string | null;
}
export interface ToolsSettings {
  search: { onBehalf: boolean; mode: 'auto' | 'always'; resultCount: number; apis: SearchApi[]; available: SearchVendor[] };
  fetch: { maxBytes: number; timeoutSeconds: number; maxChars: number; allowPrivate: boolean };
  image: { model: string; size: string };
  mcpEndpoint: string;
}
export interface ToolsSettingsUpdate {
  search?: { onBehalf?: boolean; mode?: 'auto' | 'always'; resultCount?: number };
  fetch?: { maxBytes?: number; timeoutSeconds?: number; maxChars?: number; allowPrivate?: boolean };
  image?: { model?: string; size?: string };
}
export interface ToolInfo { name: string; title: string; description?: string | null; source: 'builtin' | 'plugin'; available: boolean; reason?: string | null }
export interface SearchTestResult { ok: boolean; source?: string | null; pages: number; elapsedMs: number; error?: string | null; firstTitle?: string | null }

// Whole-installation backup, restore and multi-machine sync: /api/backup/{info,export,preview,restore,auto}, /api/sync/*
// (mirrors Astra.Api.Contracts/BackupDtos.cs). Everything but status / info / a keyless export is for this machine only.
export interface FullBackupInfo { sections: Record<string, number>; version: string }
export interface FullBackupExportInput { sections?: string[]; includeKeys?: boolean; includeUsage?: boolean; passphrase?: string }
export interface FullBackupExport { name: string; content: string; encrypted: boolean; hasKeys: boolean; documents: number; warnings: string[] }
export type FullBackupSourceKind = 'file' | 'auto' | 'remote';
export type FullBackupMode = 'merge' | 'replace';
export interface FullBackupSource { source: FullBackupSourceKind; content?: string; name?: string; passphrase?: string; sections?: string[]; mode?: FullBackupMode }
export type FullBackupItemStatus = 'added' | 'changed' | 'removed' | 'unchanged';
export interface FullBackupItem { id: string; label: string; status: FullBackupItemStatus }
export interface FullBackupSectionPlan { section: string; added: number; changed: number; removed: number; unchanged: number; items: FullBackupItem[]; truncated: boolean }
export interface FullBackupPlan {
  createdAt: string; astraVersion: string; hasKeys: boolean; mode: FullBackupMode; available: string[]; sections: FullBackupSectionPlan[];
  notes: string[]; legacy: boolean; legacyJson?: string | null;
}
export interface FullBackupRestore { plan: FullBackupPlan; written: number; removed: number; skipped: string[]; errors: string[]; safetyBackup?: string | null; legacyJson?: string | null }
export interface AutoBackupFile { name: string; kind: 'auto' | 'restore' | 'update' | string; at: string; size: number; encrypted: boolean }
export interface AutoBackup { enabled: boolean; hours: number; keep: number; hasPassphrase: boolean; dir: string; files: AutoBackupFile[] }
export interface AutoBackupInput { enabled?: boolean; hours?: number; keep?: number; passphrase?: string; clearPassphrase?: boolean }
export type SyncKind = 'folder' | 'webdav' | 's3' | 'github';
export interface SyncTarget { kind: SyncKind | ''; url: string; username: string; hasSecret: boolean; folder: string; bucket: string; region: string; pathStyle: boolean; branch: string }
export interface SyncConflict { section: string; id: string; label: string; winner: 'local' | 'remote' | string; at: string; device: string }
export interface SyncStatus {
  enabled: boolean; configured: boolean; target: SyncTarget; hasPassphrase: boolean; intervalMinutes: number; sections: string[]; includeKeys: boolean; includeSignins: boolean;
  deviceId: string; lastSyncAt?: string | null; lastError?: string | null; lastPushed: number; lastPulled: number; running: boolean; conflicts: SyncConflict[]; tracked: number;
}
export interface SyncTargetInput { kind: SyncKind; url?: string; username?: string; secret?: string; folder?: string; bucket?: string; region?: string; pathStyle?: boolean; branch?: string }
export interface SyncConfigInput { target?: SyncTargetInput; passphrase?: string; intervalMinutes?: number; sections?: string[]; includeKeys?: boolean; includeSignins?: boolean; enabled?: boolean }
export interface SyncRun { pushed: number; pulled: number; dryRun: boolean; firstSync: boolean; conflicts: SyncConflict[]; items: FullBackupItem[]; errors: string[] }
export interface RemoteBackupInput { sections?: string[]; includeKeys?: boolean; includeUsage?: boolean; passphrase?: string }
