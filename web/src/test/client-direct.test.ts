import { describe, expect, it } from 'vitest';
import { ApiError } from '../api/client';
import type { ClientInfo, Provider } from '../api/types';
import type { useI18n } from '../i18n';
import { checkDirectSupport, directRejectText, directUnsupportedError } from '../lib/clientDirect';
import { disabledProviderText } from '../lib/disabledProvider';

const t = ((key: string, params?: Record<string, unknown>) =>
  params ? `${key}(${Object.values(params).join(',')})` : key) as ReturnType<typeof useI18n>['t'];

function makeClient(overrides: Partial<ClientInfo> = {}): ClientInfo {
  return {
    kind: 'codex',
    name: 'Codex',
    protocol: 'openai-responses',
    protocols: ['openai-responses'],
    availability: 'available',
    mode: 'switch',
    detection: { installed: true, configExists: true, version: '1.0.0', configPaths: ['~/.codex/config.toml'] },
    status: 'disabled',
    enabled: false,
    extras: {},
    warnings: [],
    requiresRestart: false,
    connectionMode: 'gateway',
    supportsDirectMode: true,
    ...overrides,
  };
}

function makeProvider(overrides: Partial<Provider> = {}): Provider {
  return {
    id: 'p1',
    templateUpdateAvailable: false,
    name: 'OpenAI',
    category: 'official',
    endpoints: [{ protocol: 'openai-responses', baseUrl: 'https://api.openai.com/v1' }],
    preferredUpstreamProtocols: ['openai-responses'],
    authScheme: 'bearer',
    hasApiKey: true,
    extraHeaders: {},
    priceMultiplier: 1,
    settings: {},
    enabled: true,
    sortOrder: 0,
    modelCount: 2,
    boundClients: [],
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
    quotaConfig: { enabled: false, effectiveIntervalMinutes: 0, timeoutSec: 15, params: {}, secrets: [] },
    ...overrides,
  };
}

describe('clientDirect', () => {
  it('accepts compatible bearer and none providers', () => {
    expect(checkDirectSupport(makeClient(), makeProvider())).toEqual({ ok: true, primaryProtocol: 'openai-responses' });
    expect(
      checkDirectSupport(
        makeClient({ kind: 'zed', protocol: 'openai-chat', protocols: ['openai-chat'] }),
        makeProvider({
          authScheme: 'none',
          hasApiKey: false,
          endpoints: [{ protocol: 'openai-chat', baseUrl: 'http://127.0.0.1:11434/v1' }],
          preferredUpstreamProtocols: ['openai-chat'],
        }),
      ),
    ).toEqual({ ok: true, primaryProtocol: 'openai-chat' });
  });

  it('rejects unsupported auth schemes, missing keys, keyless clients, and incompatible protocols', () => {
    expect(checkDirectSupport(makeClient({ kind: 'claude-desktop', supportsDirectMode: false }), makeProvider())).toEqual({
      ok: false,
      reason: 'client_requires_gateway',
    });
    expect(checkDirectSupport(makeClient(), makeProvider({ authScheme: 'oauth-subscription' }))).toEqual({
      ok: false,
      reason: 'auth_oauth_subscription',
    });
    expect(checkDirectSupport(makeClient(), makeProvider({ authScheme: 'plugin' }))).toEqual({
      ok: false,
      reason: 'auth_plugin',
    });
    expect(checkDirectSupport(makeClient(), makeProvider({ authScheme: 'aws-sigv4' }))).toEqual({
      ok: false,
      reason: 'auth_aws_sigv4',
    });
    expect(checkDirectSupport(makeClient(), makeProvider({ authScheme: 'gcp-service-account' }))).toEqual({
      ok: false,
      reason: 'auth_gcp_service_account',
    });
    expect(checkDirectSupport(makeClient(), makeProvider({ authScheme: 'api-key' }))).toEqual({
      ok: false,
      reason: 'auth_api_key_header',
    });
    expect(checkDirectSupport(makeClient(), makeProvider({ hasApiKey: false }))).toEqual({
      ok: false,
      reason: 'missing_api_key',
    });
    expect(
      checkDirectSupport(makeClient({ kind: 'zed', protocol: 'openai-chat', protocols: ['openai-chat'] }), makeProvider()),
    ).toEqual({
      ok: false,
      reason: 'client_no_api_key',
    });
    expect(
      checkDirectSupport(
        makeClient(),
        makeProvider({ endpoints: [{ protocol: 'openai-chat', baseUrl: 'https://api.deepseek.com/v1' }] }),
      ),
    ).toEqual({
      ok: false,
      reason: 'protocol_incompatible',
    });
    expect(
      checkDirectSupport(
        makeClient(),
        makeProvider({ endpoints: [{ protocol: 'openai-responses', baseUrl: 'https://x.test/r', fullUrl: true }] }),
      ),
    ).toEqual({
      ok: false,
      reason: 'full_url_unsupported',
    });
    expect(checkDirectSupport(makeClient(), makeProvider({ authScheme: 'x-api-key' }))).toEqual({
      ok: false,
      reason: 'auth_protocol_mismatch',
    });
  });

  it('formats 409 DirectUnsupportedDetails without colliding with disabledProviderText', () => {
    const err = new ApiError('Direct unsupported', 409, {
      reason: 'auth_oauth_subscription',
      providerId: 'p-sub',
      providerName: 'Claude Sub',
    });
    expect(disabledProviderText(err, t)).toBeNull();
    expect(directUnsupportedError(err, t, makeClient())).toEqual({
      title: 'clients.direct.unsupportedTitle(Claude Sub)',
      hint: 'clients.direct.reason.auth_oauth_subscription',
    });

    const off = new ApiError('Provider off', 409, { providerId: 'p1', providerName: 'Off', pluginOff: false });
    expect(directUnsupportedError(off, t, makeClient())).toBeNull();
    expect(disabledProviderText(off, t)?.title).toBe('clients.providerDisabledTitle(Off)');

    expect(directRejectText('protocol_incompatible', t, makeClient())).toBe(
      'clients.direct.reason.protocol_incompatible(openai-responses)',
    );
  });
});
