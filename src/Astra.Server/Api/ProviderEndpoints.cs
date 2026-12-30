using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Core;
using Astra.Core.Clients;
using Astra.Core.Models;
using Astra.Core.Tokens;
using Astra.Data;
using Astra.Gateway.Pipeline;
using Astra.Gateway.Protocol;
using Astra.Providers.Quota;
using Astra.Providers.Templates;

namespace Astra.Server.Api;







public static class ProviderEndpoints
{
    public static void MapProviderEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/provider-templates", (ProviderTemplateCatalog catalog) => Results.Ok(catalog.All.ToList()));
        app.MapGet("/api/price-keys", async (ProviderTemplateCatalog catalog, AstraDatabase db, CancellationToken ct) =>
        {
            var keys = new Dictionary<string, PriceKeyInfo>(StringComparer.Ordinal);
            foreach (var t in catalog.All)
            {
                Add(t.PriceKey ?? t.Id, t.Name, t.Id);
                foreach (var v in t.Variants ?? []) if (v.PriceKey is { } key) Add(key, $"{t.Name} · {v.Name}", t.Id);
            }
            foreach (var key in await db.Models.ListPriceKeysAsync(ct))
                if (!keys.ContainsKey(key)) keys[key] = new PriceKeyInfo(key, key, []);
            return Results.Ok(keys.Values.OrderBy(k => k.Label).ToList());

            void Add(string key, string label, string templateId)
            {
                if (keys.TryGetValue(key, out var old))
                { if (!old.TemplateIds.Contains(templateId)) old.TemplateIds.Add(templateId); }
                else keys[key] = new PriceKeyInfo(key, label, [templateId]);
            }
        });

        var group = app.MapGroup("/api/providers").AddEndpointFilter<AdminApiErrorFilter>()
            .AddEndpointFilter(new ProviderWriteFilter());
        group.MapGet("", async (AstraDatabase db, ProviderTemplateCatalog catalog, ISecretProtector secrets, ProviderQuotaManager quota, CancellationToken ct) =>
        {
            var result = new List<ProviderDto>();
            foreach (var p in await db.Providers.ListAsync(ct)) result.Add(await ToDtoAsync(p, db, catalog, secrets, quota, ct));
            return Results.Ok(result);
        });
        group.MapGet("/{id}", async (string id, AstraDatabase db, ProviderTemplateCatalog catalog, ISecretProtector secrets, ProviderQuotaManager quota, CancellationToken ct) =>
            Results.Ok(await ToDtoAsync(await RequireAsync(db, id, ct), db, catalog, secrets, quota, ct)));
        group.MapGet("/{id}/usage", async (string id, AstraDatabase db, SettingsService settings, CancellationToken ct) =>
        {
            await RequireAsync(db, id, ct);
            var zone = UsagePeriods.Zone(settings.Current.UsageTimeZone);
            var day = UsagePeriods.LocalDay(DateTimeOffset.UtcNow, zone);
            var usage = await db.Requests.ProviderAccountUsageAsync(id,
                UsagePeriods.StartOf(day, zone), UsagePeriods.StartOf(day.AddDays(1), zone), ct);
            return Results.Ok(new ProviderUsageDto(UsagePeriods.DayKey(day), zone.Id, usage.Select(u =>
                new ProviderAccountUsageDto(u.AccountId.Length == 0 ? null : u.AccountId,
                    new(u.TotalRequests, u.TotalInputTokens, u.TotalOutputTokens, u.TotalCostNanoUsd),
                    new(u.TodayRequests, u.TodayInputTokens, u.TodayOutputTokens, u.TodayCostNanoUsd))).ToList()));
        });
        group.MapProviderKeyEndpoints();
        group.MapImportEndpoints();
        group.MapBackupEndpoints();

        group.MapPost("", async (JsonObject body, AstraDatabase db, ProviderTemplateCatalog catalog, ISecretProtector secrets,
            ProviderQuotaManager quota, CancellationToken ct) =>
        {
            var templateId = String(body, "templateId");
            var variantId = String(body, "variantId");
            if (templateId is null && variantId is not null) throw new AdminApiException(400, "variantId requires a template");
            var template = templateId is null ? null : catalog.Get(templateId)?.WithVariant(variantId)
                ?? throw new AdminApiException(404, "Provider template not found");
            // 订阅类模版是单实例（plan §5.4）：多个账号登录到同一个提供商内部，而不是建多个提供商。
            if (template is { Category: "subscription" })
            {
                var existing = (await db.Providers.ListAsync(ct)).FirstOrDefault(p => p.TemplateId == template.Id);
                if (existing is not null)
                    throw new AdminApiException(409, "订阅类模版只能创建一个提供商，请在已有提供商内添加登录账号",
                        new { existingProviderId = existing.Id, existingProviderName = existing.Name });
            }
            var provider = new Provider
            {
                Id = Ulid.NewUlid(), TemplateId = template?.Id, TemplateVersion = template?.Version,
                TemplateSnapshotJson = template is null ? null : Snapshot(template, variantId),
                Name = String(body, "name") ?? template?.Name ?? "Custom provider", Icon = template?.Icon,
                Category = template?.Category ?? "custom", Endpoints = template?.Endpoints ?? [],
                PreferredUpstreamProtocols = template?.PreferredUpstreamProtocols ?? [],
                AuthScheme = String(body, "authScheme") ?? template?.Auth.Scheme ?? AuthSchemes.Bearer,
                PriceKey = body["priceKey"] is null ? template?.PriceKey ?? template?.Id : Read<string>(body["priceKey"]).Trim(),
                PriceMultiplier = template?.DefaultPriceMultiplier ?? 1m, AdapterId = template?.Adapter,
                ExtraHeaders = template?.DefaultHeaders ?? [], Settings = template?.Settings ?? new JsonObject(), Website = template?.Website,
                SortOrder = (await db.Providers.ListAsync(ct)).Select(p => p.SortOrder).DefaultIfEmpty(-1).Max() + 1,
            };
            // The wizard's "more options" (issue #8): anything set here replaces the template's default, as a later PATCH would.
            if (body["endpoints"] is not null) provider.Endpoints = Read<List<ProviderEndpoint>>(body["endpoints"]!);
            if (body["preferredUpstreamProtocols"] is not null) provider.PreferredUpstreamProtocols = Read<List<ApiProtocol>>(body["preferredUpstreamProtocols"]!);
            if (body["extraHeaders"] is not null) provider.ExtraHeaders = Read<Dictionary<string, string>>(body["extraHeaders"]!);
            if (body["priceMultiplier"] is not null) provider.PriceMultiplier = Read<decimal>(body["priceMultiplier"]!);
            // The cloud templates' non-secret half (Vertex's project and location, an AWS region override); the template's other settings stay.
            if (body["settings"] is JsonObject given) CloudSecrets.MergeCreateSettings(provider, given);
            provider.HttpProxy = String(body, "httpProxy");
            provider.Notes = String(body, "notes");
            Validate(provider);
            if (provider.PreferredUpstreamProtocols.Count == 0) provider.PreferredUpstreamProtocols = provider.Endpoints.Select(e => e.Protocol).Distinct().ToList();
            var key = String(body, "apiKey");
            if (key is not null) key = CloudSecrets.Normalize(provider.AuthScheme, key, provider);
            if (key?.Any(char.IsControl) == true) throw new AdminApiException(400, "apiKey must not contain control characters");
            if (template is { RequiresApiKey: true } && provider.AuthScheme is not AuthSchemes.None and not AuthSchemes.OAuthSubscription && key is null)
                throw new AdminApiException(400, "API key is required");
            provider.ApiKeyEnc = key is null ? null : secrets.Protect(key);
            var modelIds = body["models"] is null ? template?.Models ?? [] : Read<List<string>>(body["models"]!);
            ValidateModelIds(modelIds);
            var initialModels = await PlanModelsAsync(db, provider, modelIds, ct);
            await db.Providers.InsertWithModelsAsync(provider, initialModels, ct);
            return Results.Ok(await ToDtoAsync(provider, db, catalog, secrets, quota, ct));
        });

