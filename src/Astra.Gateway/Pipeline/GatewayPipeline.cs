using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using Astra.Core;
using Astra.Core.Billing;
using Astra.Core.Clients;
using Astra.Core.Models;
using Astra.Core.Requests;
using Astra.Core.Routing;
using Astra.Gateway.Plugins;
using Astra.Gateway.Protocol;
using Astra.Gateway.Protocol.Anthropic;
using Astra.Gateway.Protocol.Chat;
using Astra.Gateway.Protocol.Responses;
using Astra.Gateway.Routing;
using Astra.Gateway.Tracing;
using Astra.Plugins.Host;
using Astra.Plugins.Middleware;
using Astra.Providers.Cloud;
using Astra.Providers.Subscription;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Astra.Gateway.Pipeline;

/// <summary>
/// The gateway request pipeline (plan §6): authenticate the local client key, pick the upstream endpoint,
/// forward (pass-through fast path) or translate through the IR, stream the answer back, and record timing,
/// usage and cost for every request. What it needs from its host is a contract (PipelineContracts.cs): the server's
/// SQLite-backed services, or the relay's per-request ones; a null optional feature is one the host does not have.
/// The OpenAI Images API (issue #17) is forwarded by the same pipeline: GatewayPipeline.Images.cs.
/// </summary>
public sealed partial class GatewayPipeline(
    IGatewayRouter router,
    CodecRegistry codecs,
    GatewayHttpClients http,
    IUpstreamAuthResolver auth,
    AccountScheduler scheduler,
    IEffectiveModelResolver models,
    IModelProtocolResolver modelProtocols,
    IGatewaySettings settings,
    PrivacyGuardService? privacy,
    BodyStore? bodies,
    IRequestSink usageWriter,
    LiveRequestFeed live,
    MiddlewareEngine? middleware,
    PluginFetchHandler? pluginTransport,
    TokenLimiter? limiter,
    TraceLinker linker,
    PoolRouting? pools,
    ProviderPoolScheduler poolScheduler,
    ProviderHealth health,
    ISmartRouter smartRouter,
    ILogger<GatewayPipeline> logger,
    RequestBodyLimits? bodyLimits = null,
    GroupRouter? groups = null,
    Astra.Gateway.ClaudeBridge.ClaudeBridgeHandler? claudeBridge = null,
    CopilotReasoningOpaqueCache? copilotOpaques = null)
{
    // A plugin provider's requests go through its plugin (PluginFetchHandler), not the network.
    private readonly HttpClient? _pluginClient = pluginTransport is null ? null : new(pluginTransport, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    // A Claude bridge account (linked update 36) is answered by the local claude program, not over the network.
    private readonly HttpClient? _bridgeClient = claudeBridge is null ? null : new(claudeBridge, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly RequestBodyLimits _bodyLimits = bodyLimits ?? RequestBodyLimits.Default;

    internal const long MaxRequestBytes = 64L * 1024 * 1024;
    private const int MaxErrorBodyBytes = 1024 * 1024;

    // Both wordings Copilot uses ("input item [ID] does not belong to this connection") end like this.
    private const string CopilotStaleInputItemMarker = "does not belong to this connection";
    private const string DefaultAnthropicVersion = "2023-06-01";

    /// <summary><c>astra.attempt.retry</c> of an attempt whose failure handed the request to the next pool member.</summary>
    public const string ProviderFailoverRetry = "provider_failover";

    /// <summary><c>astra.attempt.retry</c> of an attempt Copilot refused for stale reasoning, resent without its encrypted content.</summary>
    public const string StaleReasoningRetry = "stale_reasoning";
    private static readonly string UserAgent = $"Astra/{typeof(GatewayPipeline).Assembly.GetName().Version?.ToString(3) ?? "0"}";

    // Top-level Responses fields the ChatGPT (Codex) backend rejects with 400 "Unsupported parameter".
    private static readonly string[] CodexUnsupportedParams =
        ["user", "safety_identifier", "max_output_tokens", "temperature", "top_p", "prompt_cache_retention"];

    // Rate-limit state an attempt's response reports, kept on its span (.plan/observability.md §2.3).
    private static readonly string[] RateLimitHeaders =
    [
        "retry-after", "x-ratelimit-remaining-requests", "x-ratelimit-remaining-tokens", "x-ratelimit-limit-requests",
        "x-ratelimit-reset-requests", "anthropic-ratelimit-requests-remaining", "anthropic-ratelimit-tokens-remaining",
        "anthropic-ratelimit-unified-status", "anthropic-ratelimit-unified-reset",
    ];

    /// <summary>Handles one generation request (chat / responses / messages / generateContent).</summary>
    /// <param name="pathModel">Gemini: model from the URL.</param>
    /// <param name="pathStream">Gemini: streamGenerateContent (true) or generateContent (false).</param>
    /// <param name="pathAltSse">Gemini streaming: whether the client passed ?alt=sse (without it the answer is a JSON array).</param>
    public async Task HandleAsync(HttpContext ctx, ApiProtocol inbound, string? pathModel = null, bool? pathStream = null, bool? pathAltSse = null)
    {
        var sw = Stopwatch.StartNew();
        var ct = ctx.RequestAborted;
        var s = settings.Current;
        var record = new RequestRecord
        {
            Id = Ulid.NewUlid(),
            StartedAtUtc = DateTimeOffset.UtcNow,
            InboundProtocol = inbound.ToId(),
            UserAgent = Truncate(ctx.Request.Headers.UserAgent.ToString(), 300),
            Remote = Http.RequestOrigin.IsRemote(ctx),
            ClientIp = ClientIp(ctx),
        };
        ctx.Response.Headers["x-astra-request-id"] = record.Id;
        // Live request log: the request shows up the moment it arrives, then follows its progress.
        live.Start(record);
        var capture = s.DebugBodies && bodies is not null ? new BodyCapture() : null;
        // Tracing (.plan/observability.md §2): the request's spans, and where it sits in its agent's loop. The agent's
        // traceparent only names the parent; nothing of it goes upstream (GatewayHttpClients).
        var trace = new RequestTrace();
        var (inboundTraceId, inboundSpanId) = TraceKeys.ParseTraceparent(ctx.Request.Headers["traceparent"].ToString());
        record.ParentSpanId = inboundSpanId;
        TraceLink? link = null;
        TraceSpanBuilder? responseSpan = null;
        var restorable = 0;
        var observer = new ResponseObserver
        {
            // Tool-call arguments and the start of the reply go into the trace only when the user turned that on.
            CaptureContent = s.TraceContent,
            FirstToken = ttft =>
            {
                record.TtftMs = ttft;
                responseSpan?.Event("first_token");
                live.Update(record);
            },
            // thinking → writing → calling a tool: what the agent sees the model doing, live (never stored)
            StageChanged = stage =>
            {
                record.LiveStage = stage;
                // bounded: a long agentic answer can switch stage on every tool call
                if ((record.LivePhases?.Length ?? 0) < 2048)
                    record.LivePhases = $"{(record.LivePhases is null ? "" : record.LivePhases + ",")}{stage.Replace(",", "").Replace("@", "")}@{sw.ElapsedMilliseconds}";
                live.Update(record);
            },
        };
        EffectiveModel? effective = null;
        Provider? provider = null;
        IResponseDecoder? decoder = null;
        IResponseEncoder? encoder = null;
        AccountScheduler.Lease? accountLease = null;
        // Provider pools (issue #2): the request's plan (probe slots) and its in-flight hold on the member it went to.
        PoolPlan? poolPlan = null;
        ProviderPoolScheduler.Lease? poolLease = null;
        // Routing groups (`group/<slug>`): the request's plan, which doubles as its pool plan, and the candidate that answered.
        GroupPlan? groupPlan = null;
        GroupCandidate? servedGroup = null;
        string? conversationKey = null;
        MiddlewareRun? middlewareRun = null;
        MiddlewareResponseStream? middlewareStream = null;
        // Return pooled buffers after the final attempt or on failure. An in-flight send keeps its own reference.
        RequestBody? requestBody = null;
        UpstreamPlan? activePlan = null;
        PooledBuffer? upstreamPayload = null;

        try
        {
            var routeSpan = trace.Start(TraceSpanNames.Route);
            var route = await router.ResolveAsync(ctx.Request, ct);
            provider = route.Provider;
            record.ClientKind = route.ClientKind;
            record.TokenId = route.Token.Id;
            record.TokenName = route.Token.Name;
            record.ProviderId = provider.Id;
            record.ProviderName = provider.Name;
            live.Update(record);

            // Token caps (plan: alerts-webhooks-token-limits §1.4): once per request, before anything goes upstream.
            if (limiter is not null) await limiter.CheckAsync(route.Token, ct);
            routeSpan.Set("astra.client.kind", route.ClientKind).Set("astra.token.id", route.Token.Id).Set("astra.provider.id", provider.Id).Ok().End();
            // Read once into a pooled UTF-8 buffer; from here on the body is these bytes and one tree over them.
            var bodySpan = trace.Start(TraceSpanNames.Body);
            requestBody = await RequestBody.ReadAsync(ctx.Request, _bodyLimits.Effective(settings.Current), ct, _bodyLimits.ReadTimeout);
            bodySpan.Set("astra.body.bytes", requestBody.Utf8.Length).Ok().End();
            capture?.Set(BodyStore.ClientRequest, requestBody.Utf8);

            // Gateway middleware plugins (magpie-compatible; .plan/plugins.md) see the agent's body in its own
            // API first, before the privacy guard — which still applies to whatever they send on — and the
            // reply on its way back to the agent. A reject is answered in the agent's API's error shape.
            var middlewareStart = Stopwatch.GetTimestamp();
            middlewareRun = middleware is null ? null : await middleware.BeginAsync(() =>
                GatewayMiddleware.Info(inbound, requestBody.Utf8, ctx.Request.Path,
                    route.ClientKind is { } kind ? ClientKinds.AgentIdOf(kind) : null, StripModels(pathModel), pathStream,
                    route.Token.Id, route.Token.Name, record.Id), ct);
            if (middlewareRun is not null)
            {
                var middlewareSpan = trace.StartAt(TraceSpanNames.Middleware, middlewareStart);
                var bytesBefore = requestBody.Utf8.Length;
                // Response-only hooks don't need a private copy of the entire prompt.
                var (changed, reject) = middlewareRun.WantsRequest ? middlewareRun.Request(requestBody.Utf8.ToArray()) : (null, null);
                if (reject is not null)
                {
                    middlewareSpan.Error("rejected").End();
                    record.Status = RequestStatus.Blocked;
                    throw GatewayMiddleware.Rejected(reject);
                }
                var rewritten = changed is not null && !requestBody.Utf8.SequenceEqual(changed);
                if (rewritten) requestBody.Replace(changed!);
                middlewareSpan.Set("astra.middleware.rewritten", rewritten)
                    .Set("astra.body.bytes_before", bytesBefore).Set("astra.body.bytes", requestBody.Utf8.Length).Ok().End();
                middlewareStream = MiddlewareResponseStream.Install(ctx, middlewareRun);
            }

            // Privacy guard (plan §6.7): runs on the client body before anything leaves the machine. A JSON object
            // is parsed once and redacted in place — the tree the rest of the pipeline reads. Anything else takes
            // the text path, which reports it (or blocks it) exactly as before.
            var parsed = requestBody.Parse();
            // Where this call sits in the agent's loop (.plan/observability.md §3), read from the client's own body
            // before the guard can rewrite it.
            link = parsed?.Object is { } clientTree
                ? LinkOf(record.Id, inbound, clientTree, ctx.Request.Headers, inboundTraceId)
                : linker.Link(record.Id, null, null, new LastMessage([], true), inboundTraceId);
            ApplyLink(record, link);
            if (parsed?.Object is { } asked)
            {
                var shape = TraceKeys.ShapeOf(inbound, asked);
                trace.Root.Set("astra.request.messages", shape.Messages).Set("astra.request.tools", shape.Tools)
                    .Set("astra.request.system_chars", shape.SystemChars).Set("gen_ai.request.max_tokens", shape.MaxTokens);
            }
            var privacySpan = trace.Start(TraceSpanNames.Privacy);
            // A host without a guard passes the body on as a switched-off guard does.
            var guard = privacy is null
                ? PrivacyGuardResult.PassThrough with { Body = parsed is null ? requestBody.Text() : "" }
                : parsed is (var root, var tree)
                    ? privacy.InspectJson(root, tree, route.ClientKind)
                    : privacy.Inspect(requestBody.Text(), route.ClientKind);
            restorable = guard.RestoreMap.Count;
            privacySpan.Set("astra.privacy.applied", guard.Applied).Set("astra.privacy.hits", guard.Hits.Sum(h => (long)h.Count))
                .Set("astra.privacy.categories", guard.Hits.Count == 0 ? null : string.Join(",", guard.Hits.Select(h => h.Category).Distinct()))
                .Set("astra.privacy.rewritten", guard.Rewritten).Set("astra.privacy.dry_run", guard.DryRun)
                .Set("astra.privacy.restorable", restorable);
            if (guard.Blocked) privacySpan.Error("blocked");
            else privacySpan.Ok();
            privacySpan.End();
            if (guard.Applied && guard.Hits.Count > 0)
                record.PrivacyJson = PrivacyGuardService.ReportJson(guard.DryRun, guard.Blocked, guard.Hits, guard.RestoreMap.Count);
            if (guard.Blocked)
            {
                record.Status = RequestStatus.Blocked;
                throw new GatewayException(400, "invalid_request_error", "请求中包含被 Astra 隐私护栏拦截的敏感信息，已拒绝发送到上游。详情见 Astra 请求日志。");
            }

            var body = parsed?.Object ?? ParseObject(guard.Body);
            // Why this call was sent — the user's input or tool results (.plan/observability.md §5) — read from the guarded
            // tree, so a prompt kept for the trace (AppSettings.TraceContent) carries the guard's redactions.
            if (TraceKeys.CauseOf(inbound, body, s.TraceContent) is { } cause)
            {
                record.LiveCause = cause;
                trace.Root.Set("astra.request.cause", cause.Kind).Set("astra.request.prompt", cause.Prompt);
                foreach (var result in cause.ToolResults)
                    trace.Root.Event("tool_result", ToolResultAttributes(result));
                live.Update(record);
            }
            // Whether the client's own bytes can go upstream as they are: the tree is theirs and nothing changed it.
            var bodyIsClientBytes = parsed is not null && !guard.Rewritten;
            // Log-only metadata (plan §6.5): what the client itself set, read before any codec derives
            // upstream budgets from it. Never touches the wire and never throws.
            RequestReasoning.Capture(record, inbound, body);
            var requestedModel = (inbound == ApiProtocol.Gemini ? StripModels(pathModel) : null) ?? Str(body, "model") ?? "";
            var isClaudeCode = inbound == ApiProtocol.Anthropic && ClaudeCodeDetector.IsClaudeCode(ctx.Request.Headers, body);
            // Read once from the client's own tree, before any attempt rewrites it: the conversation identity (the
            // rewrites touch model / stream_options / codex fields, none of which it reads), whether an OpenAI Chat client
            // asked for the usage chunk itself (a pass-through attempt injects include_usage) and its cache TTL option.
            var stickyKey = StickyKeys.Of(inbound, body, ctx.Request.Headers);
            conversationKey = stickyKey;
            var clientWantsChatUsage = inbound == ApiProtocol.OpenAIChat
                                       && body["stream_options"] is JsonObject so && so["include_usage"] is JsonValue iu && iu.TryGetValue<bool>(out var wants) && wants;
            var clientCacheTtl = ClientOptions.GetCacheTtl(route.Client?.ExtraJson);
            var clientCodec = codecs.Get(inbound);
            // What the prompt is made of, estimated once from the client's own body (the request log's context-window view).
            var contextShares = EstimateContext(inbound, body);
            // Decoded from the client's tree the first time a translated attempt needs it; every encode starts from the
            // decoder's own warnings, so a retry reports only its own lossy mappings.
            UnifiedRequest? ir = null;
            var irDecodeWarnings = 0;

            // Where the request may go, in order. A client bound to several providers: the first one serving this model —
            // as an enabled model or through its model mapping — else the primary (ClientRouting). A token's provider pool
            // (issue #2): the members its strategy orders, the next one tried while an attempt fails before anything
            // reached the client. Decided before the client policy and capability discovery below.
            var resolveSpan = trace.Start(TraceSpanNames.Resolve);
            // Smart routing (plan §5): the virtual model becomes the model of the grade chosen for this request, before any
            // provider is picked — the route's ClientModelFor / UpstreamModelFor carry it on from here, the client's own body
            // stays untouched. The judge's time counts as part of resolving. Off, the virtual model is refused here.
            if (smartRouter.IsVirtual(requestedModel))
            {
                RoutingDecision decision;
                var caller = route;
                try
                {
                    decision = await smartRouter.DecideAsync(new RoutingInput(route.Token.Id, inbound, body, link!)
                    {
                        Caller = route.ClientKind ?? route.Token.Name,
                        // A grade this caller cannot use (its provider out of reach, or no longer serving the model) gives way.
                        ProblemOf = async (grade, token) =>
                        {
                            // A grade may name a routing group instead of a model: it is usable while some member of it is.
                            if (groups is not null && await groups.FindAsync(grade.Model, token) is { } graded)
                                return await groups.UsableAsync(caller, graded, isClaudeCode, token) ? null : new GradeProblem(GradeProblems.ModelNotServed, null);
                            return (await router.GradeUseAsync(caller, grade.ProviderId, grade.Model, isClaudeCode, token)).Problem;
                        },
                    }, ct);
                }
                catch (GatewayException)
                {
                    resolveSpan.Error("smart routing is off").End();
                    throw;
                }
                route = route with { Routed = new RoutedModel(requestedModel, decision.Model, decision.GradeId, decision.ProviderId) };
                // The grade's requests go to the provider it names — not to whichever of the caller's own providers serves
                // the same model id first. A grade nobody here can use keeps the caller's own routing below.
                if (decision.ProviderId is not null && RoutingGroup.SlugOf(decision.Model) is null
                    && await router.GradeTargetAsync(caller, decision.ProviderId, decision.Model, isClaudeCode, ct) is { } target)
                    route = GatewayRouter.WithTarget(route, target);
                decision.Annotate(resolveSpan);
                // The request log shows how this request was routed — judged, reused, fallen back or moved — at a glance.
                record.RoutingJson = Json.Serialize(decision.Report());
            }
            // Provider-qualified ids (issue #21): `model@alias` pins the provider and the model, still without touching the body.
            else route = await QualifiedModelRouting.ApplyAsync(router, route, requestedModel, settings.Current, isClaudeCode, ct);
            List<GatewayRoute> candidates;
            var maxAttempts = 1;
            // A routing group (`group/<slug>`, by the client or named by a smart-routing grade): its members, ordered by its mode,
            // are the candidates — each routed to its own model — and the same failover loop as a pool's walks them.
            RoutingGroup? requestedGroup = groups is null ? null : await groups.FindAsync(route.ClientModelFor(requestedModel), ct);
            if (requestedGroup is not null)
            {
                groupPlan = await groups!.PlanAsync(route, requestedGroup, stickyKey, link!.TurnId, isClaudeCode, commit: true, ct);
                poolPlan = groupPlan.Pool;
                candidates = groupPlan.Order.Select(c => GroupRouter.RouteFor(route, requestedModel, c)).ToList();
                maxAttempts = groupPlan.MaxAttempts;
                resolveSpan.Set("astra.group.id", requestedGroup.Slug).Set("astra.group.mode", requestedGroup.Mode)
                    .Set("astra.group.candidates", candidates.Count).Set("astra.group.reason", groupPlan.Order[0].Reason)
                    .Set("astra.pool.max_attempts", maxAttempts);
                // Without a smart-routing decision of its own the group's choice is the route decision the trace views and the log show
                // (astra.route.*, source "group"; the group's mode and the reason its first member stands first).
                if (record.RoutingJson is null)
                {
                    record.RoutingJson = Json.Serialize(GroupReport(requestedGroup, groupPlan.Order[0], 0));
                    resolveSpan.Set("astra.route.grade", requestedGroup.ModelId).Set("astra.route.source", "group").Set("astra.route.mode", requestedGroup.Mode)
                        .Set("astra.route.model", groupPlan.Order[0].Model).Set("astra.route.reason", groupPlan.Order[0].Reason);
                }
            }
            else if (route.Pool is { } pool && pools is not null)
            {
                poolPlan = await pools.PlanAsync(route, route.ClientModelFor(requestedModel), isClaudeCode, stickyKey, commit: true, ct);
                candidates = poolPlan.Order.Select(t => route with { Provider = t.Provider, AccountId = t.AccountId }).ToList();
                maxAttempts = poolPlan.MaxAttempts;
                resolveSpan.Set("astra.pool.strategy", pool.Strategy).Set("astra.pool.candidates", candidates.Count)
                    .Set("astra.pool.max_attempts", maxAttempts);
            }
            else if (s.ClientProviderFailover && route.Client is not null && route.Targets.Count > 1 && pools is not null
                     && await pools.PlanBindingsAsync(route, route.ClientModelFor(requestedModel), isClaudeCode, ct) is { } bound)
            {
                // A client bound to several providers (issue #28): the binding order is the fallback chain, retried like a pool's.
                poolPlan = bound;
                candidates = bound.Order.Select(t => route with { Provider = t.Provider, AccountId = t.AccountId }).ToList();
                maxAttempts = bound.MaxAttempts;
                resolveSpan.Set("astra.pool.strategy", "bindings").Set("astra.pool.candidates", candidates.Count)
                    .Set("astra.pool.max_attempts", maxAttempts);
            }
            else candidates = [await router.ForModelAsync(route, route.ClientModelFor(requestedModel), isClaudeCode, ct)];

            // Every attempt that starts or ends goes to the live feed: the topology shows the account a call is on and a retry as it happens.
            var attempts = new AttemptTrace
            {
                Changed = () =>
                {
                    if (!live.IsActive) return;
                    record.LiveAttempts = trace.Attempts();
                    live.Update(record);
                },
            };
            var sends = 0;
            var nextCandidate = 1;
            UpstreamPlan plan = null!;

            // One member's version of the request: its model and protocol, its endpoint, the tree and bytes it is sent.
            // Sets the record and `provider` / `effective` as it goes, so a refusal here is logged against this member.
            // While another attempt may follow (mayRetry), the client's tree is never rewritten: the next member gets it
            // as the privacy guard left it (re-reading the request bytes instead would undo a redaction).
            async Task<UpstreamPlan> PrepareAsync(GatewayRoute candidate, bool mayRetry, TraceSpanBuilder span)
            {
                provider = candidate.Provider;
                record.ProviderId = provider.Id;
                record.ProviderName = provider.Name;
                live.Update(record);
                // Enforce the client policy before capability discovery sends anything upstream.
                SubscriptionSupport.EnforceClientPolicy(provider, isClaudeCode);
                // 按实际发给上游的模型选择协议；Copilot 存量模型缺少能力时先自动补齐，
                // 不支持入站协议就经 IR 翻译，不能仅因提供商有 Responses 端点便直通。
                var upstreamModelId = candidate.UpstreamModelFor(requestedModel);
                // A provider with a model list serves only its enabled models: one disabled or removed there is refused
                // (a pool or group skips this member), never sent upstream under its old name.
                if (upstreamModelId.Length > 0 && !await models.ServesAsync(provider, upstreamModelId, ct))
                    throw new GatewayException(404, "not_found_error",
                        $"提供商 {provider.Name} 没有启用模型 {upstreamModelId}（已停用，或不在它的模型列表中）。请在 Astra 的「提供商」页面启用或添加该模型。");
                var resolvedModel = await models.ResolveProviderModelAsync(provider, upstreamModelId, ct);
                // Capability discovery may go to the network (a /models listing); timed on its own.
                var capabilitiesStart = Stopwatch.GetTimestamp();
                var supportedProtocols = await modelProtocols.ResolveAsync(provider, resolvedModel, candidate.AccountId, ct);
                span.Set("astra.resolve.capabilities_us", RequestTrace.Micros(capabilitiesStart, Stopwatch.GetTimestamp()));
                var endpoint = GatewayRouter.SelectEndpoint(provider, inbound, supportedProtocols);
                var upstreamProtocol = endpoint.Protocol;
                var passthrough = upstreamProtocol == inbound;
                record.UpstreamProtocol = upstreamProtocol.ToId();
                record.Passthrough = passthrough;
                span.Set("astra.provider.id", provider.Id).Set("astra.provider.name", provider.Name)
                    .Set("gen_ai.request.model", requestedModel).Set("astra.protocol.upstream", upstreamProtocol.ToId())
                    .Set("astra.passthrough", passthrough).Ok().End();

                // Claude subscription (plan §5.4): for Claude Code itself on the pass-through path, a faithful relay of
                // its own headers; other callers get the minimal OAuth compatibility headers — or, when the user enabled
                // subscription.mimic_claude_code, the full Claude Code identity (see ClaudeCodeMimicry), which
                // Anthropic's client check requires from non-Haiku callers.
                // Any other Anthropic-protocol upstream (a third-party relay, an API key) can opt into the same identity:
                // ClaudeHeaderMode.Mimic, with the same switch; a real Claude Code caller passes through untouched.
                var claudeMode = upstreamProtocol != ApiProtocol.Anthropic ? ClaudeHeaderMode.None
                    : !SubscriptionSupport.IsClaudeSubscription(provider)
                        ? provider.AuthScheme != AuthSchemes.Plugin && !(passthrough && isClaudeCode) && SubscriptionSupport.MimicClaudeCodeOf(provider)
                            ? ClaudeHeaderMode.Mimic : ClaudeHeaderMode.None
                    : passthrough && isClaudeCode ? ClaudeHeaderMode.Relay : ClaudeHeaderMode.Compat;
                var claudeMimic = claudeMode == ClaudeHeaderMode.Mimic
                    || claudeMode == ClaudeHeaderMode.Compat && SubscriptionSupport.MimicClaudeCodeOf(provider);

                // Legal per plan §6.2, but worth a line in the log: the provider prefers this protocol, has no address for
                // it, and the request is translated into a lower-preference protocol instead of passing through.
                if (!passthrough && GatewayRouter.MissingEndpointFor(provider, inbound) is { } missing)
                    logger.LogInformation("Request {Id}: {Provider} prefers {Preferred} but has no endpoint for it; translating to {Upstream}",
                        record.Id, provider.Name, missing.ToId(), upstreamProtocol.ToId());

                var encodeSpan = trace.Start(TraceSpanNames.Encode);
                var upstreamCodec = codecs.Get(upstreamProtocol);
                if (!passthrough && (clientCodec is null || upstreamCodec is null))
                    throw new GatewayException(501, "api_error", $"尚不支持 {inbound.ToId()} → {upstreamProtocol.ToId()} 的协议转换。");

                // What the client asked for.
                UnifiedRequest? attemptIr = null;
                string model;
                bool stream;
                if (passthrough)
                {
                    model = (inbound == ApiProtocol.Gemini ? StripModels(pathModel) : null) ?? Str(body, "model")
                            ?? throw new ProtocolException("请求缺少 model。");
                    stream = inbound == ApiProtocol.Gemini ? pathStream == true : body["stream"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
                }
                else
                {
                    if (ir is null)
                    {
                        ir = clientCodec!.DecodeRequest(body, new RequestDecodeContext
                        {
                            PathModel = StripModels(pathModel), PathStream = pathStream,
                            BorrowText = requestBody!.Buffer.Length >= TextPart.BorrowThreshold,
                        });
                        irDecodeWarnings = ir.Warnings.Count;
                    }
                    else ir.Warnings.RemoveRange(irDecodeWarnings, ir.Warnings.Count - irDecodeWarnings);
                    attemptIr = ir;
                    model = ir.Model;
                    stream = ir.Stream;
                    if (string.IsNullOrEmpty(model)) throw new ProtocolException("请求缺少 model。");
                    if (ir.PreviousResponseId is not null && upstreamProtocol != ApiProtocol.OpenAIResponses)
                        throw new ProtocolException($"previous_response_id 依赖 OpenAI Responses 的服务端会话，而提供商 {provider.Name} 的上游协议是 {upstreamProtocol.ToId()}。请让客户端发送完整对话历史（例如关闭 store / 会话续接）。");
                }
                record.RequestedModel = model;
                var upstreamModel = candidate.UpstreamModelFor(model);
                record.UpstreamModel = upstreamModel;
                // ChatGPT 订阅（Codex）的 backend 把请求钉死成 codex-cli 的形状：input 必须是数组、
                // store 必须是 false、stream 必须是 true（客户端要非流式时我们带 stream:true 发上去，
                // 再把完整响应一次性回给客户端）。因此上游的流式与否在这里就定下来了。
                var forceResponsesStream = provider.SettingFlag("force_stream", false) && upstreamProtocol == ApiProtocol.OpenAIResponses;
                var clientWantsStream = stream;
                if (forceResponsesStream) stream = true;
                record.Stream = stream;

                // Capabilities may await the network. Merge current billing data once, after the final upstream model is known.
                EffectiveModel attemptEffective;
                (_, attemptEffective) = upstreamModel == resolvedModel.ModelId
                    ? (resolvedModel, await models.ResolveAsync(provider, resolvedModel, ct))
                    : await models.ResolveByModelIdAsync(provider, upstreamModel, ct);
                effective = attemptEffective;
                record.SystemModelId = attemptEffective.SystemModelId;
                record.ContextJson = Json.Serialize(new ContextReport(attemptEffective.ContextWindow, attemptEffective.MaxOutputTokens, contextShares));
                live.Update(record);

                // What we send upstream: one tree, serialized once at the end — or the client's bytes when untouched.
                JsonObject upstreamTree;
                bool upstreamDirty;
                var injectedChatUsage = false;
                if (passthrough)
                {
                    // A pool attempt another one may follow rewrites a copy: the client's tree stays as it came.
                    var mayRewrite = (upstreamModel != model && inbound != ApiProtocol.Gemini)
                                     || (upstreamProtocol == ApiProtocol.OpenAIChat && stream && !clientWantsChatUsage)
                                     || (upstreamProtocol == ApiProtocol.OpenAIChat && ChatToolMessageNames.NeedsToolNames(body))
                                     || forceResponsesStream || claudeMimic || claudeMode == ClaudeHeaderMode.Relay
                                     || (clientCacheTtl is not null && upstreamProtocol == ApiProtocol.Anthropic)
                                     || (upstreamProtocol == ApiProtocol.Anthropic && AnthropicToolSchemas.NeedsNormalizingTools(body))
                                     || CloudProviders.ShapesBody(provider, upstreamProtocol)
                                     || (upstreamProtocol == ApiProtocol.OpenAIResponses && body.ContainsKey("reasoning_effort"))
                                     || CopilotImageCompressor.MayRewrite(provider, upstreamProtocol, body);
                    upstreamTree = mayRetry && mayRewrite ? (JsonObject)body.DeepClone() : body;
                    var rewritten = false;
                    if (upstreamModel != model && inbound != ApiProtocol.Gemini)
                    {
                        upstreamTree["model"] = upstreamModel; // Gemini carries the model in the URL instead.
                        rewritten = true;
                    }
                    // Responses upstreams refuse Chat's top-level reasoning_effort; it goes where Responses reads it.
                    if (upstreamProtocol == ApiProtocol.OpenAIResponses && ResponsesChatSpelling.MoveReasoningEffort(upstreamTree))
                        rewritten = true;
                    // Anthropic rejects a tool schema with oneOf/allOf/anyOf at the top level; only such bodies are touched.
                    if (upstreamProtocol == ApiProtocol.Anthropic && AnthropicToolSchemas.NormalizeTools(upstreamTree))
                        rewritten = true;
                    // GitHub Copilot's Gemini models refuse role=tool messages without `name` ("Tool name is required for Gemini requests").
                    if (upstreamProtocol == ApiProtocol.OpenAIChat && ChatToolMessageNames.FillToolNames(upstreamTree))
                        rewritten = true;
                    if (upstreamProtocol == ApiProtocol.OpenAIChat && stream && !clientWantsChatUsage)
                    {
                        // Plan §4.2: always ask for usage; the extra usage chunk is filtered out before it reaches the client.
                        var options = upstreamTree["stream_options"] as JsonObject ?? new JsonObject();
                        options["include_usage"] = true;
                        upstreamTree["stream_options"] = options;
                        injectedChatUsage = true;
                        rewritten = true;
                    }
                    upstreamDirty = rewritten || !bodyIsClientBytes;
                }
                else
                {
                    upstreamTree = upstreamCodec!.EncodeRequest(ir!, new RequestEncodeContext
                    {
                        UpstreamModel = upstreamModel,
                        DefaultMaxOutputTokens = attemptEffective.MaxOutputTokens is { } max && max <= int.MaxValue ? (int)max : null,
                        EffortBudgets = s.EffortBudgets,
                        AutoCacheControl = provider.SettingFlag("auto_cache_control", true),
                    });
                    upstreamDirty = true;
                    // GitHub Copilot's Chat endpoint uses message-level copilot_cache_control breakpoints (up to 4, VS Code strategy);
                    // mirrors AnthropicRequestCodec's AutoCacheControl on translated requests while leaving pass-through bytes untouched.
                    if (upstreamProtocol == ApiProtocol.OpenAIChat && CopilotModelIds.IsCopilot(provider)
                        && provider.SettingFlag("auto_cache_control", true))
                        CopilotChatCacheControl.Apply(upstreamTree);
                    // Copilot's GPT models are Responses-only: a Chat client without its own key gets one per conversation,
                    // or the upstream prompt cache rarely hits (PromptCacheKeys).
                    if (upstreamProtocol == ApiProtocol.OpenAIResponses && CopilotModelIds.IsCopilot(provider)
                        && upstreamTree["prompt_cache_key"] is null && PromptCacheKeys.Derive(ir!) is { } cacheKey)
                        upstreamTree["prompt_cache_key"] = cacheKey;
                    if (ir!.Warnings.Count > 0) logger.LogInformation("Request {Id}: lossy mapping: {Warnings}", record.Id, string.Join("; ", ir.Warnings));
                }
                if (forceResponsesStream)
                {
                    // codex backend: input 必须是数组、store 必须是 false、stream 必须是 true；codex-cli 不发的
                    // 采样/身份参数（user、max_output_tokens、temperature…）一律回 400 "Unsupported parameter"。
                    // 直通与翻译两条路都在这里收口。
                    if (upstreamTree["input"] is JsonValue inputValue && inputValue.TryGetValue<string>(out var inputText))
                    {
                        upstreamTree["input"] = new JsonArray(new JsonObject
                        {
                            ["type"] = "message", ["role"] = "user",
                            ["content"] = new JsonArray(new JsonObject { ["type"] = "input_text", ["text"] = inputText }),
                        });
                    }
                    // codex backend 不认 input 里的 role=system（回 400 "System messages are not allowed"），
                    // 直通的 Responses 客户端可能发；OpenAI 对应的角色是 developer。
                    if (upstreamTree["input"] is JsonArray inputItems)
                        foreach (var item in inputItems)
                            if (item is JsonObject itemObject && itemObject["role"] is JsonValue roleValue
                                && roleValue.TryGetValue<string>(out var itemRole) && itemRole == "system")
                                itemObject["role"] = "developer";
                    // codex backend 要求带 instructions（缺了回 400）；客户端没给就补空串，给了的保持原样。
                    if (upstreamTree["instructions"] is null)
                        upstreamTree["instructions"] = "";
                    upstreamTree["store"] = false;
                    upstreamTree["stream"] = true;
                    foreach (var name in CodexUnsupportedParams) upstreamTree.Remove(name);
                    upstreamDirty = true;
                }
                // Anthropic on Vertex AI names the model in the path and the API version in the body (CloudProviders).
                upstreamDirty |= CloudProviders.ShapeBody(provider, upstreamProtocol, upstreamTree);
                // GitHub Copilot enforces a 5 MB per-image limit: compress large inline images before sending upstream.
                if (CopilotImageCompressor.Apply(provider, upstreamProtocol, upstreamTree) is { CompressedCount: > 0 } compressedImages)
                {
                    upstreamDirty = true;
                    encodeSpan.Set("astra.image_compression.count", compressedImages.CompressedCount)
                        .Set("astra.image_compression.before_bytes", compressedImages.BytesBefore)
                        .Set("astra.image_compression.after_bytes", compressedImages.BytesAfter);
                }
                // 模拟 Claude Code（subscription.mimic_claude_code，见 ClaudeCodeMimicry）：把最终发往
                // 上游的请求体改写成 CLI 的形状（3 块 system + metadata.user_id）。直通与翻译两条路
                // 都在这里收口，改的是同一棵 upstreamTree。
                if (claudeMimic)
                    upstreamDirty |= ClaudeCodeMimicry.ApplyBody(upstreamTree, candidate.AccountId ?? provider.Id,
                        ctx.Request.Headers["x-claude-code-session-id"].ToString());
                // Relay（真正的 Claude Code）：经 ANTHROPIC_AUTH_TOKEN 指到 Astra 的 CC 处于 auth-token 模式，
                // 它的请求体与自己用订阅（OAuth）登录时发的不同——实测抓包（claude-cli/2.1.281 两种模式的原始请求）
                // 唯一的体差异是 cache_control 没有 ttl:"1h"（计费块、metadata 两种模式都有）。头里的 beta 同理要
                // 补 oauth + extended-cache-ttl（见 ClaudeOAuthHeaders.MergeRelayBeta）：头体必须自洽，
                // 只补头不补体，就是"声明订阅身份却带着 API-key 形态的体"，上游回 403 Request not allowed。
                // 客户端专属的 cacheTtl 选项（ClientOptions）优先于 Relay 的默认 1h；只给没有 ttl 的块补，不增删断点。
                else if (claudeMode == ClaudeHeaderMode.Relay)
                    upstreamDirty |= ClaudeOAuthHeaders.PromoteCacheControlTtl(upstreamTree, clientCacheTtl ?? "1h");
                else if (clientCacheTtl is not null && upstreamProtocol == ApiProtocol.Anthropic)
                    upstreamDirty |= ClaudeOAuthHeaders.PromoteCacheControlTtl(upstreamTree, clientCacheTtl);

                // Astra's own middleware hook (onUpstream): the request as this member gets it, in the upstream's API, after
                // translation and the guard — what a plugin needs to write for one channel (issue #24). It runs per attempt,
                // and replaces the tree rather than editing it, so the client's tree stays as it came for the next member.
                List<MiddlewareHeader> headerEdits = [];
                if (middlewareRun is { WantsUpstream: true })
                {
                    var (changed, edits) = middlewareRun.Upstream(
                        new MiddlewareUpstream(GatewayMiddleware.ProtocolName(upstreamProtocol), provider.Id, provider.Name, upstreamModel, stream),
                        JsonSerializer.SerializeToUtf8Bytes(upstreamTree, JsonContexts.Info<JsonObject>(Json.Raw)));
                    if (changed is not null && JsonNode.Parse(changed) is JsonObject replaced)
                    {
                        upstreamTree = replaced;
                        upstreamDirty = true;
                    }
                    headerEdits = edits;
                    encodeSpan.Set("astra.middleware.upstream_rewritten", changed is not null).Set("astra.middleware.upstream_headers", edits.Count);
                }

                PooledBuffer payload;
                PooledBuffer? owned = null;
                if (upstreamDirty)
                {
                    // Straight to UTF-8 in a pooled buffer sized like the client's body (the usual outcome).
                    owned = payload = new PooledBuffer(requestBody!.Buffer.Length + 1024);
                    GatewayJson.WriteTo(upstreamTree, payload);
                }
                else
                {
                    payload = requestBody!.Buffer;
                }
                capture?.Set(BodyStore.UpstreamRequest, payload.Span);
                encodeSpan.Set("astra.protocol.inbound", inbound.ToId()).Set("astra.protocol.upstream", upstreamProtocol.ToId())
                    .Set("astra.passthrough", passthrough).Set("astra.encode.rewritten", upstreamDirty)
                    .Set("astra.encode.lossy", attemptIr?.Warnings.Count ?? 0)
                    .Set("astra.encode.warnings", attemptIr is { Warnings.Count: > 0 } ? Truncate(string.Join("; ", attemptIr.Warnings), 300) : null)
                    .Set("gen_ai.request.model", model).Set("astra.upstream.model", upstreamModel).Set("astra.stream", stream)
                    .Set("astra.claude.mode", claudeMode == ClaudeHeaderMode.None ? null
                        : claudeMimic ? "mimic" : claudeMode == ClaudeHeaderMode.Relay ? "relay" : "compat")
                    .Set("astra.body.bytes", payload.Length).Ok().End();

                var url = CloudProviders.Url(provider, endpoint, upstreamModel, stream) ?? UpstreamUrls.For(endpoint, upstreamModel, stream);
                // Claude Code calls /v1/messages?beta=true; the relay keeps its query string.
                if (claudeMode == ClaudeHeaderMode.Relay) url = WithClientQuery(url, ctx.Request.QueryString);
                return new UpstreamPlan(candidate, endpoint, passthrough, claudeMode, upstreamCodec, model, upstreamModel, stream,
                    clientWantsStream, forceResponsesStream, injectedChatUsage, attemptEffective, upstreamTree, payload, owned, url, headerEdits);
            }

            // The next pool member that can take the request; null when none is left (the record then describes the
            // attempt at hand again, whose failure is the answer). A member this request cannot be written for (no
            // endpoint for the model's protocol, no codec, a Responses-only session) is skipped.
            async Task<UpstreamPlan?> TryPlanNextAsync()
            {
                while (nextCandidate < candidates.Count)
                {
                    var candidate = candidates[nextCandidate++];
                    var span = trace.Start(TraceSpanNames.Resolve).Set("astra.pool.attempt", sends + 1);
                    try
                    {
                        return await PrepareAsync(candidate, sends + 1 < maxAttempts && nextCandidate < candidates.Count, span);
                    }
                    catch (Exception e) when (e is GatewayException or ProtocolException)
                    {
                        span.Error(e.Message).End();
                        logger.LogInformation("Request {Id}: pool member {Provider} skipped: {Reason}", record.Id, candidate.Provider.Name, e.Message);
                    }
                }
                plan.ApplyTo(record);
                provider = plan.Route.Provider;
                effective = plan.Effective;
                live.Update(record);
                return null;
            }

            bool CanFailOver() => poolPlan is not null && sends < maxAttempts && nextCandidate < candidates.Count;

            // Health of API-key providers (ProviderHealth) is reported from every route and read by pools only; account-based
            // providers cool their accounts instead.
            void Report(Provider target, ProviderOutcome outcome, HttpResponseMessage? response)
            {
                if (target.UsesAccounts) return;
                health.Report(target.Id, outcome,
                    outcome == ProviderOutcome.RateLimited && response is not null ? RateLimitResetOf(response, DateTimeOffset.UtcNow) : null);
            }

            // Exception filter: reports the failure, never changes what happens to the exception on a single-provider route.
            bool Failed(Provider target, Exception e)
            {
                if (ProviderFailover.Classify(e, ct) is not { } verdict) return false;
                Report(target, verdict.Outcome, null);
                return verdict.FailOver && CanFailOver();
            }

            void Switch(UpstreamPlan next)
            {
                plan.OwnedPayload?.Release();
                plan = activePlan = next;
                upstreamPayload = next.OwnedPayload;
            }

            plan = activePlan = await PrepareAsync(candidates[0], maxAttempts > 1 && candidates.Count > 1, resolveSpan);
            upstreamPayload = plan.OwnedPayload;
            HttpResponseMessage answered;
            string? accountId;
            while (true)
            {
                if (sends > 0)
                {
                    // A failed attempt's numbers must not stick to the one that answers (the catch blocks only fill gaps).
                    record.HttpStatus = null;
                    record.AccountId = null;
                    record.UpstreamRequestId = null;
                }
                if (poolPlan is not null)
                {
                    poolLease?.Dispose();
                    poolLease = poolScheduler.Begin(plan.Route.Provider.Id);
                }
                sends++;
                (HttpResponseMessage Response, string? AccountId, AccountScheduler.Lease? Lease) sent;
                try
                {
                    sent = await SendAsync(plan.Route, plan.Endpoint, plan.Url, plan.Payload, plan.UpstreamTree, plan.Stream, plan.Passthrough,
                        plan.ClaudeMode, plan.UpstreamModel, stickyKey, ctx.Request, capture, trace, attempts, ct, headerEdits: plan.HeaderEdits);
                }
                catch (Exception e) when (Failed(plan.Route.Provider, e))
                {
                    var failedSpan = attempts.Last;
                    if (await TryPlanNextAsync() is not { } next) throw;
                    failedSpan?.Set("astra.attempt.retry", ProviderFailoverRetry).Error(e.Message).End();
                    logger.LogInformation("Request {Id}: {From} failed ({Reason}); trying {To}", record.Id, plan.Route.Provider.Name, e.Message, next.Route.Provider.Name);
                    Switch(next);
                    continue;
                }
                var verdict = ProviderFailover.Classify((int)sent.Response.StatusCode);
                Report(plan.Route.Provider, verdict.Outcome, sent.Response);
                if (verdict.FailOver && CanFailOver())
                {
                    var failedSpan = attempts.Last;
                    if (await TryPlanNextAsync() is { } next)
                    {
                        failedSpan?.Set("astra.attempt.retry", ProviderFailoverRetry);
                        logger.LogInformation("Request {Id}: {From} answered {Status}; trying {To}", record.Id, plan.Route.Provider.Name,
                            (int)sent.Response.StatusCode, next.Route.Provider.Name);
                        sent.Response.Dispose();
                        sent.Lease?.Dispose();
                        Switch(next);
                        continue;
                    }
                }
                accountLease = sent.Lease;
                accountId = sent.AccountId;
                answered = sent.Response;
                break;
            }
            // Failover is over. A send still in progress holds its own PooledContent reference. Don't
            // keep the translated history, the encoded tree or the input document for the entire stream.
            // The Responses decoder already detached the tool schemas and metadata it echoes.
            if (plan.Passthrough || inbound != ApiProtocol.OpenAIResponses) ir = null;
            else ir?.ReleaseHistory();
            plan.UpstreamTree.Clear();
            body = null!;
            upstreamPayload?.Release();
            upstreamPayload = null;
            requestBody.Dispose();
            requestBody = null;
            route = plan.Route;
            // Probe slots of members this request never reached go back now, not when the answer has been streamed.
            poolPlan?.Dispose();
            if (route.Pool is { } servedPool && answered.IsSuccessStatusCode)
                poolScheduler.Bind(route.Token.Id, servedPool, stickyKey, route.Provider.Id);
            if (groupPlan is not null && route.Routed is { } servedRoute)
            {
                var servedAt = groupPlan.Order.ToList().FindIndex(c => c.Target.Provider.Id == route.Provider.Id && c.Model == servedRoute.ModelId);
                if (servedAt >= 0)
                {
                    servedGroup = groupPlan.Order[servedAt];
                    if (answered.IsSuccessStatusCode) groups!.Bind(servedGroup, stickyKey, link!.TurnId);
                    // The log says which member answered and why it stood where it did (a member that took over from a failed one says so).
                    if (servedAt > 0 || record.RoutingJson is null || servedGroup.Reason != groupPlan.Order[0].Reason)
                        record.RoutingJson = Json.Serialize(GroupReport(groupPlan.Group, servedGroup, servedAt));
                    trace.Root.Set("astra.group.member", servedGroup.Key);
                }
            }

            using var response = answered;
            responseSpan = trace.Start(TraceSpanNames.Response);
            record.AccountId = accountId;
            record.TtfbMs = sw.ElapsedMilliseconds;
            record.HttpStatus = (int)response.StatusCode;
            record.UpstreamRequestId = FirstHeader(response, "x-request-id", "request-id", "x-goog-request-id", "cf-ray");
            if (plan.ClaudeMode == ClaudeHeaderMode.Relay) RelayResponseHeaders(response, ctx.Response);
            live.Update(record);

            if (!response.IsSuccessStatusCode)
            {
                await ForwardErrorAsync(ctx, response, record, inbound, plan.Passthrough, clientCodec, plan.UpstreamCodec, capture, ct);
                return;
            }

            var restore = guard.RestoreMap;
            // 被强制成流式的上游（codex backend）遇到"客户端要非流式"时：把 SSE 读完，
            // 再按客户端协议拼成一个完整 JSON 响应回去。
            var collapseStream = plan.ForceResponsesStream && !plan.ClientWantsStream;
            decoder = plan.UpstreamCodec?.CreateResponseDecoder(new ResponseDecodeContext { Stream = plan.Stream, Model = plan.UpstreamModel });
            var encodeContext = new ResponseEncodeContext
            {
                Stream = plan.ClientWantsStream,
                Model = plan.Model,
                ResponseId = record.Id,
                Created = record.StartedAtUtc,
                IncludeUsage = inbound != ApiProtocol.OpenAIChat || clientWantsChatUsage,
                Request = ir,
            };
            encoder = plan.Passthrough ? null : clientCodec!.CreateResponseEncoder(encodeContext);

            if (plan.Stream && !collapseStream)
            {
                // Gemini :streamGenerateContent without ?alt=sse answers with a JSON array of chunks, not SSE.
                var asJsonArray = inbound == ApiProtocol.Gemini && pathAltSse == false;
                // GitHub Copilot re-encrypts Responses item ids per event; passed through, they are pinned (ResponsesItemIds).
                var itemIds = plan.Passthrough && inbound == ApiProtocol.OpenAIResponses && CopilotModelIds.IsCopilot(plan.Route.Provider)
                    ? new ResponsesItemIds() : null;
                await StreamAsync(ctx, response, decoder, encoder, () => clientCodec?.CreateResponseEncoder(encodeContext), observer, sw, restore,
                    plan.InjectedChatUsage, itemIds, capture, s.StreamIdleTimeoutSec, asJsonArray, ct);
            }
            else if (collapseStream)
                await CollapseStreamAsync(ctx, response, decoder, encoder, observer, sw, restore, capture, s.StreamIdleTimeoutSec, ct);
            else
                await BufferAsync(ctx, response, decoder, encoder, observer, sw, restore, capture, s.StreamIdleTimeoutSec, ct);

            RecordUpstreamError(record, observer);
        }
        catch (GatewayException e)
        {
            if (record.Status != RequestStatus.Blocked) record.Status = RequestStatus.GatewayError;
            record.HttpStatus ??= e.Status;
            record.ErrorType = e.RecordErrorType ?? e.Type;
            record.ErrorMessage = e.Message;
            if (e.RetryAfterSeconds is { } retryAfter && !ctx.Response.HasStarted)
                ctx.Response.Headers.RetryAfter = retryAfter.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await WriteErrorAsync(ctx, inbound, encoder, e.Status, e.Type, e.Message);
        }
        catch (ProtocolException e)
        {
            record.Status = RequestStatus.GatewayError;
            record.HttpStatus ??= e.Status;
            record.ErrorType = e.Type;
            record.ErrorMessage = e.Message;
            await WriteErrorAsync(ctx, inbound, encoder, e.Status, e.Type, e.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Plan §6.5: the client went away; the upstream request is cancelled with it. Usage seen so far is billed.
            // Leaving once the whole answer was written is a finished request, not a cancelled one.
            if (observer.Delivered) RecordUpstreamError(record, observer);
            else record.Status = RequestStatus.ClientCancelled;
        }
        catch (UpstreamIdleTimeoutException e)
        {
            record.Status = RequestStatus.UpstreamError;
            record.HttpStatus ??= 504;
            record.ErrorType = "timeout";
            record.ErrorMessage = e.Message;
            if (!ctx.Response.HasStarted) await WriteErrorAsync(ctx, inbound, encoder, 504, "timeout", e.Message);
        }
        catch (UpstreamStreamBrokenException e)
        {
            if (observer.Delivered)
            {
                RecordUpstreamError(record, observer);
            }
            else
            {
                record.Status = RequestStatus.UpstreamError;
                record.HttpStatus ??= 502;
                record.ErrorType = "upstream_disconnected";
                record.ErrorMessage = Truncate(e.Message, 2000);
                if (!ctx.Response.HasStarted) await WriteErrorAsync(ctx, inbound, encoder, 502, "upstream_disconnected", e.Message);
            }
        }
        catch (HttpRequestException e)
        {
            record.Status = RequestStatus.UpstreamError;
            record.HttpStatus ??= 502;
            record.ErrorType = "upstream_unreachable";
            var cause = UpstreamFailure.Describe(e);
            record.ErrorMessage = Truncate(cause, 2000);
            await WriteErrorAsync(ctx, inbound, encoder, 502, "api_error", $"无法连接上游 {provider?.Name}：{cause}");
        }
        catch (IOException) when (ct.IsCancellationRequested || ctx.Response.HasStarted)
        {
            if (observer.Delivered) RecordUpstreamError(record, observer);
            else record.Status = RequestStatus.ClientCancelled;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Gateway request {Id} failed", record.Id);
            record.Status = RequestStatus.GatewayError;
            record.HttpStatus ??= 500;
            record.ErrorType = e.GetType().Name;
            record.ErrorMessage = Truncate(e.Message, 2000);
            await WriteErrorAsync(ctx, inbound, encoder, 500, "api_error", $"Astra 网关内部错误：{e.Message}");
        }
        finally
        {
            if (middlewareStream is not null)
            {
                try
                {
                    await middlewareStream.CompleteAsync(CancellationToken.None);
                }
                catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    // the client went away while the held reply was written
                }
            }
            // Balanced mode: the account's in-flight slot is held until the whole response has been streamed back.
            accountLease?.Dispose();
            poolLease?.Dispose();
            poolPlan?.Dispose();
            record.ResponseModel = decoder?.ResponseModel;
            Finish(record, observer, sw, effective, provider, s.Locale);
            // Remember Copilot's sealed Chat reasoning (reasoning_opaque) by the tool-call ids it came with so later
            // turns can restore it if a client drops the signature (magpie's copilot_opaque.go).
            if (copilotOpaques is not null && record.Status == RequestStatus.Success && provider is not null
                && activePlan?.Endpoint.Protocol == ApiProtocol.OpenAIChat && CopilotModelIds.IsCopilot(provider)
                && observer.ChatReasoningOpaque is { Length: > 0 } replyOpaque && observer.ToolCallIds.Count > 0)
                copilotOpaques.Record(record.AccountId ?? provider.Id, activePlan.UpstreamModel, observer.ToolCallIds, replyOpaque);
            // Cache-aware affinity: what the answer read from and wrote to the prompt cache decides whether the conversation stays
            // on its account / group member for the next request (ConversationStays). Vendors that cache implicitly without
            // reporting a cache-write count (OpenAI automatic prefix cache, Gemini) hold the prompt this turn sent, so
            // TotalInputTokens stands in for the write when it is large enough to be cached (magpie's affinity.go).
            var cached = record.CacheReadTokens + record.CacheWriteTokens;
            if (cached == 0 && record.TotalInputTokens >= ConversationStays.MinCachedTokens)
                cached = record.TotalInputTokens;
            if (conversationKey is not null && record.Status == RequestStatus.Success && cached > 0)
            {
                if (accountLease is not null && provider is not null) scheduler.NoteCache(provider.Id, conversationKey, cached);
                if (servedGroup is not null) groups!.NoteCache(servedGroup, conversationKey, cached);
            }
            if (middlewareRun is { WantsComplete: true })
            {
                // v2 onComplete (read-only): how the request ended, never its bodies
                var usage = new System.Text.Json.Nodes.JsonObject
                {
                    ["input"] = record.TotalInputTokens, ["output"] = record.TotalOutputTokens,
                    ["cacheRead"] = record.CacheReadTokens, ["cacheWrite"] = record.CacheWriteTokens, ["reasoning"] = record.ReasoningTokens,
                };
                middlewareRun.Complete(record.HttpStatus ?? 200, usage, (long)sw.Elapsed.TotalMilliseconds,
                    record.Status == RequestStatus.Success ? null : record.ErrorType ?? record.Status);
            }
            middlewareRun?.Dispose();
            Tools.WebSearchBridge.AddSpans(ctx, trace, s.TraceContent);
            FinishTrace(record, trace, link, inboundTraceId, observer, responseSpan, middlewareStream is not null, restorable);
            if (capture is not null)
            {
                record.BodyRef = BodyStore.RefFor(record.Id, record.StartedAtUtc);
                await capture.WriteAsync(bodies!, record.BodyRef);
            }
            // Nothing reads the body tree past this point; a send still in flight holds its own buffer reference.
            upstreamPayload?.Release();
            requestBody?.Dispose();
            live.Finish(record);
            await usageWriter.EnqueueAsync(record);
        }
    }

    // ------------------------------------------------------------------ upstream

    /// <summary>The provider id the plugin knows a plugin provider by (its <c>settings.plugin.provider</c>).</summary>
    /// <summary>The plugin id of a v2 provider row (<c>settings.plugin.v2</c>, design/plugin-v2 08 §2); null for any other row.</summary>
    public static string? V2PluginOf(Provider provider) =>
        provider.Settings["plugin"] is System.Text.Json.Nodes.JsonObject o && o["v2"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<bool>(out var isV2) && isV2
            ? o["plugin"]?.GetValue<string>() : null;

    public static string PluginProviderOf(Provider provider) =>
        provider.Settings["plugin"]?["provider"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var id) ? id : provider.Id;

    /// <param name="content">
    /// A body the caller builds (an Images API form, issue #17) instead of the JSON in <paramref name="body"/>; it is sent
    /// uncompressed. Unless <paramref name="resendable"/>, it can go out once only — a client's upload streamed straight
    /// through — so a rejected attempt is answered as it is instead of renewed or failed over.
    /// </param>
    private async Task<(HttpResponseMessage Response, string? AccountId, AccountScheduler.Lease? Lease)> SendAsync(
        GatewayRoute route, ProviderEndpoint endpoint, string url, PooledBuffer body, JsonObject bodyTree, bool stream, bool passthrough,
        ClaudeHeaderMode claudeMode, string upstreamModel, string? stickyKey, HttpRequest clientRequest, BodyCapture? capture, RequestTrace trace,
        AttemptTrace attempts, CancellationToken ct, Func<HttpContent>? content = null, bool resendable = true,
        IReadOnlyList<MiddlewareHeader>? headerEdits = null, string? accept = null, bool images = false)
    {
        var provider = route.Provider;
        var plugin = provider.AuthScheme == AuthSchemes.Plugin;
        // A plugin provider's sign-ins are accounts too: chosen, failed over and balanced the same way.
        var subscription = provider.UsesAccounts;
        // A provider with a key list (Provider.KeyPool): its API keys are accounts that serve one protocol each at most.
        var keyPool = provider.KeyPool;
        // Plan §5.4: in failover mode a rate-limited or dead account hands the request to the next usable account
        // (which also becomes the provider's current account, so the following requests stay on it).
        // Balanced mode fails over the same way, but picks every account through the scheduler and leaves
        // the provider's current account alone.
        var switchMode = subscription ? SubscriptionSupport.SwitchModeOf(provider) : SwitchModes.Manual;
        var failover = switchMode == SwitchModes.Failover || SwitchModes.UsesScheduler(switchMode);
        // Balanced: spread new conversations over the usable accounts and keep a conversation (stickyKey) on its
        // account. An account pinned by the token / client binding is never rescheduled.
        var balanced = SwitchModes.UsesScheduler(switchMode) && route.AccountId is null;
        // 模拟 Claude Code（subscription.mimic_claude_code）：只作用于 compat 路径（调用方不是 Claude Code 本身）。
        var claudeMimic = claudeMode == ClaudeHeaderMode.Mimic
            || claudeMode == ClaudeHeaderMode.Compat && SubscriptionSupport.MimicClaudeCodeOf(provider);
        var claudeSessionId = clientRequest.Headers["x-claude-code-session-id"].ToString();
        // 上游请求体压缩（settings.request_compression；codex-cli 发 chatgpt.com 用 zstd）：整个请求只压一次，
        // 各次重试共用；设置里的「上游请求压缩」可以换格式或关掉；插件提供商的请求不走 HTTP，不压。
        var compression = plugin || content is not null ? null : UpstreamCompression.Of(provider, settings.Current.RequestCompression);
        var compressed = compression is null ? null : UpstreamCompression.Compress(body.Span, compression);
        var accountId = route.AccountId;
        var tried = new List<string>();
        AccountScheduler.Lease? lease = null;
        var handedOver = false;
        // The body resent without stale reasoning (AnswerStaleInputItemsAsync) or with backfilled Copilot reasoning_opaque:
        // this send owns them, and drops each once only.
        PooledBuffer? strippedBody = null;
        PooledBuffer? opaqueBody = null;
        try
        {
            while (true)
            {
                // One upstream.attempt span per send (.plan/observability.md §2.3); a retry ends it and starts the next.
                var attempt = StartAttempt();
                IReadOnlyList<ProviderAccount> pickFrom = [];
                if (balanced || keyPool)
                {
                    var listed = await auth.ListAccountsAsync(provider.Id, ct);
                    pickFrom = listed;
                    if (keyPool)
                    {
                        // A key limited to another protocol is out of the question for this endpoint: neither picked nor failed over to.
                        pickFrom = listed.Where(a => a.Kind == AccountKinds.ApiKey && a.KeyServes(endpoint.Protocol)).ToList();
                        foreach (var other in listed.Where(a => !pickFrom.Contains(a)))
                            if (!tried.Contains(other.Id)) tried.Add(other.Id);
                        if (pickFrom.Count == 0)
                            throw new GatewayException(401, "authentication_error", $"提供商 {provider.Name} 没有可用于 {endpoint.Protocol.ToId()} 协议的 API 密钥。");
                    }
                }
                if (balanced)
                {
                    // Pick (and hold an in-flight slot on) the account for this attempt; accounts that already failed
                    // this request are excluded. No usable account → the plain selection below reports it.
                    lease?.Dispose();
                    lease = images
                        ? scheduler.PickForImages(provider.Id, pickFrom, tried)
                        : scheduler.Pick(provider.Id, pickFrom, stickyKey, tried, switchMode);
                    if (lease is not null)
                    {
                        accountId = lease.AccountId;
                        // Quota-aware modes and image rotation say why this account stood first.
                        if (lease.Reason is not null) attempt.Set("astra.account.pick", lease.Reason);
                    }
                }
                if (keyPool && lease is null)
                    accountId = SubscriptionSupport.SelectAccount(pickFrom, accountId, DateTimeOffset.UtcNow)?.Id ?? accountId;
                UpstreamAuth credentials;
                var credentialsStart = Stopwatch.GetTimestamp();
                try
                {
                    credentials = await auth.ResolveAsync(provider.Id, accountId, ct) ?? UpstreamAuth.None;
                }
                catch (SubscriptionAuthException e)
                {
                    var used = string.IsNullOrEmpty(e.AccountId) ? accountId : e.AccountId;
                    attempt.Set("astra.account.id", used).Error(e.Message);
                    // A direct token may already have expired before the first send; the remaining accounts still get a turn.
                    if (failover && used is not null && await FailOverAsync(used, null, e.Message) is { } next)
                    {
                        attempt.Set("astra.attempt.retry", "auth_failover").End();
                        accountId = next;
                        continue;
                    }
                    throw new GatewayException(401, "authentication_error", $"提供商 {provider.Name} 的{(keyPool ? " API 密钥" : "订阅账号")}不可用：{e.Message}");
                }
                // A subscription token close to expiry is refreshed here, on the network.
                attempt.Set("astra.account.id", credentials.AccountId ?? accountId)
                    .Set("astra.credentials_us", RequestTrace.Micros(credentialsStart, Stopwatch.GetTimestamp()))
                    .Set("astra.transport", plugin ? "plugin" : credentials.Bridge is not null ? "claude_bridge" : null);
                attempts.Changed?.Invoke();

                // 账号自己的代理优先于提供商的（同一账号的 401 重试沿用这个出口）。
                if (credentials.Bridge is not null && _bridgeClient is null)
                    throw new GatewayException(501, "api_error", "这个服务没有 claude 程序通道（中继不支持经由 claude 程序的 Claude 订阅账号）。");
                var client = credentials.Bridge is not null ? _bridgeClient!
                    : plugin ? _pluginClient ?? throw NoPluginProviders()
                    : credentials.Proxy is { Length: > 0 } accountProxy ? http.For(accountProxy) : http.For(provider);
                // The provider's own first-byte timeout (issue #28): a hung upstream hands the request on instead of holding it.
                async Task<HttpResponseMessage> SendWithDeadlineAsync(HttpClient c, HttpRequestMessage r)
                {
                    if (provider.FirstByteTimeout() is not { } limit) return await c.SendAsync(r, HttpCompletionOption.ResponseHeadersRead, ct);
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    deadline.CancelAfter(limit);
                    try
                    {
                        return await c.SendAsync(r, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        attempt.Error("first byte timeout");
                        throw new GatewayException(504, ProviderFailover.FirstByteTimeoutType, $"提供商 {provider.Name} 在 {(int)limit.TotalSeconds} 秒内没有响应。");
                    }
                }
                opaqueBody?.Release();
                opaqueBody = null;
                var attemptBody = body;
                var attemptCompressed = compressed;
                var opaqueAccountScope = credentials.AccountId ?? accountId ?? provider.Id;
                if (copilotOpaques is not null && content is null && endpoint.Protocol == ApiProtocol.OpenAIChat
                    && CopilotModelIds.IsCopilot(provider)
                    && copilotOpaques.NeedsBackfill(bodyTree, opaqueAccountScope, upstreamModel))
                {
                    var filled = (JsonObject)bodyTree.DeepClone();
                    if (copilotOpaques.Backfill(filled, opaqueAccountScope, upstreamModel))
                    {
                        opaqueBody = new PooledBuffer(body.Length + 1024);
                        GatewayJson.WriteTo(filled, opaqueBody);
                        attemptBody = opaqueBody;
                        attemptCompressed = compression is null ? null : UpstreamCompression.Compress(opaqueBody.Span, compression);
                        capture?.Set(BodyStore.UpstreamRequest, opaqueBody.Span);
                    }
                }
                var request = Build(credentials, attemptBody, attemptCompressed);
                if (!plugin && credentials.Bridge is null) RecordProxyPath(attempt, request.RequestUri, credentials.Proxy);
                // Copilot refuses reasoning from an earlier session (IsStaleInputItemAsync). With the setting on, the reasoning's
                // encrypted content is dropped once and the request sent again on the same credentials — the conversation goes
                // on without that earlier reasoning; refused again, or with the setting off, the client gets a 400 saying why.
                async Task<HttpResponseMessage> AnswerStaleInputItemsAsync(HttpResponseMessage refused)
                {
                    if (!await IsStaleInputItemAsync(refused)) return refused;
                    var stripped = strippedBody is null && resendable && content is null && settings.Current.StripStaleReasoning
                        ? ResponsesReasoningItems.WithoutEncryptedContent(bodyTree) : null;
                    if (stripped is null) throw StaleInputItem(attempt, refused, strippedBody is not null);
                    attempt = Retry(attempt, refused, StaleReasoningRetry, credentials.AccountId ?? accountId);
                    refused.Dispose();
                    bodyTree = stripped;
                    strippedBody = new PooledBuffer(body.Length);
                    GatewayJson.WriteTo(stripped, strippedBody);
                    body = strippedBody;
                    if (compressed is not null) compressed = UpstreamCompression.Compress(body.Span, compression!);
                    capture?.Set(BodyStore.UpstreamRequest, body.Span);
                    logger.LogInformation("Upstream {Provider} refused stale reasoning; resending without encrypted_content", provider.Name);
                    request = Build(credentials);
                    capture?.Set(BodyStore.UpstreamRequestHeaders, DescribeRequest(request));
                    var resent = await SendWithDeadlineAsync(client, request);
                    if (await IsStaleInputItemAsync(resent)) throw StaleInputItem(attempt, resent, true);
                    return resent;
                }
                // 调试捕获（plan §6.5）：记录发给提供商的**最终请求头**（凭据脱敏）。排查
                // "Request not allowed" 这类身份判定问题需要看到实际出去的头，体捕获不包含它们。
                capture?.Set(BodyStore.UpstreamRequestHeaders, DescribeRequest(request));
                var response = await SendWithDeadlineAsync(client, request);
                if (response.StatusCode == HttpStatusCode.UnsupportedMediaType && compressed is not null)
                {
                    // 上游不收压缩的请求体：本请求剩下的发送都改发原文。
                    attempt = Retry(attempt, response, "compression_rejected", credentials.AccountId ?? accountId);
                    response.Dispose();
                    compressed = null;
                    attemptCompressed = null;
                    request = Build(credentials, attemptBody, null);
                    capture?.Set(BodyStore.UpstreamRequestHeaders, DescribeRequest(request));
                    response = await SendWithDeadlineAsync(client, request);
                }
                response = await AnswerStaleInputItemsAsync(response);
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden && subscription && credentials.CanRefresh && resendable)
                {
                    // Plan §5.4: renew a grant once before switching accounts. Direct tokens / API keys cannot be renewed.
                    var used = credentials.AccountId ?? accountId;
                    attempt = Retry(attempt, response, "auth_refresh", used);
                    var refusedStatus = (int)response.StatusCode;
                    var refusedBody = plugin && credentials.PluginKey is not null && V2PluginOf(provider) is not null
                        ? await Astra.Plugins.V2.V2ProviderTransport.ExcerptAsync(response, ct) : null;
                    response.Dispose();
                    try
                    {
                        if (plugin)
                        {
                            // the plugin renews its own sign-in: its loader is asked again, once
                            if (credentials.PluginKey is { } key && V2PluginOf(provider) is { } v2)
                            {
                                // a v2 provider (design/plugin-v2 08 §2): its refresh says whether the account is still good
                                var said = await ((pluginTransport ?? throw NoPluginProviders()).V2 ?? throw NoPluginProviders()).RefreshAsync(v2, PluginProviderOf(provider), key, refusedStatus, refusedBody, ct);
                                pluginTransport.V2SignIn(provider.Id, key, said ?? "", (int)HttpStatusCode.Unauthorized);
                                if (said == "expired") throw new SubscriptionAuthException(used ?? "", "the plugin says the account's sign-in has expired");
                            }
                            else if (credentials.PluginKey is { } key1)
                                await (pluginTransport ?? throw NoPluginProviders()).Providers.ReloadAsync(PluginProviderOf(provider), key1, ct);
                        }
                        else
                            credentials = await auth.ResolveAfterUnauthorizedAsync(provider.Id, used, ct);
                    }
                    catch (SubscriptionAuthException e)
                    {
                        if (failover && used is not null && await FailOverAsync(used, null, e.Message) is { } next)
                        {
                            attempt.Set("astra.attempt.retry", "auth_failover").Error(e.Message).End();
                            accountId = next;
                            continue;
                        }
                        attempt.Error(e.Message);
                        throw new GatewayException(401, "authentication_error", $"提供商 {provider.Name} 的订阅账号需要重新登录：{e.Message}");
                    }
                    attempt.Set("astra.credentials.refreshed", true);
                    request = Build(credentials, attemptBody, attemptCompressed);
                    capture?.Set(BodyStore.UpstreamRequestHeaders, DescribeRequest(request));
                    response = await SendWithDeadlineAsync(client, request);
                    response = await AnswerStaleInputItemsAsync(response);
                }
                if (failover && resendable && response.StatusCode is (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                    && credentials.AccountId is { } rejected)
                {
                    // A new token can still be refused by this model/channel. Cool the account without revoking its grant,
                    // then move the conversation on; direct credentials reach this branch without any refresh attempt.
                    var until = DateTimeOffset.UtcNow + ProviderHealth.AuthCooldown;
                    if (await FailOverAsync(rejected, until, $"{(int)response.StatusCode} 认证被上游拒绝，冷却至 {until.UtcDateTime:yyyy-MM-dd HH:mm} UTC") is { } next)
                    {
                        EndAttempt(attempt, response, "auth_failover");
                        response.Dispose();
                        accountId = next;
                        continue;
                    }
                }
                if (images && balanced && response.StatusCode == HttpStatusCode.TooManyRequests && credentials.AccountId is { } limitedImage)
                {
                    // Per-account image quotas are independent of chat: cool down only the image lane (including for
                    // streamed edits that cannot be resent) so chat sessions on this account keep working.
                    var until = RateLimitResetOf(response, DateTimeOffset.UtcNow);
                    scheduler.CooldownImages(limitedImage, until);
                    tried.Add(limitedImage);
                    if (resendable)
                    {
                        var latest = await auth.ListAccountsAsync(provider.Id, ct);
                        var eligible = keyPool
                            ? latest.Where(a => a.Kind == AccountKinds.ApiKey && a.KeyServes(endpoint.Protocol)).ToList()
                            : latest;
                        if (scheduler.HasImageCandidate(eligible, tried))
                        {
                            logger.LogInformation("Provider {Provider}: image account {From} rate-limited until {Until:yyyy-MM-dd HH:mm} UTC; rotating",
                                provider.Name, limitedImage, until.UtcDateTime);
                            EndAttempt(attempt, response, "rate_limited_failover");
                            response.Dispose();
                            accountId = null;
                            continue;
                        }
                    }
                }
                else if (failover && resendable && response.StatusCode == HttpStatusCode.TooManyRequests && credentials.AccountId is { } limited)
                {
                    var until = RateLimitResetOf(response, DateTimeOffset.UtcNow);
                    if (await FailOverAsync(limited, until, $"429 限流，冷却至 {until.UtcDateTime:yyyy-MM-dd HH:mm} UTC") is { } next)
                    {
                        EndAttempt(attempt, response, "rate_limited_failover");
                        response.Dispose();
                        accountId = next;
                        continue;
                    }
                }
                if (images && response.IsSuccessStatusCode && credentials.AccountId is { } okImage)
                    scheduler.ClearImageCooldown(okImage);
                // 失败时的请求日志（用户要求的排查手段）：地址 + 最终出去的请求头（凭据脱敏）。
                // 只记已保存的账号；请求自带的凭据（relay）连脱敏后的末 4 位也不进日志。
                if (!response.IsSuccessStatusCode && subscription && !keyPool && credentials.AccountId is not null)
                    logger.LogWarning("Upstream {Status} for {Provider} → {Url}; sent: {Headers}",
                        (int)response.StatusCode, provider.Name, url, DescribeRequest(request));
                EndAttempt(attempt, response, null);
                handedOver = true;
                return (response, credentials.AccountId, lease);
            }
        }
        finally
        {
            // Failures must not leak an in-flight slot; on success the caller owns the lease.
            if (!handedOver) lease?.Dispose();
            // An in-flight send holds its own reference (PooledContent).
            strippedBody?.Release();
            opaqueBody?.Release();
        }

        // Copilot answers 401 for Responses input items it no longer accepts (.agents/memory/copilot-responses-item-ids.md).
        // The request is at fault, not the credential: renewing or switching accounts cannot help. True = that refusal (its
        // body is read and kept for the debug capture); any other response comes back readable as it was.
        async Task<bool> IsStaleInputItemAsync(HttpResponseMessage response)
        {
            if (response.StatusCode != HttpStatusCode.Unauthorized || endpoint.Protocol != ApiProtocol.OpenAIResponses
                || !CopilotModelIds.IsCopilot(provider)) return false;
            var text = await ReadLimitedAsync(response, MaxErrorBodyBytes, ct);
            if (!text.Contains(CopilotStaleInputItemMarker, StringComparison.OrdinalIgnoreCase))
            {
                // Any other 401 carries on as usual, and may still be forwarded: its body goes back for that.
                var read = response.Content;
                response.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(text)) { Headers = { ContentType = read.Headers.ContentType } };
                read.Dispose();
                return false;
            }
            capture?.Set(BodyStore.UpstreamResponse, text);
            return true;
        }

        // The client gets a 400: the upstream refused the request's reasoning, whether or not the gateway already dropped it once.
        GatewayException StaleInputItem(TraceSpanBuilder span, HttpResponseMessage response, bool stripped)
        {
            EndAttempt(span, response, null);
            response.Dispose();
            return new GatewayException(400, "invalid_request_error",
                "上游拒绝了请求里的 input：其中的 reasoning 条目（encrypted_content 或条目 ID）已不被上游接受，通常是因为它们来自较早的会话"
                + "（上游返回 401：input item does not belong to this connection）。这是请求内容的问题，与账号和令牌无关。"
                + (stripped
                    ? "网关已去掉这些 reasoning 条目的 encrypted_content 重试过一次，上游仍然拒绝。请新开一个会话后重试。"
                    : settings.Current.StripStaleReasoning
                        ? "请新开一个会话，或从 input 中去掉这些 reasoning 条目后重试。"
                        : "请新开一个会话，或从 input 中去掉这些 reasoning 条目后重试；也可以在设置里打开「自动丢弃过期的推理内容」。"));
        }

        TraceSpanBuilder Retry(TraceSpanBuilder span, HttpResponseMessage response, string reason, string? account)
        {
            EndAttempt(span, response, reason);
            var next = StartAttempt().Set("astra.account.id", account).Set("astra.transport", plugin ? "plugin" : null);
            attempts.Changed?.Invoke();
            return next;
        }

        // Each attempt names its provider: a pool request's attempts can go to several (.plan/observability.md §2.3).
        TraceSpanBuilder StartAttempt() => attempts.Last = trace.Start(TraceSpanNames.Attempt, TraceSpanKinds.Client)
            .Set("astra.provider.id", provider.Id).Set("astra.provider.name", provider.Name);

        // Diagnostics of the path this HTTP send takes (issue #57): account proxy > provider proxy > the global
        // resolution. Only credential-free addresses are recorded; a malformed legacy proxy must never break the request.
        void RecordProxyPath(TraceSpanBuilder span, Uri? target, string? accountProxy)
        {
            if (target is null) return;
            try
            {
                var explicitProxy = !string.IsNullOrEmpty(accountProxy) ? accountProxy : provider.HttpProxy;
                var resolution = explicitProxy is not null
                    ? SystemProxy.InspectExplicit(explicitProxy, !string.IsNullOrEmpty(accountProxy) ? "account" : "provider", target)
                    : SystemProxy.InspectCurrent(target);
                span.Set("astra.proxy.mode", resolution.Mode)
                    .Set("astra.proxy.source", resolution.Source)
                    .Set("astra.proxy.url", resolution.Proxy)
                    .Set("astra.proxy.bypassed", resolution.Bypassed)
                    .Set("astra.proxy.egress.ip", SystemProxy.CachedEgress(resolution));
            }
            catch (Exception e) when (e is UriFormatException or ArgumentException or PlatformNotSupportedException)
            {
            }
        }

        // What the attempt's response said: status, upstream request id, rate-limit state, why it was retried.
        void EndAttempt(TraceSpanBuilder span, HttpResponseMessage response, string? retry)
        {
            var status = (int)response.StatusCode;
            span.Set("http.response.status_code", status).Set("astra.attempt.retry", retry)
                .Set("astra.upstream.request_id", FirstHeader(response, "x-request-id", "request-id", "x-goog-request-id", "cf-ray"));
            foreach (var name in RateLimitHeaders)
                if (response.Headers.TryGetValues(name, out var values) && values.FirstOrDefault() is { Length: > 0 } value)
                    span.Set("astra.ratelimit." + name, Truncate(value, 100));
            if (response.Headers.TryGetValues("openai-processing-ms", out var processing)
                && long.TryParse(processing.FirstOrDefault(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var ms))
                span.Set("astra.upstream.processing_ms", ms);
            if (response.IsSuccessStatusCode) span.Ok();
            else span.Error(status.ToString(System.Globalization.CultureInfo.InvariantCulture));
            span.End();
            attempts.Changed?.Invoke();
        }

        async Task<string?> FailOverAsync(string from, DateTimeOffset? cooldownUntil, string reason)
        {
            tried.Add(from);
            var next = await auth.FailOverAsync(provider.Id, from, cooldownUntil, reason, tried, setCurrent: !SwitchModes.UsesScheduler(switchMode), ct: ct);
            if (next is not null)
                logger.LogInformation("Provider {Provider}: account {From} → {To} ({Reason})", provider.Name, from, next, reason);
            return next;
        }

        /// <summary>
        /// 调试视图：请求地址 + 最终出去的请求头。凭据头只留 scheme 与末 4 位——日志和请求详情
        /// 都可能被截图分享，令牌本体永远不落盘。
        /// </summary>
        static string DescribeRequest(HttpRequestMessage request)
        {
            string Redact(string value)
            {
                var space = value.IndexOf(' ');
                var tail = value.Length <= 8 ? "••••" : "••••" + value[^4..];
                return space > 0 ? value[..(space + 1)] + tail : tail;
            }

            var headers = new JsonObject();
            foreach (var (name, values) in request.Headers)
            {
                var value = string.Join(", ", values);
                headers[name] = name is "Authorization" or "X-Api-Key" or "Cookie" ? Redact(value) : value;
            }
            return new JsonObject
            {
                ["url"] = request.RequestUri?.ToString(),
                ["headers"] = headers,
            }.ToJsonString();
        }

        HttpRequestMessage Build(UpstreamAuth a, PooledBuffer? overrideBody = null, byte[]? overrideCompressed = null)
        {
            var sendBody = overrideBody ?? body;
            var sendCompressed = overrideBody is not null ? overrideCompressed : compressed;
            var target = a.QueryName is not null && a.QueryValue is not null ? UpstreamUrls.WithQuery(url, a.QueryName, a.QueryValue) : url;
            var request = new HttpRequestMessage(HttpMethod.Post, target)
            {
                Content = content?.Invoke() ?? (sendCompressed is null ? new PooledContent(sendBody) : UpstreamCompression.Content(sendCompressed, compression!)),
            };
            if (a.Bridge is { } bridge) request.Options.Set(Astra.Gateway.ClaudeBridge.ClaudeBridgeHandler.TargetOption, bridge);
            if (plugin)
            {
                // which of the plugin's accounts, its own proxy, and the conversation (the plugin's session)
                if (a.PluginKey is { } key) request.Options.Set(PluginFetchHandler.AccountOption, key);
                if (a.Proxy is { Length: > 0 } proxy) request.Options.Set(PluginFetchHandler.ProxyOption, proxy);
                if (stickyKey is { Length: > 0 }) request.Headers.TryAddWithoutValidation(PluginFetchHandler.ConversationHeader, stickyKey);
                WorkPlace.Tell(request, bodyTree);
            }
            if (claudeMode == ClaudeHeaderMode.Relay)
            {
                // Claude Code → Claude subscription: its own headers verbatim, only the credential and the OAuth beta change.
                ClaudeOAuthHeaders.ApplyRelay(request, clientRequest.Headers, upstreamModel, provider.ExtraHeaders, DefaultAnthropicVersion);
                ApplyHeaderEdits(request);
                a.Apply(request);
                return request;
            }
            request.Headers.TryAddWithoutValidation("Accept", accept ?? (stream ? "text/event-stream" : "application/json"));
            // Issue #56: ask upstreams and proxies not to compress SSE streams (an unflushed compressor batches frames).
            if (stream)
            {
                request.Headers.AcceptEncoding.Clear();
                request.Headers.AcceptEncoding.ParseAdd("identity");
            }
            request.Headers.TryAddWithoutValidation("User-Agent",
                passthrough && clientRequest.Headers.UserAgent.Count > 0 ? clientRequest.Headers.UserAgent.ToString() : UserAgent);
            if (endpoint.Protocol == ApiProtocol.Anthropic && !CloudProviders.IsVertex(provider))
            {
                var version = passthrough ? clientRequest.Headers["anthropic-version"].ToString() : "";
                request.Headers.TryAddWithoutValidation("anthropic-version", string.IsNullOrEmpty(version) ? DefaultAnthropicVersion : version);
                if (passthrough && clientRequest.Headers["anthropic-beta"].ToString() is { Length: > 0 } beta)
                    request.Headers.TryAddWithoutValidation("anthropic-beta", beta);
            }
            if (passthrough && endpoint.Protocol is ApiProtocol.OpenAIChat or ApiProtocol.OpenAIResponses
                && clientRequest.Headers["openai-beta"].ToString() is { Length: > 0 } openaiBeta)
                request.Headers.TryAddWithoutValidation("OpenAI-Beta", openaiBeta);
            // codex-cli 每个聊天后端请求都带 session-id / thread-id；直通时原样带上
            // （chatgpt.com 用它做缓存亲和）。只转发现有值，绝不替客户端编造。
            if (passthrough && endpoint.Protocol == ApiProtocol.OpenAIResponses)
            {
                foreach (var name in (string[])["session-id", "thread-id", "x-client-request-id"])
                    if (clientRequest.Headers[name].ToString() is { Length: > 0 } forwarded)
                        request.Headers.TryAddWithoutValidation(name, forwarded);
            }
            foreach (var (name, value) in provider.ExtraHeaders)
            {
                request.Headers.Remove(name);
                request.Headers.TryAddWithoutValidation(name, value);
            }
            ProviderClientHeaders.Apply(provider, request, clientRequest.Headers);
            // Non-Claude-Code callers of a Claude subscription: either the Claude Code identity
            // (subscription.mimic_claude_code — canonical headers only, nothing of the client's leaks
            // through) or just the betas OAuth tokens require.
            if (claudeMimic)
                ClaudeCodeMimicry.ApplyHeaders(request, accountId ?? provider.Id, claudeSessionId, oauth: claudeMode != ClaudeHeaderMode.Mimic);
            else if (claudeMode == ClaudeHeaderMode.Compat) ClaudeOAuthHeaders.ApplyCompat(request, clientRequest.Headers);
            ApplyHeaderEdits(request);
            // 凭据 + 上游 CLI 固定头（Authorization / chatgpt-account-id）。
            a.Apply(request);
            // AWS SigV4 covers the final body, so it is signed once the content is set (a streamed form is never signed).
            if (content is null) AwsSigV4.SignIfRequested(request, sendBody.Span);
            return request;
        }

        // onUpstream's headers (MiddlewareHeader refuses credentials and framing headers), after everything the gateway
        // writes itself except the credential, so a plugin's identity wins and the key is still the gateway's.
        void ApplyHeaderEdits(HttpRequestMessage request)
        {
            if (headerEdits is null) return;
            foreach (var edit in headerEdits)
            {
                request.Headers.Remove(edit.Name);
                if (edit.Value is not null) request.Headers.TryAddWithoutValidation(edit.Name, edit.Value);
            }
        }
    }

    /// <summary>
    /// When a rate-limited account may be used again: Anthropic's <c>anthropic-ratelimit-unified-reset</c> (unix
    /// seconds), else <c>Retry-After</c>, else five minutes. Clamped to [1 minute, 7 days].
    /// </summary>
    public static DateTimeOffset RateLimitResetOf(HttpResponseMessage response, DateTimeOffset now)
    {
        DateTimeOffset? at = null;
        if (response.Headers.TryGetValues("anthropic-ratelimit-unified-reset", out var values)
            && long.TryParse(values.FirstOrDefault(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var unix))
            at = DateTimeOffset.FromUnixTimeSeconds(unix);
        else if (response.Headers.RetryAfter is { } retry)
            at = retry.Date ?? (retry.Delta is { } delta ? now + delta : null);
        var until = at ?? now + TimeSpan.FromMinutes(5);
        if (until < now + TimeSpan.FromMinutes(1)) until = now + TimeSpan.FromMinutes(1);
        if (until > now + TimeSpan.FromDays(7)) until = now + TimeSpan.FromDays(7);
        return until;
    }

    /// <summary>Appends the client's query string (e.g. Claude Code's <c>?beta=true</c>) to the upstream URL.</summary>
    public static string WithClientQuery(string url, QueryString query)
    {
        if (!query.HasValue || query.Value is not { Length: > 1 } q) return url;
        return url.Contains('?') ? url + "&" + q[1..] : url + q;
    }

    /// <summary>Relay path: hands Anthropic's rate-limit / request-id headers back to Claude Code.</summary>
    private static void RelayResponseHeaders(HttpResponseMessage response, HttpResponse target)
    {
        foreach (var (name, values) in response.Headers)
            if (ClaudeOAuthHeaders.IsRelayedResponseHeader(name))
                target.Headers[name] = string.Join(",", values);
    }

    /// <summary>The upstream attempt span being recorded, so a failover can mark it even when the send threw.</summary>
    private sealed class AttemptTrace
    {
        public TraceSpanBuilder? Last { get; set; }

        /// <summary>Called when an attempt has its account (it is about to be sent) and when it ends: the live feed follows.</summary>
        public Action? Changed { get; init; }
    }

    /// <summary>
    /// One route's version of a request (provider pools, issue #2): where it goes, how it is written for that provider,
    /// and the bytes sent. <see cref="OwnedPayload"/> is the pooled buffer this plan allocated (null = the client's bytes).
    /// </summary>
    private sealed record UpstreamPlan(
        GatewayRoute Route, ProviderEndpoint Endpoint, bool Passthrough, ClaudeHeaderMode ClaudeMode, IProtocolCodec? UpstreamCodec,
        string Model, string UpstreamModel, bool Stream, bool ClientWantsStream, bool ForceResponsesStream,
        bool InjectedChatUsage, EffectiveModel Effective, JsonObject UpstreamTree, PooledBuffer Payload, PooledBuffer? OwnedPayload, string Url,
        IReadOnlyList<MiddlewareHeader> HeaderEdits)
    {
        /// <summary>Puts this plan's provider, protocol and models back on the record.</summary>
        public void ApplyTo(RequestRecord record)
        {
            record.ProviderId = Route.Provider.Id;
            record.ProviderName = Route.Provider.Name;
            record.UpstreamProtocol = Endpoint.Protocol.ToId();
            record.Passthrough = Passthrough;
            record.RequestedModel = Model;
            record.UpstreamModel = UpstreamModel;
            record.Stream = Stream;
            record.SystemModelId = Effective.SystemModelId;
        }
    }

    /// <summary>How outbound headers are built for a Claude subscription upstream.</summary>
    private enum ClaudeHeaderMode
    {
        /// <summary>Not a Claude subscription upstream.</summary>
        None,

        /// <summary>A non-subscription Anthropic upstream with <c>subscription.mimic_claude_code</c> on: the Claude Code identity, without the OAuth beta.</summary>
        Mimic,

        /// <summary>Claude Code itself on the pass-through path: relay its headers verbatim.</summary>
        Relay,

        /// <summary>Any other caller (policy lifted, or translated): minimal OAuth compatibility headers.</summary>
        Compat,
    }

    private async Task StreamAsync(
        HttpContext ctx, HttpResponseMessage response, IResponseDecoder? decoder, IResponseEncoder? encoder,
        Func<IResponseEncoder?> createErrorEncoder, ResponseObserver observer, Stopwatch sw, IReadOnlyDictionary<string, string> restore,
        bool dropChatUsageChunk, ResponsesItemIds? itemIds, BodyCapture? capture, int idleTimeoutSec, bool asJsonArray, CancellationToken ct)
    {
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = asJsonArray ? "application/json" : "text/event-stream; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Response.Headers["X-Accel-Buffering"] = "no";

        var upstreamCapture = capture is null ? null : new MemoryStream();
        var clientCapture = capture is null ? null : new StringBuilder();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new IdleTimeoutReader(stream, idleTimeoutSec, ct, observer);
        var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        var outText = new StringBuilder();
        var utf8 = Encoding.UTF8.GetEncoder();
        var output = ctx.Response.BodyWriter;
        var array = asJsonArray ? new JsonArrayBody() : null;
        var sawSseEvent = false;
        // Pass-through with nothing to change on the way (no placeholder to restore, no injected usage chunk to
        // drop, no item ids to pin, no capture, SSE to SSE): the upstream bytes are the answer. They are forwarded as
        // they arrive and only parsed to observe usage, first token and errors — no event is decoded to text and encoded back.
        var restorer = new PrivacyStreamRestorer(restore);
        var forwardBytes = encoder is null && restore.Count == 0 && !dropChatUsageChunk && itemIds is null && !asJsonArray && capture is null;
        // Upstream bytes until the first SSE event parses: a body that never becomes SSE (a JSON object /
        // array from an upstream ignoring alt=sse or the stream flag) is decoded or forwarded from here. One exception:
        // an upstream that declared SSE and opened with a comment line (a heartbeat while the model is still thinking)
        // is not held — no JSON body starts with ':' — so heartbeats reach the client at once, both on byte pass-through
        // and on parsed SSE streams (injected usage filter, privacy restore, or protocol conversion; issue #56).
        PooledBuffer? rawPending = null;
        var declaredSse = response.Content.Headers.ContentType?.MediaType?.Equals("text/event-stream", StringComparison.OrdinalIgnoreCase) == true;
        var forwardDeclaredSse = forwardBytes && declaredSse;
        bool? opensWithComment = null; // decided by the stream's first non-whitespace byte
        var sawComment = false;
        using var parser = new SseParser
        {
            OnComment = !forwardBytes && !asJsonArray
                ? comment =>
                {
                    if (!sawSseEvent && !declaredSse) return;
                    sawComment = true;
                    outText.Append(comment).Append("\n\n");
                }
                : null,
        };

        try
        {
            while (true)
            {
                var read = await reader.ReadAsync(buffer);
                if (read == 0) break;
                var chunk = buffer.AsMemory(0, read);
                sawComment = false;
                var events = parser.Feed(chunk.Span);
                if (forwardDeclaredSse && opensWithComment is null && chunk.Span.TrimStart(" \t\r\n"u8) is { IsEmpty: false } start)
                    opensWithComment = start[0] == (byte)':';
                if (!sawSseEvent && events.Count == 0 && !sawComment && opensWithComment != true)
                {
                    (rawPending ??= new PooledBuffer(read)).Write(chunk.Span);
                    if (upstreamCapture is not null) AppendCapped(upstreamCapture, chunk.Span);
                    continue;
                }
                if (upstreamCapture is not null) AppendCapped(upstreamCapture, chunk.Span);
                if (forwardBytes)
                {
                    foreach (var sse in events) Observe(sse);
                    if (!sawSseEvent && rawPending is not null)
                    {
                        // the start of the stream, held while it could still have been a plain JSON body
                        await output.WriteAsync(rawPending.Memory, ct);
                        rawPending.Release();
                        rawPending = null;
                    }
                    sawSseEvent = true;
                    await output.WriteAsync(chunk, ct);
                    observer.Written();
                    continue;
                }
                sawSseEvent = true;
                rawPending?.Release();
                rawPending = null;
                foreach (var sse in events) Handle(sse);
                await FlushAsync();
                // A JSON array is not a whole answer until its closing bracket, written only at the upstream's end.
                if (array is null) observer.Written();
            }
            foreach (var sse in parser.Flush())
            {
                if (forwardBytes) Observe(sse);
                else Handle(sse);
            }
            if (!sawSseEvent && rawPending is not null) await HandleNonSseBodyAsync(Encoding.UTF8.GetString(rawPending.Span));
            // Issue #59: a Chat SSE stream that sent chunks and hit clean EOF with neither finish_reason nor [DONE]
            // was truncated upstream — surface an error instead of synthesizing a deceptive normal finish.
            if (sawSseEvent && decoder is Protocol.Chat.ChatResponseDecoder { IsTruncatedStream: true })
            {
                const string truncatedMessage = "上游流式响应未给出结束标记便提前结束。";
                if (!ctx.Response.HasStarted)
                    throw new UpstreamStreamBrokenException(truncatedMessage, new EndOfStreamException(truncatedMessage));
                await EmitMidStreamErrorAsync(502, "upstream_truncated", truncatedMessage);
                return;
            }
            if (decoder is not null) Emit(decoder.Complete());
            // Text a placeholder-shaped tail was holding back, when the stream ended without a frame to release it.
            foreach (var held in restorer.Flush()) WriteRestored(held);
            await FlushAsync();
            await CloseArrayAsync();
        }
        catch (UpstreamIdleTimeoutException e) when (ctx.Response.HasStarted)
        {
            // Both conversion and pass-through streams: emit an error event in the client's protocol (issue #59).
            await EmitMidStreamErrorAsync(504, "timeout", e.Message);
            throw;
        }
        catch (UpstreamStreamBrokenException e) when (ctx.Response.HasStarted)
        {
            // A trailing TCP reset after the complete answer was already delivered is not a mid-stream failure.
            if (observer.Delivered) return;
            await EmitMidStreamErrorAsync(502, "upstream_disconnected", e.Message);
            throw;
        }
        finally
        {
            rawPending?.Release();
            ArrayPool<byte>.Shared.Return(buffer);
            if (capture is not null)
            {
                capture.Set(BodyStore.UpstreamResponse, upstreamCapture!);
                capture.Set(BodyStore.ClientResponse, clientCapture!);
            }
        }

        void Observe(SseEvent sse)
        {
            foreach (var e in decoder?.DecodeSse(sse) ?? []) observer.Observe(e, sw.ElapsedMilliseconds);
        }

        void Handle(SseEvent sse)
        {
            var events = decoder?.DecodeSse(sse) ?? [];
            if (encoder is null)
            {
                // Pass-through: observe, then forward the event unchanged (minus our injected usage chunk, with
                // Copilot's item ids pinned).
                foreach (var e in events) observer.Observe(e, sw.ElapsedMilliseconds);
                if (dropChatUsageChunk && IsChatUsageOnlyChunk(sse.Data)) return;
                WriteFrame(itemIds is null ? sse : sse with { Data = itemIds.Pin(sse.Data) });
                return;
            }
            Emit(events);
        }

        /// <summary>The upstream never spoke SSE: decode (conversion) or forward (pass-through) the raw JSON body.</summary>
        async Task HandleNonSseBodyAsync(string raw)
        {
            JsonObject? body = null;
            JsonArray? arrayBody = null;
            try
            {
                switch (JsonNode.Parse(raw))
                {
                    case JsonObject o:
                        body = o;
                        break;
                    case JsonArray a:
                        arrayBody = a;
                        break;
                }
            }
            catch (JsonException)
            {
                // Not JSON (HTML error page with a 200, padding…): nothing to decode.
            }

            if (encoder is null)
            {
                // Pass-through: the client wanted a stream but got a body — hand the body over untouched.
                if (body is not null || arrayBody is not null)
                    Write(PrivacyGuardService.RestoreJson(raw, restore));
                return;
            }
            if (decoder is null) return;
            if (body is not null)
            {
                Emit(decoder.DecodeJson(body), wholeBody: true);
            }
            else if (arrayBody is not null)
            {
                // Gemini's non-alt=sse shape: an array of GenerateContentResponse chunks.
                foreach (var element in arrayBody.OfType<JsonObject>())
                    Emit(decoder.DecodeSse(new SseEvent(null, element.ToJsonString(GatewayJson.Options))), wholeBody: true);
            }
        }

        void Emit(IEnumerable<UnifiedStreamEvent> events, bool wholeBody = false)
        {
            foreach (var e in events)
            {
                observer.Observe(e, sw.ElapsedMilliseconds, wholeBody);
                if (encoder is null) continue;
                foreach (var frame in encoder.OnEvent(e)) WriteFrame(frame);
            }
        }

        async Task EmitMidStreamErrorAsync(int status, string type, string message)
        {
            var err = new ErrorEvent(status, type, message);
            observer.Observe(err, sw.ElapsedMilliseconds);
            // If raw pass-through broke mid-line, terminate the incomplete line before writing the error frame.
            if (forwardBytes && !asJsonArray) outText.Append("\n\n");
            var errorEncoder = encoder ?? createErrorEncoder();
            if (errorEncoder is not null)
            {
                foreach (var frame in errorEncoder.OnEvent(err)) WriteRestored(frame);
            }
            else
            {
                WriteRestored(new SseEvent(null, GenericError(type, message).ToJsonString(GatewayJson.Options)));
            }
            try
            {
                await FlushAsync();
                await CloseArrayAsync();
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // The client also left before receiving the error event.
            }
        }

        void WriteFrame(SseEvent frame)
        {
            // Placeholders go back frame by frame, protocol-aware: across frames, inside tool-call arguments (see
            // PrivacyStreamRestorer). Nothing to restore: the frame is formatted straight into the pending text.
            if (restore.Count == 0) WriteRestored(frame);
            else foreach (var restored in restorer.Process(frame)) WriteRestored(restored);
        }

        void WriteRestored(SseEvent frame)
        {
            if (asJsonArray) Write(frame.Data);
            else SseWriter.AppendTo(outText, frame);
        }

        void Write(string text)
        {
            if (array is { } writer) writer.Add(text);
            else outText.Append(text);
        }

        async Task FlushAsync()
        {
            if (array is { })
            {
                var drained = array.Drain();
                if (drained is null) return;
                if (clientCapture is not null) clientCapture.Append(drained, 0, Math.Min(drained.Length, BodyStore.MaxBytes - clientCapture.Length));
                await ctx.Response.WriteAsync(drained, ct);
                await ctx.Response.Body.FlushAsync(ct);
                return;
            }
            if (outText.Length == 0) return;
            if (clientCapture is not null) clientCapture.Append(outText, 0, Math.Min(outText.Length, BodyStore.MaxBytes - clientCapture.Length));
            // Encoded chunk by chunk into the response pipe: the pending text never becomes one string.
            foreach (var part in outText.GetChunks()) utf8.Convert(part.Span, output, flush: false, out _, out _);
            utf8.Convert([], output, flush: true, out _, out _);
            outText.Clear();
            await output.FlushAsync(ct);
        }

        async Task CloseArrayAsync()
        {
            if (array?.Close() is not { } tail) return;
            if (clientCapture is not null && clientCapture.Length < BodyStore.MaxBytes) clientCapture.Append(tail);
            await ctx.Response.WriteAsync(tail, ct);
            await ctx.Response.Body.FlushAsync(ct);
        }
    }

    private static async Task BufferAsync(
        HttpContext ctx, HttpResponseMessage response, IResponseDecoder? decoder, IResponseEncoder? encoder,
        ResponseObserver observer, Stopwatch sw, IReadOnlyDictionary<string, string> restore, BodyCapture? capture,
        int idleTimeoutSec, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new IdleTimeoutReader(stream, idleTimeoutSec, ct, observer);
        var declared = response.Content.Headers.ContentLength;
        var body = new PooledBuffer(declared is >= 0 and < int.MaxValue ? (int)declared : 64 * 1024);
        try
        {
            await body.ReadToEndAsync(reader.ReadAsync);

            JsonObject? json = null;
            var validUtf8 = Utf8.IsValid(body.Span);
            try
            {
                // Parsed from its UTF-8 bytes: the body only becomes a string when something has to rewrite it.
                // Invalid UTF-8 (a binary error page, say) is not JSON, which is what the string path found too.
                if (validUtf8 && (decoder is not null || encoder is not null)) json = JsonNode.Parse(body.Span) as JsonObject;
            }
            catch (JsonException)
            {
                // Not JSON: forwarded as-is on the pass-through path; the conversion path reports it below.
            }

            var events = json is null || decoder is null ? [] : decoder.DecodeJson(json).ToList();
            // One complete body: usage and errors are real, but there is no first-token moment to measure.
            foreach (var e in events) observer.Observe(e, sw.ElapsedMilliseconds, wholeBody: true);

            if (encoder is null)
            {
                ctx.Response.ContentType = response.Content.Headers.ContentType?.ToString() ?? "application/json";
                ctx.Response.StatusCode = 200;
                if (restore.Count == 0 && (capture is null || validUtf8))
                {
                    // The same UTF-8 bytes serve both capture parts and the client. Keep the text
                    // path for invalid UTF-8 under capture, where decoding replaces malformed input.
                    capture?.SetPassthroughResponse(body.Span);
                    await ctx.Response.Body.WriteAsync(body.Memory, ct);
                    return;
                }
                var passthrough = PrivacyGuardService.RestoreJson(Encoding.UTF8.GetString(body.Span), restore);
                capture?.Set(BodyStore.UpstreamResponse, passthrough);
                capture?.Set(BodyStore.ClientResponse, passthrough);
                await ctx.Response.WriteAsync(passthrough, ct);
                return;
            }

            if (json is null) throw new GatewayException(502, "api_error", "上游返回的不是 JSON：" + Truncate(Encoding.UTF8.GetString(body.Span[..Math.Min(body.Length, 1200)]), 300));
            capture?.Set(BodyStore.UpstreamResponse, body.Span);
            foreach (var e in events) encoder.OnEvent(e);
            ctx.Response.ContentType = "application/json";
            ctx.Response.StatusCode = 200;
            await WriteJsonAsync(ctx, encoder.BuildJson(), restore, capture, ct);
        }
        finally
        {
            body.Release();
        }
    }

    /// <summary>
    /// Writes a whole JSON answer: straight from the tree into the response pipe as UTF-8, unless a placeholder
    /// has to be restored or the body captured — those need the text.
    /// </summary>
    private static async Task WriteJsonAsync(HttpContext ctx, JsonNode payload, IReadOnlyDictionary<string, string> restore,
        BodyCapture? capture, CancellationToken ct)
    {
        if (restore.Count == 0 && capture is null)
        {
            GatewayJson.WriteTo(payload, ctx.Response.BodyWriter);
            await ctx.Response.BodyWriter.FlushAsync(ct);
            return;
        }
        var output = PrivacyGuardService.RestoreJson(payload.ToJsonString(GatewayJson.Options), restore);
        capture?.Set(BodyStore.ClientResponse, output);
        await ctx.Response.WriteAsync(output, ct);
    }

    /// <summary>
    /// 上游被强制成流式（codex backend 只接受 stream:true），但客户端要的是非流式：
    /// 把整个 SSE 读完喂给解码器，再用客户端的编码器拼出**一个**完整 JSON 响应。
    /// 直接回客户端协议的 JSON（与 BufferAsync 的非转换分支一致），不做二次转换。
    /// </summary>
    private async Task CollapseStreamAsync(
        HttpContext ctx, HttpResponseMessage response, IResponseDecoder? decoder, IResponseEncoder? encoder,
        ResponseObserver observer, Stopwatch sw, IReadOnlyDictionary<string, string> restore,
        BodyCapture? capture, int idleTimeoutSec, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new IdleTimeoutReader(stream, idleTimeoutSec, ct, observer);
        using var parser = new SseParser();
        var upstreamCapture = capture is null ? null : new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        PooledBuffer? rawPending = null;
        var sawSseEvent = false;
        try
        {
            while (true)
            {
                var read = await reader.ReadAsync(buffer);
                if (read == 0) break;
                if (upstreamCapture is not null) AppendCapped(upstreamCapture, buffer.AsSpan(0, read));
                var events = parser.Feed(buffer.AsSpan(0, read));
                if (events.Count > 0)
                {
                    sawSseEvent = true;
                    rawPending?.Release();
                    rawPending = null;
                }
                else if (!sawSseEvent)
                {
                    (rawPending ??= new PooledBuffer(read)).Write(buffer.AsSpan(0, read));
                }
                foreach (var sse in events) Emit(decoder?.DecodeSse(sse) ?? []);
            }
            foreach (var sse in parser.Flush()) Emit(decoder?.DecodeSse(sse) ?? []);
            if (!sawSseEvent && rawPending is not null && JsonNode.Parse(rawPending.Span) is JsonObject whole)
                Emit(decoder?.DecodeJson(whole) ?? [], wholeBody: true);
        }
        finally
        {
            rawPending?.Release();
            ArrayPool<byte>.Shared.Return(buffer);
        }
        Emit(decoder?.Complete() ?? []);
        if (capture is not null) capture.Set(BodyStore.UpstreamResponse, upstreamCapture!);

        // 非转换路径没有客户端编码器：把上游的完整响应对象原样透出，只是去掉了 SSE 外壳。
        JsonObject payload;
        if (encoder is null)
            payload = decoder?.FinalResponse
                      ?? throw new GatewayException(502, "api_error", "上游强制流式但响应里没有完整结果。");
        else
            payload = encoder.BuildJson();
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "application/json";
        await WriteJsonAsync(ctx, payload, restore, capture, ct);

        void Emit(IEnumerable<UnifiedStreamEvent> events, bool wholeBody = false)
        {
            foreach (var e in events) observer.Observe(e, sw.ElapsedMilliseconds, wholeBody);
        }
    }

    // Debug capture keeps at most what BodyStore writes, as the upstream's own bytes (no UTF-16 copy); a long stream
    // must not grow it without bound.
    private static void AppendCapped(MemoryStream capture, ReadOnlySpan<byte> utf8)
    {
        var room = BodyStore.MaxBytes - (int)capture.Length;
        if (room > 0) capture.Write(utf8[..Math.Min(utf8.Length, room)]);
    }

    private async Task ForwardErrorAsync(
        HttpContext ctx, HttpResponseMessage response, RequestRecord record, ApiProtocol inbound, bool passthrough,
        IProtocolCodec? clientCodec, IProtocolCodec? upstreamCodec, BodyCapture? capture, CancellationToken ct)
    {
        var status = (int)response.StatusCode;
        var text = await ReadLimitedAsync(response, MaxErrorBodyBytes, ct);
        capture?.Set(BodyStore.UpstreamResponse, text);
        var (type, message) = upstreamCodec?.DecodeError(status, text) ?? ("upstream_error", Truncate(text, 500));
        record.Status = RequestStatus.UpstreamError;
        record.ErrorType = type;
        record.ErrorMessage = Truncate(message, 2000);

        ctx.Response.StatusCode = status;
        if (passthrough)
        {
            // Same protocol: the upstream error body is already in the client's format.
            ctx.Response.ContentType = response.Content.Headers.ContentType?.ToString() ?? "application/json";
            if (response.Headers.RetryAfter is { } retry) ctx.Response.Headers.RetryAfter = retry.ToString();
            capture?.Set(BodyStore.ClientResponse, text);
            await ctx.Response.WriteAsync(text, ct);
            return;
        }
        var body = (clientCodec ?? codecs.Get(inbound))?.EncodeError(status, type, message) ?? GenericError(type, message);
        ctx.Response.ContentType = "application/json";
        if (response.Headers.RetryAfter is { } retryAfter) ctx.Response.Headers.RetryAfter = retryAfter.ToString();
        var json = body.ToJsonString(GatewayJson.Options);
        capture?.Set(BodyStore.ClientResponse, json);
        await ctx.Response.WriteAsync(json, ct);
    }

    // ------------------------------------------------------------------ record

    /// <summary>An answer that ended in an upstream error event (written to the client in its own shape) is that error.</summary>
    private static void RecordUpstreamError(RequestRecord record, ResponseObserver observer)
    {
        if (observer.Error is not { } err) return;
        record.Status = RequestStatus.UpstreamError;
        record.ErrorType = err.Type;
        record.ErrorMessage = Truncate(err.Message, 2000);
    }

    private void Finish(RequestRecord record, ResponseObserver observer, Stopwatch sw, EffectiveModel? effective, Provider? provider, string locale)
    {
        record.TotalMs = sw.ElapsedMilliseconds;
        record.TtftMs = observer.TtftMs;
        if (observer.Usage is not null)
        {
            record.UsageSource = "reported";
            record.UsageRawJson = observer.RawUsage?.ToJsonString(GatewayJson.Options);
        }
        if (effective is not null)
        {
            try
            {
                RequestBilling.Apply(record, observer.Usage, effective.Pricing, locale,
                    subscriptionEquivalent: provider?.AuthScheme == AuthSchemes.OAuthSubscription);
            }
            catch (Exception e)
            {
                logger.LogError(e, "Billing failed for request {Id}", record.Id);
            }
        }
        var generated = observer.Usage is null ? 0 : observer.Usage.Get(TokenTypes.Output) + observer.Usage.Get(TokenTypes.Reasoning);
        GenerationTiming.Apply(record, generated, observer.LastOutputMs);
    }

    // ------------------------------------------------------------------ tracing

    private TraceLink LinkOf(string requestId, ApiProtocol inbound, JsonObject body, IHeaderDictionary headers, string? inboundTraceId)
    {
        var chain = TraceKeys.ChainOf(inbound, body);
        return linker.Link(requestId, TraceKeys.SessionOf(inbound, body, headers, chain), chain, TraceKeys.LastMessageOf(inbound, body), inboundTraceId);
    }

    private static void ApplyLink(RequestRecord record, TraceLink link)
    {
        record.TraceId = link.TraceId;
        record.SessionKey = link.SessionKey;
        record.ChainKey = link.ChainKey;
        record.TurnId = link.TurnId;
        record.ParentRequestId = link.ParentRequestId;
        record.Step = link.Step;
        record.CallKind = link.CallKind;
        record.LinkSource = link.LinkSource;
    }

    /// <summary>Closes the request's spans into <see cref="RequestRecord.Spans"/> and remembers the tool calls it made.</summary>
    /// <summary>The request log's mark of a routing-group decision: the member that served (or is first in line), why, and that it took over from a failed one.</summary>
    private static RoutingReport GroupReport(RoutingGroup group, GroupCandidate candidate, int attempt) =>
        new(group.ModelId, candidate.Model, "group", group.Mode, Reason: attempt > 0 ? RankReasons.Failover : candidate.Reason);

    private void FinishTrace(RequestRecord record, RequestTrace trace, TraceLink? link, string? inboundTraceId, ResponseObserver observer,
        TraceSpanBuilder? responseSpan, bool middlewareResponse, int restorable, string operation = "chat")
    {
        record.FinishReason = observer.Finish is { } finish ? FinishReasonId(finish) : null;
        record.RawFinishReason = observer.RawFinish;
        record.ToolCalls = observer.ToolCallIds.Count;
        if (responseSpan is not null)
        {
            responseSpan.Set("astra.protocol.client", record.InboundProtocol).Set("astra.response.reads", observer.Reads)
                .Set("astra.response.max_gap_ms", observer.MaxGapMs).Set("astra.response.events", observer.Events)
                .Set("astra.response.tool_calls", record.ToolCalls).Set("gen_ai.response.finish_reasons", record.FinishReason)
                .Set("astra.response.raw_finish_reason", observer.RawFinish)
                .Set("astra.response.finish_missing", observer.Finish == FinishReason.Other && observer.RawFinish is null ? true : null)
                .Set("astra.response.tool_names", observer.ToolNames.Count == 0 ? null : Truncate(string.Join(",", observer.ToolNames), 300))
                .Set("astra.restore.placeholders", restorable).Set("astra.middleware.response", middlewareResponse);
            // The model's own phases inside the response (.plan/observability.md §5): thinking, writing, tool calls.
            responseSpan.Set("astra.response.reasoning_chars", observer.ReasoningChars).Set("astra.response.text_chars", observer.TextChars);
            if (observer.ReasoningStart is { } reasoningStart) responseSpan.EventAt("reasoning_start", reasoningStart);
            if (observer.ReasoningEnd is { } reasoningEnd) responseSpan.EventAt("reasoning_end", reasoningEnd);
            if (observer.TextStart is { } textStart) responseSpan.EventAt("text_start", textStart);
            if (observer.TextEnd is { } textEnd) responseSpan.EventAt("text_end", textEnd);
            foreach (var call in observer.ToolStarts) responseSpan.EventAt("tool_call", call.At, call.Attributes());
            if (observer.Reply is { Length: > 0 } reply)
                responseSpan.Set("astra.response.text", observer.TextChars > reply.Length ? reply + "…" : reply.ToString());
            if (observer.Error is { } error) responseSpan.Error(error.Message);
            else if (record.Status == RequestStatus.Success) responseSpan.Ok();
            responseSpan.End();
        }
        // The phases stay on the record (never stored): the live feed's last event keeps them until the row is written.
        record.LiveStage = null;
        var root = trace.Root;
        root.Set("gen_ai.operation.name", operation).Set("gen_ai.request.model", record.RequestedModel)
            .Set("gen_ai.response.model", record.ResponseModel).Set("gen_ai.usage.input_tokens", record.TotalInputTokens)
            .Set("gen_ai.usage.output_tokens", record.TotalOutputTokens).Set("astra.client.kind", record.ClientKind)
            .Set("astra.provider.id", record.ProviderId).Set("http.response.status_code", record.HttpStatus)
            .Set("astra.status", record.Status);
        if (record.Status == RequestStatus.Success) root.Ok();
        else root.Error(record.ErrorMessage is { Length: > 0 } message ? message : record.Status);
        // A request refused before its body was read still gets a trace: the agent's, else one of its own.
        record.TraceId ??= inboundTraceId ?? ActivityTraceId.CreateRandom().ToHexString();
        record.Spans = trace.Build(record.Id);
        if (link is not null) linker.Complete(link, observer.ToolCallIds);
    }

    /// <summary>A <c>tool_result</c> event's attributes: the tool, its error mark (when the protocol has one) and its size.</summary>
    private static KeyValuePair<string, object>[] ToolResultAttributes(ToolResultInfo result)
    {
        var attributes = new List<KeyValuePair<string, object>>(3);
        if (result.Name is { } name) attributes.Add(new("name", name));
        if (result.Error is { } error) attributes.Add(new("error", error));
        attributes.Add(new("chars", result.Chars));
        return [.. attributes];
    }

    private static string FinishReasonId(FinishReason reason) => reason switch
    {
        FinishReason.Stop => "stop",
        FinishReason.Length => "length",
        FinishReason.ToolCalls => "tool_calls",
        FinishReason.ContentFilter => "content_filter",
        FinishReason.Error => "error",
        _ => "other",
    };

    // ------------------------------------------------------------------ helpers

    private async Task WriteErrorAsync(HttpContext ctx, ApiProtocol inbound, IResponseEncoder? encoder, int status, string type, string message)
    {
        try
        {
            if (ctx.Response.HasStarted)
            {
                // Mid-stream: an error event in the client's protocol, when we are the ones encoding the stream.
                if (encoder is null) return;
                var text = string.Concat(encoder.OnEvent(new ErrorEvent(status, type, message)).Select(SseWriter.Format));
                if (text.Length > 0) await ctx.Response.WriteAsync(text, CancellationToken.None);
                return;
            }
            var body = codecs.Get(inbound)?.EncodeError(status, type, message) ?? GenericError(type, message);
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(body.ToJsonString(GatewayJson.Options), CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The client is gone.
        }
    }

    private static JsonObject GenericError(string type, string message) =>
        new() { ["error"] = new JsonObject { ["type"] = type, ["message"] = message } };

    // Only plugin sync creates plugin providers, so a host without the plugin runtime never routes to one.
    private static InvalidOperationException NoPluginProviders() => new("This host runs no plugin providers.");

    private static JsonObject ParseObject(string text)
    {
        try
        {
            return JsonNode.Parse(text) as JsonObject ?? throw new ProtocolException("请求体必须是 JSON 对象。");
        }
        catch (JsonException e)
        {
            throw new ProtocolException($"请求体不是有效的 JSON：{e.Message}");
        }
    }

    /// <summary>
    /// Reads the upstream body with an idle timeout per read. One token source serves the whole body: it is
    /// re-armed before each read (a timer that fired while the answer was being written to the client is not a
    /// timeout of the next read — that read gets a fresh source), instead of a linked source and timer per chunk.
    /// </summary>
    private sealed class IdleTimeoutReader(Stream stream, int idleTimeoutSec, CancellationToken ct, ResponseObserver? observer = null) : IDisposable
    {
        private readonly TimeSpan _timeout = TimeSpan.FromSeconds(Math.Max(5, idleTimeoutSec));
        private CancellationTokenSource _idle = CancellationTokenSource.CreateLinkedTokenSource(ct);

        public async ValueTask<int> ReadAsync(Memory<byte> buffer)
        {
            if (!_idle.TryReset())
            {
                _idle.Dispose();
                _idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
            }
            _idle.CancelAfter(_timeout);
            try
            {
                var read = await stream.ReadAsync(buffer, _idle.Token);
                if (read > 0) observer?.OnRead();
                return read;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new UpstreamIdleTimeoutException($"上游超过 {idleTimeoutSec} 秒没有返回数据（流空闲超时，可在设置中调整）。");
            }
            catch (Exception e) when (e is IOException or HttpRequestException && !ct.IsCancellationRequested)
            {
                throw new UpstreamStreamBrokenException($"上游连接在响应途中中断：{UpstreamFailure.Describe(e)}", e);
            }
        }

        public void Dispose() => _idle.Dispose();
    }

    private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, int limit, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while (memory.Length < limit && (read = await stream.ReadAsync(buffer, ct)) > 0) memory.Write(buffer, 0, read);
        return Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)Math.Min(memory.Length, limit));
    }

    /// <summary>The usage-only chunk produced by our injected stream_options.include_usage (choices empty, usage set).</summary>
    internal static bool IsChatUsageOnlyChunk(string data)
    {
        if (!data.Contains("\"usage\"", StringComparison.Ordinal)) return false;
        try
        {
            return JsonNode.Parse(data) is JsonObject o && o["usage"] is JsonObject && o["choices"] is JsonArray { Count: 0 };
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? FirstHeader(HttpResponseMessage response, params string[] names)
    {
        foreach (var name in names)
        {
            if (response.Headers.TryGetValues(name, out var values) && values.FirstOrDefault() is { Length: > 0 } v) return Truncate(v, 200);
        }
        return null;
    }

    /// <summary>Log-only: the estimate must never fail a request.</summary>
    private static ContextShares? EstimateContext(ApiProtocol inbound, JsonObject body)
    {
        try { return ContextEstimator.Estimate(inbound, body); }
        catch (Exception) { return null; }
    }

    private static string? Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    private static string? StripModels(string? model) =>
        string.IsNullOrEmpty(model) ? null : model.StartsWith("models/", StringComparison.Ordinal) ? model[7..] : model;

    /// <summary>
    /// The caller's address for the request log, when it isn't this machine: tunnel visitors arrive with Cloudflare's
    /// address already adopted by the security middleware; one it could not tell (no Cf-Connecting-IP) is left out.
    /// </summary>
    private static string? ClientIp(HttpContext ctx)
    {
        if (ctx.Connection.RemoteIpAddress is not { } raw) return null;
        var ip = raw.IsIPv4MappedToIPv6 ? raw.MapToIPv4() : raw;
        return System.Net.IPAddress.IsLoopback(ip) || ip.Equals(System.Net.IPAddress.None) ? null : ip.ToString();
    }

    private static string Truncate(string? text, int max) =>
        string.IsNullOrEmpty(text) ? "" : text.Length <= max ? text : text[..max];

    /// <summary>Tracks the IR events of one response: first-token time, usage, finish reason, errors.</summary>
    private sealed class ResponseObserver
    {
        public long? TtftMs { get; private set; }

        /// <summary>When the last output event of a stream arrived (the same events that set <see cref="TtftMs"/>).</summary>
        public long? LastOutputMs { get; private set; }
        public NormalizedUsage? Usage { get; private set; }
        public JsonObject? RawUsage { get; private set; }
        public FinishReason? Finish { get; private set; }
        public string? RawFinish { get; private set; }
        public ErrorEvent? Error { get; private set; }

        /// <summary>
        /// The end of the answer (its <see cref="Finish"/> or <see cref="Error"/>) has been written to the client. A client
        /// that leaves after this — on its <c>[DONE]</c> / <c>response.completed</c>, while the upstream still holds its
        /// connection open (the ChatGPT backend does) — has its whole answer: that is not a cancellation.
        /// </summary>
        public bool Delivered { get; private set; }

        /// <summary>Called after everything observed so far has been written to the client.</summary>
        public void Written()
        {
            if (Finish is not null || Error is not null) Delivered = true;
        }

        /// <summary>Ids of the tool calls the response asked for (linking the agent's next call, .plan/observability.md §3.2).</summary>
        public List<string> ToolCallIds { get; } = [];

        /// <summary>Last Copilot Chat <c>reasoning_opaque</c> observed in this response (restored on later tool turns).</summary>
        public string? ChatReasoningOpaque { get; private set; }

        /// <summary>Names of those tool calls (what the agent will run next), for the session view.</summary>
        public List<string> ToolNames { get; } = [];

        /// <summary>
        /// When the model thought, wrote and started each tool call (<see cref="Stopwatch.GetTimestamp"/> values; streams
        /// only — a whole body has no moments to tell apart), and how much it thought and wrote (.plan/observability.md §5).
        /// </summary>
        public long? ReasoningStart { get; private set; }
        public long? ReasoningEnd { get; private set; }
        public long? TextStart { get; private set; }
        public long? TextEnd { get; private set; }
        public List<ObservedToolCall> ToolStarts { get; } = [];
        public long ReasoningChars { get; private set; }
        public long TextChars { get; private set; }

        /// <summary>Keep each tool call's arguments and the start of the reply (<see cref="AppSettings.TraceContent"/>).</summary>
        public bool CaptureContent { get; init; }

        /// <summary>The start of the reply's text, at most <see cref="MaxReplyChars"/>; null unless <see cref="CaptureContent"/>.</summary>
        public StringBuilder? Reply { get; private set; }

        /// <summary>Most of one tool call's arguments kept in the trace.</summary>
        public const int MaxArgumentChars = 4096;

        /// <summary>Most of the reply's text kept in the trace.</summary>
        public const int MaxReplyChars = 300;

        private readonly Dictionary<int, ObservedToolCall> _toolByIndex = [];

        /// <summary>Called when what the model produces changes: <c>thinking</c>, <c>writing</c>, <c>tool:&lt;name&gt;</c>.</summary>
        public Action<string>? StageChanged { get; init; }

        private string? _stage;

        private void Stage(string stage)
        {
            if (stage == _stage) return;
            _stage = stage;
            StageChanged?.Invoke(stage);
        }

        /// <summary>IR events observed, upstream body reads, and the longest pause between two reads.</summary>
        public int Events { get; private set; }
        public int Reads { get; private set; }
        public long MaxGapMs { get; private set; }

        private long _lastRead;

        public void OnRead()
        {
            var now = Stopwatch.GetTimestamp();
            if (_lastRead != 0 && (long)Stopwatch.GetElapsedTime(_lastRead, now).TotalMilliseconds is var gap && gap > MaxGapMs) MaxGapMs = gap;
            _lastRead = now;
            Reads++;
        }

        /// <summary>Called once, with the TTFT, when the first token arrives.</summary>
        public Action<long>? FirstToken { get; init; }

        /// <summary>
        /// Folds one observed event. <paramref name="wholeBody"/> marks events decoded from a complete response
        /// body (no stream): there is no first-token moment to measure there, so the TTFT — and with it
        /// GenerationMs / OutputTps — stays unset instead of being guessed from the decode time.
        /// </summary>
        public void Observe(UnifiedStreamEvent e, long elapsedMs, bool wholeBody = false)
        {
            Events++;
            var sawOutput = e switch
            {
                MessageStartEvent or BlockStopEvent => false,
                BlockStartEvent block => ObserveBlockStart(block, wholeBody),
                TextDeltaEvent text => ObserveTextDelta(text, wholeBody),
                ReasoningDeltaEvent reasoning => ObserveReasoningDelta(reasoning, wholeBody),
                ToolArgsDeltaEvent args => ObserveToolArgsDelta(args),
                OutputActivityEvent => true,
                UsageEvent u => ObserveUsage(u),
                MessageStopEvent m => ObserveMessageStop(m),
                ErrorEvent err => ObserveError(err),
            };
            if (sawOutput && !wholeBody)
            {
                if (TtftMs is null)
                {
                    TtftMs = elapsedMs;
                    FirstToken?.Invoke(elapsedMs);
                }
                LastOutputMs = elapsedMs;
            }
        }

        private bool ObserveBlockStart(BlockStartEvent block, bool wholeBody)
        {
            if (block.Kind != BlockKind.ToolCall) return false;
            if (block.ToolCallId is { Length: > 0 } toolCallId) ToolCallIds.Add(toolCallId);
            if (block.ToolName is { Length: > 0 } toolName && ToolNames.Count < 32) ToolNames.Add(toolName);
            // A whole body's calls are kept too (their arguments matter as much); its moment is when it was read.
            if ((!wholeBody || CaptureContent) && ToolStarts.Count < 32)
            {
                var call = new ObservedToolCall(Stopwatch.GetTimestamp(), block.ToolName ?? "", block.ToolCallId, CaptureContent ? new StringBuilder() : null);
                ToolStarts.Add(call);
                _toolByIndex[block.Index] = call;
            }
            if (!wholeBody) Stage("tool:" + (block.ToolName ?? ""));
            return true;
        }

        private bool ObserveTextDelta(TextDeltaEvent text, bool wholeBody)
        {
            if (text.Text.Length == 0) return false;
            TextChars += text.Text.Length;
            if (CaptureContent && (Reply?.Length ?? 0) < MaxReplyChars)
            {
                Reply ??= new StringBuilder();
                Reply.Append(text.Text.AsSpan(0, Math.Min(text.Text.Length, MaxReplyChars - Reply.Length)));
            }
            if (!wholeBody)
            {
                var now = Stopwatch.GetTimestamp();
                TextStart ??= now;
                TextEnd = now;
                Stage("writing");
            }
            return true;
        }

        private bool ObserveReasoningDelta(ReasoningDeltaEvent reasoning, bool wholeBody)
        {
            if (reasoning.Origin == ApiProtocol.OpenAIChat && reasoning.EncryptedContent is { Length: > 0 } opaque)
                ChatReasoningOpaque = opaque;
            if (reasoning.Text is not { Length: > 0 } && reasoning.EncryptedContent is not { Length: > 0 }) return false;
            ReasoningChars += reasoning.Text?.Length ?? 0;
            if (!wholeBody)
            {
                var now = Stopwatch.GetTimestamp();
                ReasoningStart ??= now;
                ReasoningEnd = now;
                Stage("thinking");
            }
            return true;
        }

        private bool ObserveToolArgsDelta(ToolArgsDeltaEvent args)
        {
            if (CaptureContent && _toolByIndex.TryGetValue(args.Index, out var argsOf))
                argsOf.Append(args.JsonFragment);
            return true;
        }

        private bool ObserveUsage(UsageEvent u)
        {
            Usage = u.Usage;
            RawUsage = u.Raw;
            return false;
        }

        private bool ObserveMessageStop(MessageStopEvent m)
        {
            Finish = m.Reason;
            RawFinish = m.RawReason;
            return false;
        }

        private bool ObserveError(ErrorEvent err)
        {
            Error = err;
            return false;
        }
    }

    /// <summary>
    /// A tool call the response made: when it started, its name and id, and — while content is kept — its arguments
    /// (at most <see cref="ResponseObserver.MaxArgumentChars"/>).
    /// </summary>
    private sealed class ObservedToolCall(long at, string name, string? id, StringBuilder? arguments)
    {
        public long At { get; } = at;
        private bool _cut;

        public void Append(string fragment)
        {
            if (arguments is null || _cut) return;
            var room = ResponseObserver.MaxArgumentChars - arguments.Length;
            if (fragment.Length > room)
            {
                arguments.Append(fragment.AsSpan(0, Math.Max(0, room)));
                _cut = true;
            }
            else arguments.Append(fragment);
        }

        /// <summary>The <c>tool_call</c> event's attributes.</summary>
        public KeyValuePair<string, object>[] Attributes()
        {
            List<KeyValuePair<string, object>> attributes = [with(capacity: 3), new("name", name)];
            if (id is { Length: > 0 }) attributes.Add(new("id", id));
            if (arguments is { Length: > 0 }) attributes.Add(new("arguments", _cut ? arguments + "…" : arguments.ToString()));
            return [.. attributes];
        }
    }

    /// <summary>Debug body capture (plan §6.5): four bodies per request, written after it finishes.</summary>
    private sealed class BodyCapture
    {
        private readonly Dictionary<string, object> _parts = new();

        public void Set(string part, string body) => _parts[part] = body;

        /// <summary>Bytes are copied (at most what is written): the source is a pooled buffer.</summary>
        public void Set(string part, ReadOnlySpan<byte> body)
        {
            var prefix = body[..Math.Min(body.Length, BodyStore.MaxBytes)];
            // Middleware, privacy and retries may have changed the upstream request.
            _parts[part] = part == BodyStore.UpstreamRequest && _parts.GetValueOrDefault(BodyStore.ClientRequest) is byte[] original
                && prefix.SequenceEqual(original) ? original : prefix.ToArray();
        }

        public void SetPassthroughResponse(ReadOnlySpan<byte> body)
        {
            Set(BodyStore.UpstreamResponse, body);
            _parts[BodyStore.ClientResponse] = _parts[BodyStore.UpstreamResponse];
        }

        /// <summary>A capped capture buffer is kept as it is (no copy): nothing writes to it after this.</summary>
        public void Set(string part, MemoryStream body) => _parts[part] = new ReadOnlyMemory<byte>(body.GetBuffer(), 0, (int)body.Length);

        /// <summary>Kept as a builder: BodyStore writes its chunks without making one string of them.</summary>
        public void Set(string part, StringBuilder body) => _parts[part] = body;

        public async Task WriteAsync(BodyStore store, string bodyRef)
        {
            foreach (var (part, body) in _parts)
            {
                try
                {
                    await (body switch
                    {
                        byte[] bytes => store.WriteAsync(bodyRef, part, bytes),
                        ReadOnlyMemory<byte> memory => store.WriteAsync(bodyRef, part, memory),
                        StringBuilder builder => store.WriteAsync(bodyRef, part, builder),
                        _ => store.WriteAsync(bodyRef, part, (string)body),
                    });
                }
                catch (IOException)
                {
                    // Debug capture is best effort.
                }
            }
        }
    }
}

/// <summary>The upstream stopped sending data for longer than the configured idle timeout.</summary>
public sealed class UpstreamIdleTimeoutException(string message) : Exception(message);

/// <summary>The upstream connection broke or ended mid-response while the client was still connected (issue #59).</summary>
public sealed class UpstreamStreamBrokenException(string message, Exception inner) : Exception(message, inner);
