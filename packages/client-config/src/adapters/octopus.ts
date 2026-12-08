import path from 'node:path';
import { ClientAdapterBase } from '../adapter-base.js';
import {
  ConfigChange,
  ClientDetections,
  type ClientDetection,
  type ClientStatus,
  type ConfigChangePlan,
  type EnableContext,
} from '../contracts.js';
import { JsoncEditor, toJsonText } from '../editing/jsonc-editor.js';
import { ClientKinds } from '../domain/kinds.js';
import type { ApiProtocol } from '../domain/protocols.js';
import { listState } from './shell-rc.js';

const PROVIDER_ID = 'astra';
const SECRET_SERVICE_NAME = 'Octopus/providers';
const PROVIDERS_KEY = 'providers';
const INT32_MAX = 2_147_483_647;

/** The providers Astra writes, one per wire protocol: id, Octopus `protocol` enum name and display name. */
const PROVIDERS: ReadonlyArray<{ protocol: ApiProtocol; id: string; wireProtocol: string; name: string }> = [
  { protocol: 'openai-chat', id: PROVIDER_ID, wireProtocol: 'openAIChat', name: 'Astra' },
  { protocol: 'openai-responses', id: PROVIDER_ID + '-responses', wireProtocol: 'openAIResponses', name: 'Astra (Responses)' },
  { protocol: 'anthropic', id: PROVIDER_ID + '-anthropic', wireProtocol: 'anthropic', name: 'Astra (Anthropic)' },
  { protocol: 'gemini', id: PROVIDER_ID + '-gemini', wireProtocol: 'gemini', name: 'Astra (Gemini)' },
];

const providerPath = (id: string): string => `${PROVIDERS_KEY}.` + JsoncEditor.selector(['id', id]);
const secretPath = (id: string): string => `${SECRET_SERVICE_NAME}/${id}`;

/**
 * Octopus (AIDotNet/Octopus; Coexist): `<dataDir>/providers.json` (`OCTOPUS_DATA_DIR`, else `~/.octopus`) and
 * `<dataDir>/secrets.json` (Octopus's fallback secret store under `"Octopus/providers/<id>"`). Groups bound
 * models by resolved wire protocol into up to four Astra-owned provider elements (`astra`, `astra-responses`,
 * `astra-anthropic`, `astra-gemini`). (Port of OctopusClientAdapter.)
 */
export class OctopusClientAdapter extends ClientAdapterBase {
  readonly kind = ClientKinds.Octopus;
  readonly mode = 'coexist' as const;
  readonly availability = 'available' as const;

  private get dataDir(): string {
    const dir = this.env.getEnvironmentVariable('OCTOPUS_DATA_DIR')?.trim();
    return dir ? dir : this.env.combine('.octopus');
  }

  private get providersFile(): string {
    return path.join(this.dataDir, 'providers.json');
  }

  private get secretsFile(): string {
    return path.join(this.dataDir, 'secrets.json');
  }

  detect(): ClientDetection {
    if (this.env.fileExists(this.providersFile)) return ClientDetections.found(null, `providers ${this.providersFile}`);
    const settingsFile = path.join(this.dataDir, 'settings.json');
    if (this.env.fileExists(settingsFile)) return ClientDetections.found(null, `settings ${settingsFile}`);
    if (this.env.directoryExists(this.dataDir)) return ClientDetections.found(null, `data folder ${this.dataDir}`);
    if (this.env.os === 'osx') {
      const app = this.env.applicationDirectories.map((a) => path.join(a, 'Octopus.app')).find((p) => this.env.directoryExists(p));
      if (app) return ClientDetections.found(null, `application ${app}`);
    }
    const exe = this.env.findOnPath('octopus');
    return exe
      ? ClientDetections.found(null, `executable ${exe}`)
      : ClientDetections.notFound(`no ${this.dataDir} and no octopus executable on PATH`);
  }