        group.MapPatch("/{id}", async (string id, JsonObject body, AstraDatabase db, ProviderTemplateCatalog catalog,
            ISecretProtector secrets, ProviderQuotaManager quota, CancellationToken ct) =>
        {
            var p = await RequireAsync(db, id, ct);
            var (plugin, storedEndpoints) = (p.AuthScheme == AuthSchemes.Plugin, p.Endpoints);
            if (body.ContainsKey("name")) p.Name = String(body, "name") ?? "";
            if (body.ContainsKey("endpoints")) p.Endpoints = Read<List<ProviderEndpoint>>(body["endpoints"]);
            if (body.ContainsKey("preferredUpstreamProtocols")) p.PreferredUpstreamProtocols = Read<List<ApiProtocol>>(body["preferredUpstreamProtocols"]);
            if (body.ContainsKey("authScheme")) p.AuthScheme = String(body, "authScheme") ?? "";
            if (body.ContainsKey("extraHeaders")) p.ExtraHeaders = Read<Dictionary<string, string>>(body["extraHeaders"]);
            if (body.ContainsKey("httpProxy")) p.HttpProxy = String(body, "httpProxy");
            if (body.ContainsKey("priceMultiplier")) p.PriceMultiplier = Read<decimal>(body["priceMultiplier"]);
            if (body.ContainsKey("priceKey")) p.PriceKey = body["priceKey"] is null ? null : Read<string>(body["priceKey"]).Trim();
            if (body.ContainsKey("settings"))
            {
                // settings.quota holds encrypted secrets and has its own endpoint: a settings write never replaces it.
                // Neither does it replace settings.model_map, which is validated by PUT /{id}/model-map.
                var settings = Read<JsonObject>(body["settings"]);
                settings.Remove(QuotaConfig.SettingsKey);
                if (p.Settings[QuotaConfig.SettingsKey] is { } stored) settings[QuotaConfig.SettingsKey] = stored.DeepClone();
                settings.Remove(Provider.ModelMapKey);
                if (p.Settings[Provider.ModelMapKey] is { } mapped) settings[Provider.ModelMapKey] = mapped.DeepClone();
                // Whether the provider holds a key list is the key endpoints' to say, not a settings write's.
                settings.Remove(Provider.KeyPoolKey);
                if (p.Settings[Provider.KeyPoolKey] is { } pooled) settings[Provider.KeyPoolKey] = pooled.DeepClone();
                p.Settings = settings;
            }
            if (body.ContainsKey("enabled")) p.Enabled = Read<bool>(body["enabled"]);
            if (body.ContainsKey("notes")) p.Notes = String(body, "notes");
            // PluginProviderSync owns a plugin provider's plugin:// endpoints and auth scheme; edits keep them as they are.
            if (plugin && (p.AuthScheme != AuthSchemes.Plugin || !Same(p.Endpoints, storedEndpoints)))
                throw new AdminApiException(400, "A plugin provider's endpoints and authentication are managed by its plugin");
            Validate(p, plugin);
            if (p.KeyPool && !AuthSchemes.IsStaticKey(p.AuthScheme))
                throw new AdminApiException(400, "A provider with a key list authenticates with its API keys; remove the keys first");
            if (body.ContainsKey("apiKey"))
            {
                if (body["apiKey"] is null) throw new AdminApiException(400, "apiKey must be a string (empty clears it)");
                if (p.KeyPool) throw new AdminApiException(409, "This provider holds several API keys; change them in its key list");
                var key = Read<string>(body["apiKey"]).Trim();
                if (key.Length > 0) key = CloudSecrets.Normalize(p.AuthScheme, key, p);
                if (key.Any(char.IsControl)) throw new AdminApiException(400, "apiKey must not contain control characters");
                p.ApiKeyEnc = key.Length == 0 ? null : secrets.Protect(key);
            }
            await db.Providers.UpdateAsync(p, ct);
            return Results.Ok(await ToDtoAsync(p, db, catalog, secrets, quota, ct));
        });

        // Clients using the provider are unbound first (one left with none is disabled, ClientService.UnbindProviderAsync);
        // the delete still checks the bindings itself, so a client bound in between refuses it instead of being cascaded away.
        group.MapDelete("/{id}", async (string id, AstraDatabase db, ClientService clients, CancellationToken ct) =>
        {
            await RequireAsync(db, id, ct);
            await clients.UnbindProviderAsync(id, ct);
            if (!await db.Providers.DeleteIfUnboundAsync(id, ct))
            {
                var bound = (await db.Clients.ListBindingsByProviderAsync(id, ct)).Select(b => b.ClientKind).Distinct().ToList();
                throw new AdminApiException(409, "Provider is bound to clients", new BoundClientsDetailsDto(bound));
            }
            return Results.NoContent();
        });
        group.MapPost("/{id}/duplicate", async (string id, AstraDatabase db, ProviderTemplateCatalog catalog, ISecretProtector secrets, ProviderQuotaManager quota, CancellationToken ct) =>
        {
            var p = await RequireAsync(db, id, ct);
            // 复制等于第二个实例：订阅类提供商只允许一个，账号在原提供商内添加。
            if (catalog.Get(p.TemplateId ?? "") is { Category: "subscription" })
                throw new AdminApiException(409, "订阅类提供商不支持复制，请在提供商内添加登录账号");
            var oldModels = await db.Providers.ListModelsAsync(id, ct);
            p.Id = Ulid.NewUlid(); p.Name += " (copy)"; p.CreatedAt = p.UpdatedAt = DateTimeOffset.UtcNow;
            p.SortOrder = (await db.Providers.ListAsync(ct)).Select(x => x.SortOrder).DefaultIfEmpty(-1).Max() + 1;
            foreach (var m in oldModels) { m.Id = 0; m.ProviderId = p.Id; }
            await db.Providers.InsertWithModelsAsync(p, oldModels, ct);
            if (p.KeyPool) await ProviderKeys.CopyAsync(db, id, p.Id, ct);
            return Results.Ok(await ToDtoAsync(p, db, catalog, secrets, quota, ct));
        });
        group.MapPut("/order", async (JsonObject body, AstraDatabase db, CancellationToken ct) =>
        {
            var ids = Read<List<string>>(body["ids"]);
            var providers = await db.Providers.ListAsync(ct);
            if (ids.Count != providers.Count || ids.Distinct().Count() != ids.Count || ids.Any(id => providers.All(p => p.Id != id)))
                throw new AdminApiException(400, "ids must contain each provider exactly once");
            await db.Providers.ReorderAsync(ids, ct);
            return Results.NoContent();
        });

