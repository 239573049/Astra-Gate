import { ApiError } from '../api/client';
import type { ApiProtocol, ClientInfo, DirectRejectReason, DirectUnsupportedDetails, Provider } from '../api/types';
import type { useI18n } from '../i18n';

/** Clients that never write an API key into their config file (mirror of ClientDirectSupport.KeylessClients). */
const KEYLESS_CLIENTS = new Set<string>([
  'zed', 'fx', 'ante', 'command-code', 'craft-agents', 'empryo', 'obsidian', 'openbot',
]);

export type DirectCheck =
  | { ok: true; primaryProtocol: ApiProtocol }
  | { ok: false; reason: DirectRejectReason };

function isHttpUrl(url: string | undefined | null): boolean {
  if (!url) return false;
  try {
    const parsed = new URL(url.trim());
    return parsed.protocol === 'http:' || parsed.protocol === 'https:';
  } catch {
    return false;
  }
}

function isAuthCompatible(authScheme: string, protocol: ApiProtocol): boolean {
  if (protocol === 'openai-chat' || protocol === 'openai-responses') {
    return authScheme === 'bearer' || authScheme === 'none';
  }
  if (protocol === 'anthropic') {
    return authScheme === 'bearer' || authScheme === 'x-api-key' || authScheme === 'none';
  }
  if (protocol === 'gemini') {
    return authScheme === 'x-goog-api-key' || authScheme === 'query-key' || authScheme === 'none';
  }
  return false;
}

/** Client-side mirror of `ClientDirectSupport.Resolve` for instant UI hints (the server always validates authoritatively). */
export function checkDirectSupport(client: ClientInfo, provider: Provider): DirectCheck {
  if (client.supportsDirectMode === false || client.kind === 'claude-desktop') {
    return { ok: false, reason: 'client_requires_gateway' };
  }
  switch (provider.authScheme) {
    case 'oauth-subscription':
      return { ok: false, reason: 'auth_oauth_subscription' };
    case 'plugin':
      return { ok: false, reason: 'auth_plugin' };
    case 'aws-sigv4':
      return { ok: false, reason: 'auth_aws_sigv4' };
    case 'gcp-service-account':
      return { ok: false, reason: 'auth_gcp_service_account' };
    case 'api-key':
      return { ok: false, reason: 'auth_api_key_header' };
  }
  if (KEYLESS_CLIENTS.has(client.kind) && provider.authScheme !== 'none') {
    return { ok: false, reason: 'client_no_api_key' };
  }
  if (provider.authScheme !== 'none' && !provider.hasApiKey) {
    return { ok: false, reason: 'missing_api_key' };
  }

  const clientProtocols: ApiProtocol[] = client.protocols && client.protocols.length > 0 ? client.protocols : [client.protocol];
  const matched = provider.endpoints.filter((e) => clientProtocols.includes(e.protocol) && isHttpUrl(e.baseUrl));
  if (matched.length === 0) return { ok: false, reason: 'protocol_incompatible' };
  const nonFull = matched.filter((e) => !e.fullUrl);
  if (nonFull.length === 0) return { ok: false, reason: 'full_url_unsupported' };
  const authMatched = nonFull.filter((e) => isAuthCompatible(provider.authScheme, e.protocol));
  if (authMatched.length === 0) return { ok: false, reason: 'auth_protocol_mismatch' };

  const primary =
    provider.preferredUpstreamProtocols.find((p) => authMatched.some((e) => e.protocol === p)) ??
    clientProtocols.find((p) => authMatched.some((e) => e.protocol === p)) ??
    authMatched[0].protocol;
  return { ok: true, primaryProtocol: primary };
}

export function directRejectText(
  reason: DirectRejectReason,
  t: ReturnType<typeof useI18n>['t'],
  client?: ClientInfo,
): string {
  if (reason === 'protocol_incompatible' && client) {
    const protocols = (client.protocols && client.protocols.length > 0 ? client.protocols : [client.protocol]).join(', ');
    return t('clients.direct.reason.protocol_incompatible', { protocols });
  }
  return t(`clients.direct.reason.${reason}` as 'clients.direct.reason.auth_oauth_subscription');
}

export function directUnsupportedError(
  e: unknown,
  t: ReturnType<typeof useI18n>['t'],
  client?: ClientInfo,
): { title: string; hint: string } | null {
  if (!(e instanceof ApiError) || e.status !== 409) return null;
  const d = e.details as Partial<DirectUnsupportedDetails> | undefined;
  if (!d?.reason) return null;
  return {
    title: t('clients.direct.unsupportedTitle', { name: d.providerName ?? '' }),
    hint: directRejectText(d.reason, t, client),
  };
}