  configPaths(): string[] {
    return [this.providersFile, this.secretsFile];
  }

  planEnable(ctx: EnableContext): ConfigChangePlan {
    const providersFile = this.providersFile;
    const secretsFile = this.secretsFile;
    const root = ctx.gatewayBaseUrl.replace(/\/+$/, '');
    const protocols = this.modelProtocols(ctx, 'openai-chat');
    const hints = ClientAdapterBase.modelHints(ctx);
    const entries = ClientAdapterBase.modelEntries(ctx);
    const changes: ConfigChange[] = [];

    for (const { protocol, id, wireProtocol, name } of PROVIDERS) {
      const own = entries.filter((e) => (protocols.get(e.id) ?? 'openai-chat') === protocol);
      const needed = own.length > 0 || (entries.length === 0 && protocol === 'openai-chat');
      const pPath = providerPath(id);
      const sPath = secretPath(id);
      const beforeProvider = this.currentValue(providersFile, 'json', pPath);
      const beforeSecret = this.currentValue(secretsFile, 'json', sPath);

      if (!needed) {
        if (beforeProvider !== null && this.store.get(this.kind, providersFile, pPath) !== null)
          changes.push(new ConfigChange(providersFile, 'json', pPath, beforeProvider, null));
        if (beforeSecret !== null && this.store.get(this.kind, secretsFile, sPath) !== null)
          changes.push(new ConfigChange(secretsFile, 'json', sPath, beforeSecret, null));
        continue;
      }

      const models: Array<Record<string, unknown>> = [];
      for (const { id: modelId, name: displayName } of own) {
        const model: Record<string, unknown> = { id: modelId };
        if (displayName && displayName.trim().length > 0) model.displayName = displayName;
        model.enabled = true;
        model.tier = 'none';
        const info = hints.get(modelId);
        const context = ClientAdapterBase.positiveLong(info?.contextWindow);
        if (context !== null && context <= INT32_MAX) model.contextWindow = context;
        models.push(model);
      }

      const provider: Record<string, unknown> = {
        id,
        name,
        protocol: wireProtocol,
        baseUrl: protocol === 'anthropic' || protocol === 'gemini' ? root : root + '/v1',
      };
      if (protocol === 'anthropic') provider.authEnvPreference = 'ANTHROPIC_AUTH_TOKEN';
      provider.headers = {};
      provider.enabled = true;
      provider.isolateConfigDir = true;
      provider.allowRemoteTunnel = true;
      provider.source = 'astra';
      provider.models = models;

      changes.push(new ConfigChange(providersFile, 'json', pPath, beforeProvider, toJsonText(provider)));
      changes.push(new ConfigChange(secretsFile, 'json', sPath, beforeSecret, ClientAdapterBase.jsonString(ctx.localKey)));
    }

    return this.buildPlan(changes);
  }

  planDisable(): ConfigChangePlan {
    const changes: ConfigChange[] = [];
    for (const entry of listState(this.store, this.kind)) {
      const current = this.currentValue(entry.filePath, 'json', entry.keyPath);
      if (current !== null) changes.push(new ConfigChange(entry.filePath, 'json', entry.keyPath, current, null));
    }
    return this.buildPlan(changes);
  }

  planPurge(): ConfigChangePlan {
    return this.planDisable();
  }

  inspect(): ClientStatus {
    const detection = this.detect();
    const enabled = PROVIDERS.some((p) => this.stillOurs(this.providersFile, 'json', providerPath(p.id)));
    const warnings: string[] = [];
    if (enabled) {
      warnings.push("Octopus reads providers.json at start-up: restart Octopus to see Astra's providers and models.");
      warnings.push(
        "API keys are written to secrets.json (Octopus's fallback secret store); if you saved a key for the same provider id in Octopus's UI, the OS keychain entry takes precedence.",
      );
    }
    return this.buildStatus(detection, enabled, warnings);
  }
}