        // Batch operations (issue #46): enable / disable or delete several providers in one serialized call.
        group.MapPost("/batch/enabled", async (ProviderBatchEnabledInput input, AstraDatabase db, ClientService clients, CancellationToken ct) =>
        {
            var targets = await RequireBatchAsync(db, input.Ids, ct);
            var changed = new List<string>();
            foreach (var p in targets)
            {
                if (p.Enabled == input.Enabled) continue;
                p.Enabled = input.Enabled;
                await db.Providers.UpdateAsync(p, ct);
                changed.Add(p.Id);
            }
            foreach (var id in changed) await clients.SyncModelListsAsync(id, ct);
            return Results.Ok(new ProviderBatchResultDto(changed.Count));
        });
        group.MapPost("/batch/delete", async (ProviderBatchDeleteInput input, AstraDatabase db, ClientService clients, CancellationToken ct) =>
        {
            var targets = await RequireBatchAsync(db, input.Ids, ct);
            foreach (var p in targets)
            {
                await clients.UnbindProviderAsync(p.Id, ct);
                if (!await db.Providers.DeleteIfUnboundAsync(p.Id, ct))
                {
                    var bound = (await db.Clients.ListBindingsByProviderAsync(p.Id, ct)).Select(b => b.ClientKind).Distinct().ToList();
                    throw new AdminApiException(409, "Provider is bound to clients", new BoundClientsDetailsDto(bound));
                }
            }
            return Results.Ok(new ProviderBatchResultDto(targets.Count));
        });

        group.MapGet("/{id}/models", async (string id, AstraDatabase db, EffectiveModelResolver resolver, CancellationToken ct) =>
        {
            var p = await RequireAsync(db, id, ct);
            var result = new List<ProviderModelDto>();
            foreach (var m in await db.Providers.ListModelsAsync(id, ct)) result.Add(await ToModelDtoAsync(p, m, resolver, ct));
            return Results.Ok(result);
        });
        group.MapPost("/{id}/models", async (string id, JsonObject body, AstraDatabase db, EffectiveModelResolver resolver,
            ProviderProbe probe, CancellationToken ct) =>
        {
            var p = await RequireAsync(db, id, ct);
            var ids = Read<List<string>>(body["modelIds"]);
            ValidateModelIds(ids);
            var added = await PlanModelsAsync(db, p, ids, ct);
            // 手动加模型时也带上上游的 per-model 协议约束（Copilot 的 Claude 只支持 Messages）——
            // 否则从"从上游获取"加进来的模型会和自动同步进来的行为不一致。只对**声明了模型清单端点**
            // 的提供商做这次上游查询（否则加模型会凭空多打一次网络请求）。
            if (DeclaresModelList(p))
            {
                try
                {
                    var remote = await probe.ModelsAsync(id, ct);
                    var constraints = remote.Where(m => m.UpstreamProtocols is { Count: > 0 })
                        .ToDictionary(m => m.Id, m => m.UpstreamProtocols!, StringComparer.Ordinal);
                    foreach (var model in added)
                        if (constraints.TryGetValue(model.ModelId, out var protocols)) model.UpstreamProtocols = [.. protocols];
                }
                catch (Exception e) when (e is AdminApiException or HttpRequestException or IOException or Astra.Providers.Subscription.SubscriptionAuthException)
                {
                    // 上游列表拿不到就不带约束（行为退回改造前）。
                }
            }
            await db.Providers.InsertModelsAsync(added, ct);
            var result = new List<ProviderModelDto>();
            foreach (var m in added) result.Add(await ToModelDtoAsync(p, m, resolver, ct));
            return Results.Ok(result);
        });
        group.MapPatch("/{id}/models/{pmId:long}", async (string id, long pmId, JsonObject body, AstraDatabase db,
            EffectiveModelResolver resolver, CancellationToken ct) =>
        {
            var p = await RequireAsync(db, id, ct);
            var m = await db.Providers.GetModelByIdAsync(pmId, ct);
            if (m is null || m.ProviderId != id) throw new AdminApiException(404, "Provider model not found");
            if (body.ContainsKey("systemModelId"))
            {
                m.SystemModelId = String(body, "systemModelId");
                if (m.SystemModelId is { } linked && await db.Models.GetAsync(linked, ct) is null)
                    throw new AdminApiException(400, "Linked system model not found");
            }
            if (body.ContainsKey("enabled")) m.Enabled = Read<bool>(body["enabled"]);
            if (body.ContainsKey("overrides"))
            {
                if (body["overrides"] is not JsonObject o) throw new AdminApiException(400, "overrides must be an object");
                if (o.ContainsKey("displayName")) m.Overrides.DisplayName = String(o, "displayName");
                if (o.ContainsKey("contextWindow")) m.Overrides.ContextWindow = NullableLong(o["contextWindow"]);
                if (o.ContainsKey("maxOutputTokens")) m.Overrides.MaxOutputTokens = NullableLong(o["maxOutputTokens"]);
                if (o.ContainsKey("capabilities")) m.Overrides.Capabilities = o["capabilities"] is null ? null : Read<ModelCapabilities>(o["capabilities"]);
                if (o.ContainsKey("pricing"))
                {
                    if (o["pricing"] is null) m.Overrides.Pricing = null;
                    else if (ModelEndpoints.ParsePricing(o["pricing"], out var price) is { } error) throw new AdminApiException(400, error);
                    else m.Overrides.Pricing = price;
                }
            }
            await db.Providers.UpdateModelAsync(m, ct);
            return Results.Ok(await ToModelDtoAsync(p, m, resolver, ct));
        });
        group.MapDelete("/{id}/models/{pmId:long}", async (string id, long pmId, AstraDatabase db, CancellationToken ct) =>
        {
            var m = await db.Providers.GetModelByIdAsync(pmId, ct);
            if (m is null || m.ProviderId != id) throw new AdminApiException(404, "Provider model not found");
            await db.Providers.DeleteModelAsync(pmId, ct);
            return Results.NoContent();
        });
        // Several models at once ({ ids: [provider model row ids] }): one transaction, so the bound clients' model lists
        // are re-synced once rather than per model. Every id must belong to this provider.
        group.MapPost("/{id}/models/delete", async (string id, JsonObject body, AstraDatabase db, CancellationToken ct) =>
        {
            await RequireAsync(db, id, ct);
            if (body["ids"] is not JsonArray input || input.Count == 0) throw new AdminApiException(400, "ids must be a non-empty array of provider model ids");
            if (input.Count > 5000) throw new AdminApiException(400, "Too many models in one request");
            var ids = new List<long>(input.Count);
            foreach (var node in input)
            {
                if (node is not JsonValue v || !v.TryGetValue<long>(out var pmId)) throw new AdminApiException(400, "ids must be numbers");
                ids.Add(pmId);
            }
            var owned = (await db.Providers.ListModelsAsync(id, ct)).Select(m => m.Id).ToHashSet();
            if (ids.Any(x => !owned.Contains(x))) throw new AdminApiException(404, "Provider model not found");
            var deleted = await db.Providers.DeleteModelsAsync(id, ids, ct);
            return Results.Ok(new JsonObject { ["deleted"] = deleted });
        });

        // Model mapping (Provider.ModelMap, settings.model_map): requested model id → one of this provider's models. Replaces
        // the whole map; the write filter then re-syncs the model lists of the clients bound to this provider.
        group.MapPut("/{id}/model-map", async (string id, JsonObject body, AstraDatabase db, ProviderTemplateCatalog catalog,
            ISecretProtector secrets, ProviderQuotaManager quota, CancellationToken ct) =>
        {
            var p = await RequireAsync(db, id, ct);
            if (body["map"] is not JsonObject input) throw new AdminApiException(400, "map must be an object of requested model id → provider model id");
            var known = (await db.Providers.ListModelsAsync(id, ct)).Select(m => m.ModelId).ToHashSet(StringComparer.Ordinal);
            var map = new JsonObject();
            foreach (var (rawFrom, rawTo) in input)
            {
                var from = rawFrom.Trim();
                var to = rawTo is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
                if (from.Length == 0 || to.Length == 0) throw new AdminApiException(400, "Model mapping entries need a requested model id and a provider model");
                if (from.Any(char.IsControl) || from.Length > 200) throw new AdminApiException(400, $"Invalid requested model id: {from}");
                if (from == to) throw new AdminApiException(400, $"{from} is mapped to itself");
                if (!known.Contains(to)) throw new AdminApiException(400, $"{to} is not a model of this provider");
                if (map.ContainsKey(from)) throw new AdminApiException(400, $"{from} is mapped twice");
                map[from] = to;
            }
            if (map.Count == 0) p.Settings.Remove(Provider.ModelMapKey);
            else p.Settings[Provider.ModelMapKey] = map;
            await db.Providers.UpdateAsync(p, ct);
            return Results.Ok(await ToDtoAsync(p, db, catalog, secrets, quota, ct));
        });

        group.MapGet("/{id}/template-update", async (string id, AstraDatabase db, ProviderTemplateCatalog catalog, CancellationToken ct) =>
        {
            var p = await RequireAsync(db, id, ct);
            var (old, latest, _) = Templates(p, catalog);
            return Results.Ok(new TemplateUpdateDto(
                p.TemplateVersion ?? 0, latest?.Version ?? 0,
                latest is not null && latest.Version > (p.TemplateVersion ?? 0) ? TemplateChanges(old, latest) : []));
        });
        group.MapPost("/{id}/template-update", async (string id, AstraDatabase db, ProviderTemplateCatalog catalog, ISecretProtector secrets, ProviderQuotaManager quota, CancellationToken ct) =>
        {
            var p = await RequireAsync(db, id, ct);
            await ApplyTemplateUpdateAsync(db, p, catalog, ct);
            return Results.Ok(await ToDtoAsync(p, db, catalog, secrets, quota, ct));
        });
        // Moves an API-key provider onto another template or variant: the remedy for a key the current template's
        // endpoints refuse (issue #9: a pay-as-you-go RoutinAI key on the plan template), short of a new provider.
        // The target's addresses, protocol order and identity replace the provider's; the rest follows the
        // template-update merge, so the key, models and every value the user changed stay. Without a snapshot there is
        // no telling a default from a choice, so only the addresses and identity change.
        group.MapPost("/{id}/template-switch", async (string id, JsonObject body, AstraDatabase db, ProviderTemplateCatalog catalog,
            ISecretProtector secrets, ProviderQuotaManager quota, CancellationToken ct) =>
        {
            var p = await RequireAsync(db, id, ct);
            var templateId = String(body, "templateId") ?? throw new AdminApiException(400, "templateId is required");
            var variantId = String(body, "variantId");
            var source = catalog.Get(templateId) ?? throw new AdminApiException(404, "Provider template not found");
            if (variantId is not null && source.Variants?.Any(v => v.Id == variantId) != true)
                throw new AdminApiException(400, $"Unknown variant '{variantId}' for '{templateId}'");
            if (AuthSchemes.UsesAccounts(p.AuthScheme) || catalog.Get(p.TemplateId ?? "") is { Category: "subscription" })
                throw new AdminApiException(400, "A provider that signs in with accounts cannot switch templates");
            if (source.Category is "subscription" or "custom" || AuthSchemes.UsesAccounts(source.Auth.Scheme))
                throw new AdminApiException(400, "Only a service template that uses an API key can be switched to");

            var target = source.WithVariant(variantId);
            var old = Json.Deserialize<ProviderTemplate>(p.TemplateSnapshotJson);
            if (old is not null) FollowDefaults(p, old, target);
            // A Bedrock API key is no IAM access key (and the other way round): across the cloud schemes the stored secret cannot carry over.
            if (old is not null && old.Auth.Scheme != target.Auth.Scheme && (CloudSecrets.IsCloud(old.Auth.Scheme) || CloudSecrets.IsCloud(target.Auth.Scheme)))
                p.ApiKeyEnc = null;
            p.Endpoints = target.Endpoints;
            p.PreferredUpstreamProtocols = target.PreferredUpstreamProtocols;
            p.Category = target.Category;
            p.Icon = target.Icon;
            p.AdapterId = target.Adapter;
            p.Website ??= target.Website;
            p.TemplateId = target.Id;
            p.TemplateVersion = target.Version;
            p.TemplateSnapshotJson = Snapshot(target, variantId);
            var added = await PlanModelsAsync(db, p, target.Models.Except(old?.Models ?? [], StringComparer.Ordinal).ToList(), ct);
            Validate(p);
            await db.Providers.UpdateWithModelsAsync(p, added, ct);
            return Results.Ok(await ToDtoAsync(p, db, catalog, secrets, quota, ct));
        });
        // Server-sent events: the headers / first-token / delta / done events of one test run. Validation failures
        // happen before the first byte and stay plain JSON errors; everything after that is a "done" event.
        group.MapPost("/{id}/test", async (string id, JsonObject? body, ProviderProbe probe, HttpContext ctx,
            ILogger<ProviderProbe> log, CancellationToken ct) =>
        {
            var options = TestOptions(body);
            // Server-sent events, one JSON payload per event. Low-level writes on purpose: Results.* would buffer
            // the whole test and hand the client a single JSON document instead of a live stream.
            var run = await probe.PrepareTestAsync(id, options, ct);
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            ctx.Response.ContentType = "text/event-stream; charset=utf-8";
            await WriteAsync(new ProviderTestEvent("start", new JsonObject
            {
                ["protocol"] = run.Protocol.ToId(),
                ["model"] = run.ModelId,
                ["stream"] = options.Stream,
            }));
            try
            {
                await probe.RunTestAsync(id, options, run, WriteAsync, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The client went away mid-test; the run is recorded as cancelled and there is nobody left to tell.
            }
            catch (Exception e)
            {
                log.LogError(e, "Provider test stream for {Provider} failed", id);
                await SafeWriteAsync(new ProviderTestEvent("done", new JsonObject
                {
                    ["ok"] = false, ["error"] = "Connection test failed unexpectedly",
                }));
            }
            return Results.Empty;

            async Task WriteAsync(ProviderTestEvent e)
            {
                await ctx.Response.WriteAsync(SseWriter.Format(new SseEvent(e.Event, e.Payload.ToJsonString(Json.Api))), ct);
                await ctx.Response.Body.FlushAsync(ct);
            }

            async Task SafeWriteAsync(ProviderTestEvent e)
            {
                try { await WriteAsync(e); }
                catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
            }
        });
        // A List, not the IReadOnlyList the probe declares: an interface-typed root is written by its runtime type,
        // which probes the whole interface graph and has no generated metadata under Native AOT.
        group.MapGet("/{id}/remote-models", async (string id, ProviderProbe probe, CancellationToken ct) =>
            Results.Ok((await probe.ModelsAsync(id, ct)).ToList()));

        // Balance / quota query (cc-switch style "usage query"). A failed query never changes the provider;
        // it is stored next to the last good snapshot. Only an unusable configuration answers 400.
        group.MapGet("/{id}/quota", async (string id, AstraDatabase db, ProviderQuotaManager quota, CancellationToken ct) =>
            Results.Ok(quota.Dto(await RequireAsync(db, id, ct))));
        group.MapPost("/{id}/quota", async (string id, AstraDatabase db, ProviderQuotaManager quota, CancellationToken ct) =>
        {
            var p = await RequireAsync(db, id, ct);
            RequireApiKeyProvider(p);
            var (updated, result) = await quota.FetchAsync(p, ct);
            if (QuotaErrors.IsConfiguration(result.ErrorCode))
                return ApiJson.Result(new ProviderQuotaErrorDto(result.Error ?? "Invalid quota configuration",
                    new ProviderQuotaErrorDetailsDto(result.ErrorCode)), StatusCodes.Status400BadRequest);
            return Results.Ok(quota.Dto(updated));
        });
        group.MapPost("/{id}/quota/test", async (string id, JsonObject? body, AstraDatabase db, ProviderQuotaManager quota, CancellationToken ct) =>
        {
            var p = await RequireAsync(db, id, ct);
            RequireApiKeyProvider(p);
            var config = quota.FromInput(body ?? new JsonObject(), QuotaConfig.From(p.Settings));
            return Results.Ok(ProviderQuotaManager.TestDto(await quota.TestAsync(p, config, ct)));
        });
        group.MapPut("/{id}/quota/config", async (string id, JsonObject body, AstraDatabase db, ProviderQuotaManager quota, CancellationToken ct) =>
        {
            var p = await RequireAsync(db, id, ct);
            RequireApiKeyProvider(p);
            var config = quota.FromInput(body, QuotaConfig.From(p.Settings));
            p.Settings[QuotaConfig.SettingsKey] = config.ToNode();
            await db.Providers.UpdateAsync(p, ct);
            return Results.Ok(quota.Dto(p));
        });
        app.MapGet("/api/provider-quota/templates", (QuotaTemplateCatalog catalog) => Results.Ok(catalog.All.Select(ToDto).ToList()));
    }

    /// <summary>The Contracts mirror of a quota template (same fields, same order: the wire JSON is unchanged).</summary>
    private static QuotaTemplateDto ToDto(QuotaTemplate t) => new(
        t.Id, t.Name, t.Kind, [.. t.AppliesTo], [.. t.Hosts], t.Params.Select(p => new QuotaParamSpecDto(p.Name, p.Secret, p.Required)).ToList(),
        new QuotaRequestSpecDto(t.Request.Method, t.Request.Url, t.Request.Auth, new Dictionary<string, string>(t.Request.Headers)),
        (JsonObject)t.Extract.DeepClone());

    private static void RequireApiKeyProvider(Provider p)
    {
        if (AuthSchemes.UsesAccounts(p.AuthScheme))
            throw new AdminApiException(400, "订阅提供商的额度在登录账号里查看");
    }

    /// <summary>Does the provider's template declare a model-list endpoint (so the upstream can be asked)?</summary>
    private static bool DeclaresModelList(Provider p) =>
        Json.Deserialize<ProviderTemplate>(p.TemplateSnapshotJson)?.ModelListEndpoint is not null;

    internal static async Task<Provider> RequireAsync(AstraDatabase db, string id, CancellationToken ct) =>
        await db.Providers.GetAsync(id, ct) ?? throw new AdminApiException(404, "Provider not found");

    private static async Task<List<Provider>> RequireBatchAsync(AstraDatabase db, IReadOnlyList<string>? rawIds, CancellationToken ct)
    {
        if (rawIds is null || rawIds.Count == 0) throw new AdminApiException(400, "ids must be a non-empty array of provider ids");
        if (rawIds.Count > 500) throw new AdminApiException(400, "Too many providers in one request");
        var ids = new List<string>(rawIds.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in rawIds)
        {
            if (string.IsNullOrWhiteSpace(raw)) throw new AdminApiException(400, "ids must contain non-empty provider ids");
            var id = raw.Trim();
            if (seen.Add(id)) ids.Add(id);
        }
        var byId = (await db.Providers.ListAsync(ct)).ToDictionary(p => p.Id, StringComparer.Ordinal);
        var targets = new List<Provider>(ids.Count);
        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var provider)) throw new AdminApiException(404, "Provider not found");
            targets.Add(provider);
        }
        return targets;
    }

    private static async Task<ProviderDto> ToDtoAsync(Provider p, AstraDatabase db, ProviderTemplateCatalog catalog, ISecretProtector secrets,
        ProviderQuotaManager quota, CancellationToken ct)
    {
        string? mask = null;
        if (p.ApiKeyEnc is not null)
        {
            try { var key = secrets.Unprotect(p.ApiKeyEnc); mask = CloudSecrets.Mask(p.AuthScheme, key) ?? (key.Length >= 12 ? key[..3] + "…" + key[^4..] : "••••"); }
            catch (CryptographicException) { mask = "••••"; }
        }
        var bound = (await db.Clients.ListBindingsByProviderAsync(p.Id, ct)).Select(b => b.ClientKind).Distinct().ToList();
        return new ProviderDto(p.Id, p.TemplateId, p.TemplateVersion,
            p.TemplateId is not null && catalog.Get(p.TemplateId) is { } t && t.Version > (p.TemplateVersion ?? 0),
            p.Name, p.Icon, p.Category, p.Endpoints, p.PreferredUpstreamProtocols, p.AuthScheme, p.ApiKeyEnc is not null, mask,
            p.ExtraHeaders, p.HttpProxy, p.PriceMultiplier, p.PriceKey, p.AdapterId, ProviderQuotaManager.PublicSettings(p.Settings), p.Enabled, p.SortOrder, p.Notes,
            p.Website, (await db.Providers.ListModelsAsync(p.Id, ct)).Count, bound, p.CreatedAt, p.UpdatedAt,
            quota.ConfigDto(p), p.Quota, p.QuotaCheckedAtUtc);
    }

    private static async Task<ProviderModelDto> ToModelDtoAsync(Provider p, ProviderModel m, EffectiveModelResolver resolver, CancellationToken ct)
    {
        var e = await resolver.ResolveAsync(p, m, ct);
        return new ProviderModelDto(m.Id, m.ProviderId, m.ModelId, m.SystemModelId, m.Enabled, m.SortOrder,
            new ModelOverridesDto(m.Overrides.DisplayName, m.Overrides.ContextWindow, m.Overrides.MaxOutputTokens, m.Overrides.Capabilities, PricingJson.ToNode(m.Overrides.Pricing)),
            new EffectiveModelDto(e.DisplayName, e.ContextWindow, e.MaxOutputTokens, e.Capabilities), e.Origins,
            BillingResultDto.SourceId(e.Pricing.Source), e.Pricing.PriceKey, e.Pricing.Multiplier, PricingJson.ToNode(e.Pricing.Schedule));
    }

    internal static async Task<List<ProviderModel>> PlanModelsAsync(AstraDatabase db, Provider p, IReadOnlyList<string> ids, CancellationToken ct)
    {
        ValidateModelIds(ids);
        var existing = (await db.Providers.ListModelsAsync(p.Id, ct)).ToDictionary(m => m.ModelId, StringComparer.Ordinal);
        var order = existing.Values.Select(m => m.SortOrder).DefaultIfEmpty(-1).Max() + 1;
        var candidates = await db.Models.GetMatcherCandidatesAsync(ct);
        var priceKey = p.PriceKey ?? p.TemplateId;
        var index = priceKey is null ? null : await db.Models.GetUpstreamIdIndexAsync(priceKey, ct);
        var result = new List<ProviderModel>();
        foreach (var id in ids.Select(id => id.Trim()).Distinct(StringComparer.Ordinal))
        {
            if (existing.ContainsKey(id)) continue;
            var m = new ProviderModel { ProviderId = p.Id, ModelId = id, SystemModelId = ModelIdMatcher.Match(id, candidates, index), SortOrder = order++ };
            ApplyFamilyDefaults(p, m);
            // Bedrock and Vertex AI serve each model over the protocol its maker's API speaks there (CloudProviders); what clients are told follows
            if (CloudProviders.ProtocolsFor(p, id).Where(c => p.EndpointFor(c) is not null).ToList() is { Count: > 0 } cloud) m.UpstreamProtocols = cloud;
            existing[id] = m; result.Add(m);
        }
        return result;
    }

    /// <summary>
    /// Defaults for a model just added (fetched from upstream, typed by hand or synced after a login), by model family: Claude goes over Anthropic
    /// Messages — only when the provider has such an endpoint, since an explicit constraint with no endpoint answers 503 —
    /// and Claude / GPT / o-series get prompt-cache creation on. An upstream list that declares per-model protocols
    /// overrides the protocol afterwards; existing rows are never touched (<see cref="PlanModelsAsync"/> skips them).
    /// </summary>
    internal static void ApplyFamilyDefaults(Provider p, ProviderModel m)
    {
        var name = m.ModelId[(m.ModelId.LastIndexOf('/') + 1)..];
        var claude = name.StartsWith("claude", StringComparison.OrdinalIgnoreCase);
        var openai = name.StartsWith("gpt", StringComparison.OrdinalIgnoreCase)
            || (name.Length > 1 && char.ToLowerInvariant(name[0]) == 'o' && char.IsDigit(name[1]));
        if (claude && p.EndpointFor(ApiProtocol.Anthropic) is not null) m.UpstreamProtocols = [ApiProtocol.Anthropic];
        if (claude || openai) m.Overrides.Capabilities ??= new ModelCapabilities { PromptCache = true };
    }

    /// <summary>
    /// Moves the provider to its template's current version when that is newer: defaults it still follows are replaced,
    /// values the user changed stay, and models the template gained are added. A no-op at the current version.
    /// </summary>
    internal static async Task ApplyTemplateUpdateAsync(AstraDatabase db, Provider p, ProviderTemplateCatalog catalog, CancellationToken ct)
    {
        var (old, latest, variantId) = Templates(p, catalog);
        if (latest is null) throw new AdminApiException(400, "Provider has no current template");
        if (latest.Version <= (p.TemplateVersion ?? 0)) return;
        if (old is not null) FollowDefaults(p, old, latest);
        var newIds = old is null ? [] : latest.Models.Except(old.Models, StringComparer.Ordinal).ToList();
        var added = await PlanModelsAsync(db, p, newIds, ct);
        p.TemplateVersion = latest.Version;
        p.TemplateSnapshotJson = Snapshot(latest, variantId);
        Validate(p);
        await db.Providers.UpdateWithModelsAsync(p, added, ct);
    }

    internal static string Snapshot(ProviderTemplate template, string? variantId)
    {
        var node = JsonNode.Parse(Json.Serialize(template))!.AsObject();
        if (variantId is not null) node["variant_id"] = variantId;
        return node.ToJsonString();
    }

    private static (ProviderTemplate? Old, ProviderTemplate? Latest, string? VariantId) Templates(Provider p, ProviderTemplateCatalog catalog)
    {
        var old = Json.Deserialize<ProviderTemplate>(p.TemplateSnapshotJson);
        var latest = p.TemplateId is null ? null : catalog.Get(p.TemplateId);
        var variantId = p.TemplateSnapshotJson is null ? null : JsonNode.Parse(p.TemplateSnapshotJson)?["variant_id"]?.GetValue<string>();
        // Older snapshots stored the applied variant without its id; recover it from the endpoint defaults.
        variantId ??= old?.Variants?.FirstOrDefault(v => v.EndpointsOverride is not null && Same(old.Endpoints, v.EndpointsOverride))?.Id;
        if (variantId is not null && latest is not null && latest.Variants?.Any(v => v.Id == variantId) != true)
            throw new AdminApiException(409, "The selected template variant was removed; review the provider endpoints first");
        return (old, latest?.WithVariant(variantId), variantId);
    }

    private static List<string> TemplateChanges(ProviderTemplate? old, ProviderTemplate latest)
    {
        if (old is null) return ["No previous snapshot: preserve all configuration and record the current template version."];
        var changes = new List<string>();
        void Compare<T>(string field, T before, T after)
        {
            if (!Same(before, after)) changes.Add($"{field}: updated defaults (custom values are preserved)");
        }
        Compare("name", old.Name, latest.Name);
        Compare("category", old.Category, latest.Category);
        Compare("endpoints", old.Endpoints, latest.Endpoints);
        Compare("preferredUpstreamProtocols", old.PreferredUpstreamProtocols, latest.PreferredUpstreamProtocols);
        Compare("authScheme", old.Auth.Scheme, latest.Auth.Scheme);
        Compare("priceKey", old.PriceKey, latest.PriceKey);
        Compare("priceMultiplier", old.DefaultPriceMultiplier, latest.DefaultPriceMultiplier);
        Compare("adapter", old.Adapter, latest.Adapter);
        Compare("headers", old.DefaultHeaders, latest.DefaultHeaders);
        Compare("settings", old.Settings, latest.Settings);
        Compare("models", old.Models, latest.Models);
        Compare("icon", old.Icon, latest.Icon);
        Compare("website", old.Website, latest.Website);
        if (changes.Count == 0) changes.Add("Record the current template version; provider configuration is unchanged.");
        return changes;
    }

    /// <summary>Three-way merge: a value still at the <paramref name="old"/> template's default takes <paramref name="next"/>'s; one the user changed is kept.</summary>
    private static void FollowDefaults(Provider p, ProviderTemplate old, ProviderTemplate next)
    {
        if (p.Name == old.Name) p.Name = next.Name;
        if (p.Category == old.Category) p.Category = next.Category;
        if (Same(p.Endpoints, old.Endpoints)) p.Endpoints = next.Clone().Endpoints;
        if (Same(p.PreferredUpstreamProtocols, old.PreferredUpstreamProtocols)) p.PreferredUpstreamProtocols = next.Clone().PreferredUpstreamProtocols;
        if (p.AuthScheme == old.Auth.Scheme) p.AuthScheme = next.Auth.Scheme;
        if (p.PriceKey == (old.PriceKey ?? old.Id)) p.PriceKey = next.PriceKey ?? next.Id;
        if (p.PriceMultiplier == old.DefaultPriceMultiplier) p.PriceMultiplier = next.DefaultPriceMultiplier;
        if (p.AdapterId == old.Adapter) p.AdapterId = next.Adapter;
        if (p.Icon == old.Icon) p.Icon = next.Icon;
        if (p.Website == old.Website) p.Website = next.Website;
        MergeHeaders(p.ExtraHeaders, old.DefaultHeaders, next.DefaultHeaders);
        MergeSettings(p.Settings, old.Settings, next.Settings);
    }

    private static void MergeHeaders(Dictionary<string, string> current, Dictionary<string, string> old, Dictionary<string, string> latest)
    {
        var before = new Dictionary<string, string>(old, StringComparer.OrdinalIgnoreCase);
        var after = new Dictionary<string, string>(latest, StringComparer.OrdinalIgnoreCase);
        foreach (var key in before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var currentKey = current.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            var hadDefault = before.TryGetValue(key, out var oldValue);
            if ((currentKey is null && !hadDefault) || (currentKey is not null && hadDefault && current[currentKey] == oldValue))
            {
                if (after.TryGetValue(key, out var value)) current[currentKey ?? key] = value;
                else if (currentKey is not null) current.Remove(currentKey);
            }
        }
    }

    private static void MergeSettings(JsonObject current, JsonObject old, JsonObject latest)
    {
        foreach (var key in old.Select(kv => kv.Key).Union(latest.Select(kv => kv.Key)))
        {
            var hasCurrent = current.TryGetPropertyValue(key, out var value);
            var hadDefault = old.TryGetPropertyValue(key, out var oldValue);
            if ((!hasCurrent && !hadDefault) || (hasCurrent && hadDefault && JsonNode.DeepEquals(value, oldValue)))
            {
                if (latest.TryGetPropertyValue(key, out var next)) current[key] = next?.DeepClone();
                else current.Remove(key);
            }
        }
    }

    /// <summary>Serialize read/modify/write operations, but never hold the lock during an upstream probe.</summary>
    private sealed class ProviderWriteFilter : IEndpointFilter
    {
        private readonly SemaphoreSlim _writes = new(1, 1);

        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            var request = context.HttpContext.Request;
            var path = request.Path.Value ?? "";
            // Upstream calls never hold the lock: the connection test and the quota query / test (a quota
            // query writes only the quota columns, never the row read-modify-write the lock protects).
            if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || path.EndsWith("/test", StringComparison.Ordinal)
                || (HttpMethods.IsPost(request.Method) && path.EndsWith("/quota", StringComparison.Ordinal)))
                return await next(context);
            await _writes.WaitAsync(context.HttpContext.RequestAborted);
            object? result;
            try { result = await next(context); }
            finally { _writes.Release(); }

            // Plan §7.6: enabled clients with a model list (OpenCode, Pi, MiniMax Code, Copilot CLI) list the bound
            // provider's models in their config; keep those lists in step with whatever this write changed (models
            // added/removed/renamed, provider enabled/disabled, endpoints or preferred protocols — which decide the
            // protocol each model is configured with, see ClientProtocols).
            if (context.HttpContext.GetRouteValue("id") is string id && result is not IStatusCodeHttpResult { StatusCode: >= 400 })
                await context.HttpContext.RequestServices.GetRequiredService<ClientService>()
                    .SyncModelListsAsync(id, context.HttpContext.RequestAborted);
            return result;
        }
    }

    /// <param name="pluginOwned">The row is a plugin's (its endpoints and auth scheme come from plugin sync, unchanged).</param>
    internal static void Validate(Provider p, bool pluginOwned = false)
    {
        if (string.IsNullOrWhiteSpace(p.Name)) throw new AdminApiException(400, "Provider name is required");
        if (p.Endpoints.Count == 0 || p.Endpoints.Any(e => e is null) || p.Endpoints.Select(e => e.Protocol).Distinct().Count() != p.Endpoints.Count)
            throw new AdminApiException(400, "Configure one endpoint per protocol");
        foreach (var e in p.Endpoints.Where(_ => !pluginOwned))
            if (!ApiProtocols.All.Contains(e.Protocol) || !Uri.TryCreate(e.BaseUrl, UriKind.Absolute, out var u) ||
                u.Scheme is not ("http" or "https") || u.UserInfo.Length != 0 || u.Fragment.Length != 0 || e.BaseUrl.Any(char.IsControl))
                throw new AdminApiException(400, "Endpoints must be http(s) URLs without embedded credentials or fragments");
        if (!pluginOwned && !AuthSchemes.All.Contains(p.AuthScheme)) throw new AdminApiException(400, "Unknown authentication scheme");
        CloudSecrets.ValidateSettings(p);
        if (p.PriceMultiplier < 0) throw new AdminApiException(400, "Price multiplier must be non-negative");
        // The alias that qualifies this provider's model ids (issue #21): text, no control characters; empty = use the name.
        if (p.Settings[Provider.AliasKey] is { } alias
            && (alias is not JsonValue av || !av.TryGetValue<string>(out var aliasText) || aliasText.Length > 64 || aliasText.Any(char.IsControl)))
            throw new AdminApiException(400, "Provider alias must be text of at most 64 characters");
        if (CopilotImageCompression.Validate(p.Settings) is { } compressionError)
            throw new AdminApiException(400, compressionError);
        if (p.HttpProxy is not null && (!Uri.TryCreate(p.HttpProxy, UriKind.Absolute, out var proxy) || proxy.Scheme is not ("http" or "https" or "socks5")))
            throw new AdminApiException(400, "Invalid HTTP/SOCKS proxy URL");
        if (p.ExtraHeaders.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != p.ExtraHeaders.Count)
            throw new AdminApiException(400, "Extra header names must be unique (case-insensitive)");
        foreach (var (key, value) in p.ExtraHeaders)
            if (!IsValidExtraHeader(key, value))
                throw new AdminApiException(400, "Invalid or reserved extra header");
    }

    /// <summary>A well-formed, non-reserved extra header (also used to filter headers on import).</summary>
    internal static bool IsValidExtraHeader(string key, string? value) =>
        System.Text.RegularExpressions.Regex.IsMatch(key, "^[!#$%&'*+.^_`|~0-9A-Za-z-]+$") && value is not null && !value.Any(char.IsControl) &&
        !key.Equals("Host", StringComparison.OrdinalIgnoreCase) && !key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
        !key.Equals("Connection", StringComparison.OrdinalIgnoreCase) && !key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) &&
        !key.Equals("X-Astra-Admin", StringComparison.OrdinalIgnoreCase) && !key.Equals("X-Astra-Runtime-Token", StringComparison.OrdinalIgnoreCase);

    internal static void ValidateModelIds(IReadOnlyList<string> ids)
    {
        if (ids.Count > 2000 || ids.Any(id => string.IsNullOrWhiteSpace(id) || id.Length > 512 || id.Any(char.IsControl)))
            throw new AdminApiException(400, "Invalid model IDs (up to 2000 non-empty IDs, max 512 characters each)");
    }

    /// <summary>Reads the optional body of a test run, applying the server-side defaults.</summary>
    private static ProviderTestOptions TestOptions(JsonObject? body)
    {
        if (body is null) return new ProviderTestOptions(null, null, true, null, ProviderProbe.DefaultMaxOutputTokens);
        var maxOutputTokens = body["maxOutputTokens"] is null ? ProviderProbe.DefaultMaxOutputTokens : Read<int>(body["maxOutputTokens"]);
        if (maxOutputTokens is < 1 or > 4096) throw new AdminApiException(400, "maxOutputTokens must be between 1 and 4096");
        var prompt = String(body, "prompt");
        if (prompt is { Length: > ProviderProbe.MaxTestPromptChars })
            throw new AdminApiException(400, $"prompt must be at most {ProviderProbe.MaxTestPromptChars} characters");
        // The body carries the protocol as an id ("openai-responses"), which the ApiProtocol converter accepts;
        // "openai-images" (the request log's name for the Images API) selects the image test instead.
        var image = body["protocol"] is JsonValue p && p.TryGetValue<string>(out var id) && id == GatewayPipeline.ImagesProtocol;
        var protocol = body["protocol"] is null || image ? (ApiProtocol?)null : Read<ApiProtocol>(body["protocol"]);
        var size = String(body, "imageSize");
        if (size is not null && size != "auto" && !System.Text.RegularExpressions.Regex.IsMatch(size, @"^[1-9]\d{2,4}x[1-9]\d{2,4}$"))
            throw new AdminApiException(400, "imageSize must be \"auto\" or WIDTHxHEIGHT, e.g. 1024x1024");
        var quality = String(body, "imageQuality");
        if (quality is not null && !ProviderProbe.ImageQualities.Contains(quality))
            throw new AdminApiException(400, $"imageQuality must be one of: {string.Join(", ", ProviderProbe.ImageQualities)}");
        var count = body["imageCount"] is null ? 1 : Read<int>(body["imageCount"]);
        if (count is < 1 or > ProviderProbe.MaxTestImages) throw new AdminApiException(400, $"imageCount must be between 1 and {ProviderProbe.MaxTestImages}");
        var operation = String(body, "imageOperation");
        if (operation is not null && operation is not ("generate" or "edit"))
            throw new AdminApiException(400, "imageOperation must be \"generate\" or \"edit\"");
        // The picture an edit test uploads, base64 in the request: checked here (size, and the format by its bytes) so a bad one is a plain 400.
        byte[]? input = null;
        string? inputType = null;
        if (String(body, "imageInput") is { } encoded)
        {
            try
            {
                input = Convert.FromBase64String(encoded);
            }
            catch (FormatException)
            {
                throw new AdminApiException(400, "imageInput must be base64");
            }
            if (input.Length > TestImages.MaxUploadBytes)
                throw new AdminApiException(400, $"imageInput must be at most {TestImages.MaxUploadBytes / (1024 * 1024)} MB");
            inputType = TestImages.MediaTypeOf(input) ?? throw new AdminApiException(400, "imageInput must be a PNG, JPEG or WebP picture");
        }
        return new ProviderTestOptions(
            String(body, "modelId"), protocol,
            body["stream"] is null || Read<bool>(body["stream"]),
            prompt, maxOutputTokens, image, image ? size : null, image ? quality : null, image ? count : 1, image && operation == "edit",
            image && operation == "edit" ? input : null, image && operation == "edit" ? inputType : null,
            body["imagePreview"] is not null && Read<bool>(body["imagePreview"]),
            String(body, "keyId"));
    }

    private static T Read<T>(JsonNode? value)
    {
        if (value is null) throw new AdminApiException(400, "Required value is missing");
        try { return value.Deserialize(JsonContexts.Info<T>(Json.Api)) ?? throw new AdminApiException(400, "Invalid JSON value"); }
        catch (InvalidOperationException) { throw new AdminApiException(400, "Invalid JSON value"); }
    }
    private static string? String(JsonObject o, string key) => o[key] is null ? null :
        Read<string>(o[key]).Trim() is { Length: > 0 } value ? value : null;
    private static long? NullableLong(JsonNode? value)
    {
        if (value is null) return null;
        var n = Read<long>(value);
        return n > 0 ? n : throw new AdminApiException(400, "Token limit must be positive");
    }
    private static bool Same<T>(T a, T b) => JsonNode.DeepEquals(JsonNode.Parse(Json.Serialize(a)), JsonNode.Parse(Json.Serialize(b)));
}
