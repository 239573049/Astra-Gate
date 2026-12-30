import { ArrowLeft, ArrowLeftRight, ArrowRight, CloudDownload, Copy, Ellipsis, FlaskConical, Plus, RotateCcw, Sparkles, Trash2, X } from 'lucide-react';
import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { useNavigate, useParams } from 'react-router';

import { ApiError } from '../api/client';
import {
  useAddProviderModels,
  useApplyTemplateUpdate,
  useDeleteProvider,
  useDeleteProviderModel,
  useDeleteProviderModels,
  useDuplicateProvider,
  useModels,
  usePriceKeys,
  useProvider,
  useProviderModels,
  useProviderUsage,
  useRemoteModels,
  useSetProviderModelMap,
  useTemplateUpdate,
  useUpdateProvider,
  useUpdateProviderModel,
} from '../api/hooks';
import type { ApiProtocol, FieldOrigin, ModelOverrides, Provider, ProviderModel, ProviderUpdate, TemplateEndpoint } from '../api/types';
import { Alert } from '../components/arc/alert/alert';
import { Checkbox } from '../components/arc/checkbox/checkbox';
import { ChipGroup } from '../components/arc/chip-group/chip-group';
import ConfirmMorph from '../components/arc/confirm-morph/confirm-morph';
import { Tabs, TabsContent, TabsList, TabsTrigger } from '../components/arc/tabs/tabs';
import { PricingSourceBadge } from '../components/Billing';
import { AccountUsageStats, ProviderUsageHint } from '../components/AccountUsageStats';
import { CLIENT_META } from '../components/icons';
import { Page } from '../components/layout/Page';
import { PricingEditor } from '../components/PricingEditor';
import { ProviderTestDialog } from '../components/ProviderTestDialog';
import { ProviderQuotaSection } from '../components/ProviderQuotaSection';
import { AwsKeyFields, AwsRegionHint, isCloudScheme, ServiceAccountField, VertexTargetFields } from '../components/CloudCredentials';
import { CopilotImageCompressionGroup, isCopilotProvider } from '../components/CopilotImageCompressionGroup';
import { PluginAccounts } from '../components/PluginAccounts';
import { ProviderKeyList } from '../components/ProviderKeyList';
import { SubscriptionAccounts } from '../components/SubscriptionAccounts';
import { canSwitchTemplate, KeyAlternativeHint, TemplateSwitchSheet } from '../components/TemplateSwitch';
import { Badge, Button, CodeBlock, DetailSection, EmptyState, Field, Group, Input, KV, NumberInput, Row, SearchField, Spinner, Switch, TextArea } from '../components/ui/controls';
import { errorText, Menu, Select, Sheet, useFeedback } from '../components/ui/overlays';
import { useI18n } from '../i18n';
import { cn } from '../lib/cn';
import { formatContext, priceSummary, pretty } from '../lib/format';
import { modelMapOf, type ModelMap } from '../lib/modelMap';
import { AUTH_OPTIONS, PROTOCOL_OPTIONS } from './ProvidersPage';
import type { ClientKind } from '../api/types';
import { PluginSlot } from '../plugin-ui/PluginPage';
import { usePluginMenuItems } from '../plugin-ui/menus';

type Tab = 'models' | 'accounts' | 'settings';

export function ProviderDetailPage() {
  const { t } = useI18n();
  const { id = '' } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const provider = useProvider(id);
  const [tab, setTab] = useState<Tab>('models');
  const [selectedPm, setSelectedPm] = useState<number | null>(null);
  const models = useProviderModels(id);
  const pm = models.data?.find((m) => m.id === selectedPm) ?? null;

  if (provider.isError) {
    return (
      <Page title={t('nav.providers')} leading={<BackButton onClick={() => navigate('/providers')} />}>
        <Alert tone="danger" title={t('common.error')}>{errorText(provider.error)}</Alert>
      </Page>
    );
  }
  const p = provider.data;
  return (
    <Page
      title={p ? p.name : ''}
      subtitle={p ? [p.templateId, p.priceKey ? t('providers.priceKeyShort', { key: p.priceKey }) : null].filter(Boolean).join(' · ') : undefined}
      leading={<BackButton onClick={() => navigate('/providers')} />}
      actions={p && <HeaderActions p={p} />}
    >
      {!p ? (
        <Spinner lines={4} className="mx-auto mt-6 max-w-[860px]" />
      ) : (
        <Tabs className="mx-auto max-w-[860px]" value={tab} onValueChange={(v) => setTab(v as Tab)}>
          <TabsList aria-label={p.name}>
            <TabsTrigger value="models">{t('providers.tab.models')}</TabsTrigger>
            <TabsTrigger value="accounts">
              {t(p.authScheme === 'oauth-subscription' || p.authScheme === 'plugin' ? 'providers.tab.accounts' : 'providers.tab.apiKey')}
            </TabsTrigger>
            <TabsTrigger value="settings">{t('providers.tab.settings')}</TabsTrigger>
          </TabsList>
          <TabsContent value="models" className="pt-4">
            <ModelsTab provider={p} models={models.data} loading={models.isLoading} selected={selectedPm} onSelect={setSelectedPm} />
          </TabsContent>
          <TabsContent value="accounts" className="pt-4">
            {p.authScheme === 'plugin' ? (
              <PluginAccounts provider={p} />
            ) : p.authScheme === 'oauth-subscription' ? (
              <SubscriptionAccounts provider={p} />
            ) : (
              <ApiKeyTab provider={p} />
            )}
          </TabsContent>
          <TabsContent value="settings" className="pt-4">
            <SettingsTab provider={p} />
          </TabsContent>
          <ProviderModelSheet provider={p} pm={tab === 'models' ? pm : null} onClose={() => setSelectedPm(null)} />
        </Tabs>
      )}
      {p && (
        <div className="mt-6">
          <PluginSlot name="provider.detail.tabs" params={{ providerId: p.id }} />
        </div>
      )}
    </Page>
  );
}

/** settings.subscription.mimic_claude_code — the same switch the Claude subscription's policy block sets. */
const mimicOf = (settings: Record<string, unknown>) =>
  (settings.subscription as { mimic_claude_code?: unknown } | undefined)?.mimic_claude_code === true;

function BackButton({ onClick }: { onClick: () => void }) {
  const { t } = useI18n();
  return <Button variant="glass" icon={<ArrowLeft className="size-4" />} aria-label={t('common.back')} onClick={onClick} />;
}

function HeaderActions({ p }: { p: Provider }) {
  const pluginItems = usePluginMenuItems('provider.row', { providerId: p.id });
  const { t } = useI18n();
  const navigate = useNavigate();
  const { toast, confirm } = useFeedback();
  const duplicate = useDuplicateProvider();
  const del = useDeleteProvider();
  const [updateOpen, setUpdateOpen] = useState(false);
  const [switchOpen, setSwitchOpen] = useState(false);
  const [testOpen, setTestOpen] = useState(false);

  const remove = async () => {
    // the server unbinds the clients using it (one left with none is disabled), so say which before asking
    const bound = p.boundClients.map((k) => CLIENT_META[k as ClientKind]?.name ?? k).join(', ');
    const detail = bound ? t('providers.deleteDetailBound', { clients: bound }) : t('providers.deleteDetail');
    if (!(await confirm({ title: t('providers.deleteConfirm', { name: p.name }), detail, destructive: true, confirmLabel: t('common.delete') }))) return;
    del.mutate(p.id, {
      onSuccess: () => {
        toast(t('providers.deleted'));
        navigate('/providers');
      },
      onError: (e) => {
        const bound = e instanceof ApiError && e.status === 409 ? ((e.details as { boundClients?: string[] })?.boundClients ?? []) : [];
        toast(bound.length ? t('providers.deleteBound', { clients: bound.map((k) => CLIENT_META[k as ClientKind]?.name ?? k).join(', ') }) : errorText(e), 'error');
      },
    });
  };

  return (
    <>
      <Button icon={<FlaskConical className="size-3.5" />} onClick={() => setTestOpen(true)}>
        {t('providers.test')}
      </Button>
      <Menu
          label={t('common.more')}
          icon={<Ellipsis className="size-4" />}
          items={[
            {
              id: 'dup',
              label: t('providers.duplicate'),
              icon: <Copy className="size-3.5" />,
              onSelect: () => duplicate.mutate(p.id, { onSuccess: (n) => navigate(`/providers/${n.id}`), onError: (e) => toast(errorText(e), 'error') }),
            },
            { id: 'tpl', label: t('providers.templateUpdate'), icon: <Sparkles className="size-3.5" />, disabled: !p.templateId, onSelect: () => setUpdateOpen(true) },
            { id: 'switch', label: t('providers.templateSwitch'), icon: <ArrowLeftRight className="size-3.5" />, disabled: !canSwitchTemplate(p), onSelect: () => setSwitchOpen(true) },
            ...pluginItems,
            { id: 'del', label: t('common.delete'), icon: <Trash2 className="size-3.5" />, destructive: true, separatorBefore: true, onSelect: () => void remove() },
          ]}
        />
      <TemplateUpdateSheet open={updateOpen} onOpenChange={setUpdateOpen} provider={p} />
      <TemplateSwitchSheet open={switchOpen} onOpenChange={setSwitchOpen} provider={p} />
      <ProviderTestDialog provider={p} open={testOpen} onOpenChange={setTestOpen} />
    </>
  );
}

function TemplateUpdateSheet({ open, onOpenChange, provider }: { open: boolean; onOpenChange: (o: boolean) => void; provider: Provider }) {
  const { t } = useI18n();
  const { toast } = useFeedback();
  const info = useTemplateUpdate(provider.id, open);
  const apply = useApplyTemplateUpdate(provider.id);
  const upToDate = info.data && info.data.latestVersion <= info.data.currentVersion;
  return (
    <Sheet
      open={open}
      onOpenChange={onOpenChange}
      title={t('providers.templateUpdate')}
      description={info.data ? t('providers.templateVersions', { current: info.data.currentVersion, latest: info.data.latestVersion }) : undefined}
      footer={
        <>
          <Button onClick={() => onOpenChange(false)}>{t('common.cancel')}</Button>
          <Button
            variant="primary"
            disabled={!info.data || upToDate}
            loading={apply.isPending}
            onClick={() => apply.mutate(undefined, { onSuccess: () => { onOpenChange(false); toast(t('providers.templateApplied'), 'success'); }, onError: (e) => toast(errorText(e), 'error') })}
          >
            {t('common.apply')}
          </Button>
        </>
      }
    >
      {info.isLoading && <Spinner />}
      {info.isError && <Alert tone="danger" title={t('common.error')}>{errorText(info.error)}</Alert>}
      {upToDate && <Alert tone="success" title={t('providers.templateUpToDate')} />}
      {info.data && !upToDate && (
        <ul className="list-disc pl-5 text-[12px]">
          {info.data.changes.map((c, i) => (
            <li key={i}>{c}</li>
          ))}
        </ul>
      )}
    </Sheet>
  );
}

// ---------- models tab ----------

function ModelsTab({ provider, models, loading, selected, onSelect }: { provider: Provider; models?: ProviderModel[]; loading: boolean; selected: number | null; onSelect: (id: number | null) => void }) {
  const { t } = useI18n();
  const { toast, confirm } = useFeedback();
  const [search, setSearch] = useState('');
  const [remoteOpen, setRemoteOpen] = useState(false);
  const [addOpen, setAddOpen] = useState(false);
  const [checked, setChecked] = useState<Set<number>>(new Set());
  const update = useUpdateProviderModel(provider.id);
  const removeMany = useDeleteProviderModels(provider.id);
  const list = (models ?? []).filter((m) => !search || m.modelId.toLowerCase().includes(search.toLowerCase()) || m.effective.displayName.toLowerCase().includes(search.toLowerCase()));
  // only rows that still exist count, so a model deleted elsewhere never lingers in the selection
  const picked = list.filter((m) => checked.has(m.id));
  const allPicked = list.length > 0 && picked.length === list.length;
  const toggle = (id: number) =>
    setChecked((prev) => {
      const next = new Set(prev);
      if (!next.delete(id)) next.add(id);
      return next;
    });

  const removePicked = async () => {
    if (!(await confirm({ title: t('providers.removeSelectedConfirm', { n: picked.length }), destructive: true, confirmLabel: t('common.delete') }))) return;
    const ids = picked.map((m) => m.id);
    removeMany.mutate(ids, {
      onSuccess: () => {
        setChecked(new Set());
        if (selected !== null && ids.includes(selected)) onSelect(null);
      },
      onError: (e) => toast(errorText(e), 'error'),
    });
  };

  return (
    <>
      <div className="mb-3 flex flex-wrap items-center gap-2">
        {list.length > 0 && (
          <Checkbox
            aria-label={t('providers.selectAllModels')}
            checked={allPicked}
            onCheckedChange={() => setChecked(allPicked ? new Set() : new Set(list.map((m) => m.id)))}
          />
        )}
        <SearchField className="w-56" value={search} onChange={setSearch} placeholder={t('providers.searchModels')} />
        {picked.length > 0 && (
          <>
            <span className="text-[12.5px] text-[var(--text-muted)]">{t('providers.selectedModels', { n: picked.length })}</span>
            <Button size="sm" variant="destructive" icon={<Trash2 className="size-3.5" />} disabled={removeMany.isPending} onClick={() => void removePicked()}>
              {t('providers.removeSelected')}
            </Button>
          </>
        )}
        <div className="ml-auto flex items-center gap-2">
          <Button icon={<Plus className="size-3.5" />} onClick={() => setAddOpen(true)}>
            {t('providers.addModels')}
          </Button>
          <Button variant="primary" icon={<CloudDownload className="size-3.5" />} onClick={() => setRemoteOpen(true)}>
            {t('providers.fetchRemote')}
          </Button>
        </div>
      </div>
      {loading && <Spinner lines={4} />}
      {models?.length === 0 && (
        <div className="card">
          <EmptyState title={t('providers.noModels')} detail={t('providers.noModelsDetail')} />
        </div>
      )}
      {list.length > 0 && (
        <Group footer={t('providers.modelsFooter')}>
          {list.map((m) => (
            <Row
              key={m.id}
              selected={m.id === selected}
              onClick={() => onSelect(m.id)}
              label={
                <span className="flex items-center gap-2">
                  <span className={cn('font-mono text-[12.5px]', !m.enabled && 'text-[var(--text-muted)]')}>{m.modelId}</span>
                  {!m.systemModelId && <Badge tone="orange">{t('providers.unlinked')}</Badge>}
                </span>
              }
              detail={[
                m.effective.displayName !== m.modelId ? m.effective.displayName : null,
                m.effective.contextWindow ? formatContext(m.effective.contextWindow) : null,
                priceSummary(m.effectivePricing),
              ]
                .filter(Boolean)
                .join(' · ')}
            >
              <PricingSourceBadge source={m.pricingSource} priceKey={m.priceKey} />
              <span onClick={(e) => e.stopPropagation()}>
                <Checkbox aria-label={t('providers.selectModel', { id: m.modelId })} checked={checked.has(m.id)} onCheckedChange={() => toggle(m.id)} />
              </span>
              <Switch checked={m.enabled} label={t('common.enabled')} onChange={(enabled) => update.mutate({ pmId: m.id, enabled }, { onError: (e) => toast(errorText(e), 'error') })} />
            </Row>
          ))}
        </Group>
      )}
      <ProviderAliasGroup provider={provider} />
      <ProviderTimeoutGroup provider={provider} />
      {models && <ModelMapGroup provider={provider} models={models} />}
      <AddModelsSheet open={addOpen} onOpenChange={setAddOpen} provider={provider} />
      <RemoteModelsSheet open={remoteOpen} onOpenChange={setRemoteOpen} provider={provider} />
    </>
  );
}

/**
 * The provider's alias (settings.alias, issue #21): what follows the separator in this provider's model ids while
 * provider-qualified model ids are on (`glm-5.3@zcode`). Empty = the provider's name.
 */
function ProviderAliasGroup({ provider }: { provider: Provider }) {
  const { t } = useI18n();
  const { toast } = useFeedback();
  const update = useUpdateProvider(provider.id);
  const stored = typeof provider.settings.alias === 'string' ? provider.settings.alias : '';
  const [alias, setAlias] = useState(stored);
  useEffect(() => setAlias(stored), [stored]);

  const save = () => {
    const next = alias.trim();
    const settings = { ...provider.settings };
    if (next) settings.alias = next;
    else delete settings.alias;
    update.mutate(
      { settings },
      { onSuccess: () => toast(t('providers.alias.saved'), 'success'), onError: (e) => toast(errorText(e), 'error') },
    );
  };

  return (
    <Group title={t('providers.alias.title')} footer={t('providers.alias.footer')}>
      <Row label={t('providers.alias.label')} detail={t('providers.alias.hint')}>
        <Input
          className="w-56"
          mono
          maxLength={64}
          aria-label={t('providers.alias.label')}
          placeholder={provider.name}
          value={alias}
          onChange={(e) => setAlias(e.target.value)}
        />
        <Button size="sm" disabled={update.isPending || alias.trim() === stored} onClick={save}>
          {t('common.save')}
        </Button>
      </Row>
    </Group>
  );
}

/**
 * How long the gateway waits for this provider's response headers (settings.first_byte_timeout_sec, issue #28) before the
 * attempt counts as a timeout and a client / pool with another provider moves on. Empty = no limit.
 */
function ProviderTimeoutGroup({ provider }: { provider: Provider }) {
  const { t } = useI18n();
  const { toast } = useFeedback();
  const update = useUpdateProvider(provider.id);
  const raw = provider.settings.first_byte_timeout_sec;
  const stored = typeof raw === 'number' && raw > 0 ? String(raw) : '';
  const [value, setValue] = useState(stored);
  useEffect(() => setValue(stored), [stored]);

  const save = () => {
    const sec = Math.min(3600, Math.floor(Number(value)));
    const settings = { ...provider.settings };
    if (value.trim() && sec > 0) settings.first_byte_timeout_sec = sec;
    else delete settings.first_byte_timeout_sec;
    update.mutate(
      { settings },
      { onSuccess: () => toast(t('providers.timeout.saved'), 'success'), onError: (e) => toast(errorText(e), 'error') },
    );
  };

  return (
    <Group title={t('providers.timeout.title')} footer={t('providers.timeout.footer')}>
      <Row label={t('providers.timeout.label')} detail={t('providers.timeout.hint')}>
        <Input
          className="w-28"
          mono
          inputMode="numeric"
          aria-label={t('providers.timeout.label')}
          placeholder="—"
          value={value}
          onChange={(e) => setValue(e.target.value.replace(/\D/g, '').slice(0, 4))}
        />
        <Button size="sm" disabled={update.isPending || value === stored} onClick={save}>
          {t('common.save')}
        </Button>
      </Row>
    </Group>
  );
}

/**
 * Model mapping (settings.model_map): a model id clients ask for → one of this provider's models. The gateway sends the
 * mapped model upstream, and clients bound to several providers route the requested id here.
 */
function ModelMapGroup({ provider, models }: { provider: Provider; models: ProviderModel[] }) {
  const { t } = useI18n();
  const { toast } = useFeedback();
  const save = useSetProviderModelMap(provider.id);
  const [open, setOpen] = useState(false);
  const map = modelMapOf(provider.settings);
  const entries = Object.entries(map);
  const known = new Set(models.map((m) => m.modelId));

  const write = (next: ModelMap, onDone?: () => void) =>
    save.mutate(next, {
      onSuccess: () => {
        onDone?.();
        toast(t('providers.modelMap.saved'), 'success');
      },
      onError: (e) => toast(errorText(e), 'error'),
    });

  return (
    <>
      <Group title={t('providers.modelMap.title')} footer={t('providers.modelMap.footer')}>
        {entries.map(([from, to]) => (
          <Row
            key={from}
            label={
              <span className="flex items-center gap-2 font-mono text-[12.5px]">
                <span className="truncate">{from}</span>
                <ArrowRight className="size-3.5 shrink-0 text-[var(--text-muted)]" aria-hidden />
                <span className={cn('truncate', !known.has(to) && 'text-[var(--text-muted)]')}>{to}</span>
                {!known.has(to) && <Badge tone="orange">{t('providers.modelMap.missingTarget')}</Badge>}
              </span>
            }
          >
            <Button
              size="sm"
              variant="plain"
              icon={<X className="size-3.5" />}
              aria-label={t('providers.modelMap.remove', { from })}
              title={t('providers.modelMap.remove', { from })}
              disabled={save.isPending}
              onClick={() => write(Object.fromEntries(entries.filter(([f]) => f !== from)))}
            />
          </Row>
        ))}
        <Row
          icon={<Plus className="size-4 text-[var(--text-secondary)]" />}
          label={t('providers.modelMap.add')}
          detail={models.length === 0 ? t('providers.modelMap.needModels') : undefined}
          onClick={models.length === 0 ? undefined : () => setOpen(true)}
        />
      </Group>
      <ModelMapSheet open={open} onOpenChange={setOpen} models={models} saving={save.isPending} onSave={(from, to) => write({ ...map, [from]: to }, () => setOpen(false))} />
    </>
  );
}

function ModelMapSheet({
  open,
  onOpenChange,
  models,
  saving,
  onSave,
}: {
  open: boolean;
  onOpenChange: (o: boolean) => void;
  models: ProviderModel[];
  saving: boolean;
  onSave: (from: string, to: string) => void;
}) {
  const { t } = useI18n();
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  useEffect(() => {
    if (open) {
      setFrom('');
      setTo('');
    }
  }, [open]);
  const requested = from.trim();
  return (
    <Sheet
      open={open}
      onOpenChange={onOpenChange}
      title={t('providers.modelMap.add')}
      description={t('providers.modelMap.addDetail')}
      footer={
        <>
          <Button onClick={() => onOpenChange(false)}>{t('common.cancel')}</Button>
          <Button variant="primary" disabled={!requested || !to || requested === to} loading={saving} onClick={() => onSave(requested, to)}>
            {t('common.save')}
          </Button>
        </>
      }
    >
      <div className="flex flex-col gap-3">
        <Input autoFocus mono label={t('providers.modelMap.from')} placeholder="deepseek-v4.1" spellCheck={false} value={from} onChange={(e) => setFrom(e.target.value)} />
        <Select
          label={t('providers.modelMap.to')}
          value={to}
          onChange={setTo}
          placeholder={t('providers.modelMap.toPlaceholder')}
          options={models.map((m) => ({ value: m.modelId, label: m.modelId }))}
        />
      </div>
    </Sheet>
  );
}

/** Manually add model IDs (one per line or comma separated); they auto-link to system models. */
function AddModelsSheet({ open, onOpenChange, provider }: { open: boolean; onOpenChange: (o: boolean) => void; provider: Provider }) {
  const { t } = useI18n();
  const { toast } = useFeedback();
  const add = useAddProviderModels(provider.id);
  const [text, setText] = useState('');
  useEffect(() => {
    if (open) setText('');
  }, [open]);
  const ids = [...new Set(text.split(/[\s,]+/).map((s) => s.trim()).filter(Boolean))];
  return (
    <Sheet
      open={open}
      onOpenChange={onOpenChange}
      title={t('providers.addModels')}
      description={t('providers.addModelsDetail')}
      footer={
        <>
          <Button onClick={() => onOpenChange(false)}>{t('common.cancel')}</Button>
          <Button
            variant="primary"
            disabled={ids.length === 0}
            loading={add.isPending}
            onClick={() =>
              add.mutate(ids, {
                onSuccess: (r) => {
                  onOpenChange(false);
                  toast(t('providers.modelsAdded', { count: r.length }), 'success');
                },
                onError: (e) => toast(errorText(e), 'error'),
              })
            }
          >
            {t('providers.addSelected', { count: ids.length })}
          </Button>
        </>
      }
    >
      <TextArea
        autoFocus
        label={t('providers.modelIds')}
        rows={6}
        spellCheck={false}
        className="w-full font-mono text-[12px]"
        placeholder={'deepseek-v4-pro\nclaude-sonnet-4-6'}
        value={text}
        onChange={(e) => setText(e.target.value)}
      />
    </Sheet>
  );
}

function RemoteModelsSheet({ open, onOpenChange, provider }: { open: boolean; onOpenChange: (o: boolean) => void; provider: Provider }) {
  const { t } = useI18n();
  const { toast } = useFeedback();
  const remote = useRemoteModels(provider.id, open);
  const add = useAddProviderModels(provider.id);
  const [checked, setChecked] = useState<Set<string>>(new Set());
  const [search, setSearch] = useState('');

  useEffect(() => {
    if (open) setChecked(new Set());
  }, [open]);

  const list = (remote.data ?? []).filter((m) => !search || m.id.toLowerCase().includes(search.toLowerCase()));
  const toggle = (id: string) => setChecked((s) => {
    const n = new Set(s);
    if (n.has(id)) n.delete(id);
    else n.add(id);
    return n;
  });

  return (
    <Sheet
      open={open}
      onOpenChange={onOpenChange}
      width={560}
      title={t('providers.fetchRemote')}
      description={t('providers.fetchRemoteDetail')}
      footer={
        <>
          <Button
            variant="plain"
            className="mr-auto"
            onClick={() => setChecked(new Set(list.filter((m) => !m.alreadyAdded).map((m) => m.id)))}
            disabled={list.length === 0}
          >
            {t('common.selectAll')}
          </Button>
          <Button onClick={() => onOpenChange(false)}>{t('common.cancel')}</Button>
          <Button
            variant="primary"
            disabled={checked.size === 0}
            loading={add.isPending}
            onClick={() =>
              add.mutate([...checked], {
                onSuccess: (r) => {
                  onOpenChange(false);
                  toast(t('providers.modelsAdded', { count: r.length }), 'success');
                },
                onError: (e) => toast(errorText(e), 'error'),
              })
            }
          >
            {t('providers.addSelected', { count: checked.size })}
          </Button>
        </>
      }
    >
      <SearchField className="mb-3" value={search} onChange={setSearch} placeholder={t('providers.searchModels')} />
      {remote.isLoading && <Spinner lines={4} />}
      {remote.isError && <Alert tone="danger" title={t('common.error')}>{errorText(remote.error)}</Alert>}
      {remote.error instanceof ApiError && (
        <KeyAlternativeHint className="mt-3" provider={provider} httpStatus={(remote.error.details as { httpStatus?: number } | undefined)?.httpStatus} />
      )}
      <div className="card divide-y divide-[var(--border)]">
        {list.map((m) => (
          <Row
            key={m.id}
            onClick={m.alreadyAdded ? undefined : () => toggle(m.id)}
            label={<span className="font-mono text-[12px]">{m.id}</span>}
            detail={m.linkedSystemModelId ? t('providers.linksTo', { id: m.linkedSystemModelId }) : t('providers.noLink')}
          >
            {m.alreadyAdded ? (
              <Badge>{t('providers.added')}</Badge>
            ) : (
              <span onClick={(e) => e.stopPropagation()}>
                <Checkbox aria-label={m.id} checked={checked.has(m.id)} onCheckedChange={() => toggle(m.id)} />
              </span>
            )}
          </Row>
        ))}
      </div>
    </Sheet>
  );
}

// ---------- provider model edit dialog (inherit / override) ----------

function OriginBadge({ origin }: { origin: FieldOrigin }) {
  const { t } = useI18n();
  return origin === 'overridden' ? <Badge tone="orange">{t('origin.overridden')}</Badge> : origin === 'inherited' ? <Badge>{t('origin.inherited')}</Badge> : <Badge tone="red">{t('origin.unset')}</Badge>;
}

function ProviderModelSheet({ provider, pm, onClose }: { provider: Provider; pm: ProviderModel | null; onClose: () => void }) {
  const { t } = useI18n();
  const { toast } = useFeedback();
  const update = useUpdateProviderModel(provider.id);
  const del = useDeleteProviderModel(provider.id);
  const allModels = useModels();
  const [o, setO] = useState<ModelOverrides>({});
  const [link, setLink] = useState<string>('');
  const [customPrice, setCustomPrice] = useState(false);

  useEffect(() => {
    if (!pm) return;
    setO(pm.overrides);
    setLink(pm.systemModelId ?? '');
    setCustomPrice(pm.overrides.pricing != null);
  }, [pm]);

  if (!pm) return <Sheet open={false} onOpenChange={() => onClose()} title={t('providers.tab.models')} />;

  const overrides: ModelOverrides = { ...o, pricing: customPrice ? (o.pricing ?? null) : null };
  const dirty = JSON.stringify(overrides) !== JSON.stringify({ ...pm.overrides, pricing: pm.overrides.pricing ?? null }) || link !== (pm.systemModelId ?? '');

  const save = () =>
    update.mutate(
      { pmId: pm.id, overrides, systemModelId: link || null },
      {
        onSuccess: () => {
          toast(t('common.saved'), 'success');
          onClose();
        },
        onError: (e) => toast(errorText(e), 'error'),
      },
    );


  const field = (key: 'displayName' | 'contextWindow' | 'maxOutputTokens', label: string, input: ReactNode) => (
    <div>
      <div className="mb-1 flex items-center justify-between gap-2">
        <span className="text-[13px] font-medium">{label}</span>
        <span className="flex items-center gap-1">
          <OriginBadge origin={o[key] != null ? 'overridden' : pm.origins[key] === 'overridden' ? 'inherited' : pm.origins[key]} />
          {o[key] != null && (
            <Button size="sm" variant="plain" icon={<RotateCcw className="size-3" />} title={t('origin.reset')} aria-label={t('origin.reset')} onClick={() => setO({ ...o, [key]: null })} />
          )}
        </span>
      </div>
      {input}
    </div>
  );

  return (
    <Sheet
      open
      onOpenChange={(open) => !open && onClose()}
      width={720}
      title={pm.modelId}
      description={provider.name}
      footer={
        <>
          <div className="mr-auto">
            <ConfirmMorph
              label={t('providers.removeModelShort')}
              icon={<Trash2 className="size-4" />}
              prompt={t('providers.removeModel', { id: pm.modelId })}
              confirmLabel={t('common.delete')}
              cancelLabel={t('common.cancel')}
              pendingLabel={t('common.deleting')}
              doneLabel={t('common.deleted')}
              errorLabel={t('common.error')}
              retryLabel={t('common.retry')}
              onConfirm={async () => {
                await del.mutateAsync(pm.id);
                onClose();
              }}
            />
          </div>
          <Button onClick={onClose}>{t('common.cancel')}</Button>
          <Button variant="primary" disabled={!dirty} loading={update.isPending} onClick={save}>
            {t('common.save')}
          </Button>
        </>
      }
    >
      <div className="flex flex-col gap-6">
        <div className="flex flex-wrap items-center gap-2">
          <PricingSourceBadge source={pm.pricingSource} priceKey={pm.priceKey} />
          {pm.multiplier !== 1 && pm.pricingSource !== 'provider_override' && <Badge>×{pm.multiplier}</Badge>}
        </div>
        <DetailSection title={t('providers.linkedModel')}>
          <Select
            className="w-full"
            ariaLabel={t('providers.linkedModel')}
            value={link}
            onChange={setLink}
            options={[{ value: '', label: t('providers.noLink') }, ...(allModels.data ?? []).map((m) => ({ value: m.id, label: m.id, detail: m.displayName }))]}
          />
          <p className="mt-2 text-[11px] text-[var(--text-muted)]">{t('providers.linkedModelHint')}</p>
        </DetailSection>

        <DetailSection title={t('providers.overrides')}>
          <div className="grid gap-3 sm:grid-cols-3">
            {field(
              'displayName',
              t('models.field.displayName'),
              <Input className="w-full" aria-label={t('models.field.displayName')} placeholder={pm.effective.displayName} value={o.displayName ?? ''} onChange={(e) => setO({ ...o, displayName: e.target.value || null })} />,
            )}
            {field(
              'contextWindow',
              t('models.field.contextWindow'),
              <NumberInput className="w-full" label={t('models.field.contextWindow')} placeholder={String(pm.effective.contextWindow ?? '')} value={o.contextWindow} onChange={(v) => setO({ ...o, contextWindow: v })} />,
            )}
            {field(
              'maxOutputTokens',
              t('models.field.maxOutputTokens'),
              <NumberInput className="w-full" label={t('models.field.maxOutputTokens')} placeholder={String(pm.effective.maxOutputTokens ?? '')} value={o.maxOutputTokens} onChange={(v) => setO({ ...o, maxOutputTokens: v })} />,
            )}
          </div>
        </DetailSection>

        <DetailSection
          title={t('providers.price')}
          action={
            <label className="flex items-center gap-2 text-[12px] text-[var(--text-secondary)]">
              {t('providers.customPrice')}
              <Switch
                checked={customPrice}
                label={t('providers.customPrice')}
                onChange={(on) => {
                  setCustomPrice(on);
                  if (on && o.pricing == null) setO({ ...o, pricing: pm.effectivePricing ?? { currency: 'USD', unit: 'per_1m_tokens', base: { input: null, output: null } } });
                }}
              />
            </label>
          }
        >
          <p className="mb-3 text-[11px] text-[var(--text-muted)]">{customPrice ? t('providers.customPriceHint') : t('providers.inheritedPriceHint')}</p>
          {customPrice ? (
            <div className="card p-4">
              <PricingEditor value={o.pricing ?? null} onChange={(pricing) => setO({ ...o, pricing })} />
            </div>
          ) : pm.effectivePricing ? (
            <CodeBlock maxHeight={220}>{pretty(pm.effectivePricing)}</CodeBlock>
          ) : (
            <Alert tone="warning" title={t('pricingSource.none')} />
          )}
        </DetailSection>
      </div>
    </Sheet>
  );
}


// ---------- API key tab (providers without subscription accounts) ----------

function ApiKeyTab({ provider }: { provider: Provider }) {
  const { t } = useI18n();
  const { toast } = useFeedback();
  const update = useUpdateProvider(provider.id);
  const usage = useProviderUsage(provider.id);
  const [key, setKey] = useState('');
  // The cloud schemes (Bedrock IAM key, Vertex service account) have more to enter than one string.
  const cloud = isCloudScheme(provider.authScheme) ? provider.authScheme : null;
  const [fieldsEpoch, setFieldsEpoch] = useState(0);
  const stored = provider.settings.vertex as { project?: string; location?: string } | undefined;
  const [vertex, setVertex] = useState({ project: stored?.project ?? '', location: stored?.location ?? 'global' });
  const vertexChanged = cloud === 'gcp-service-account' && (vertex.project.trim() !== (stored?.project ?? '') || vertex.location !== (stored?.location ?? 'global'));

  const save = () =>
    update.mutate(
      {
        ...(key.trim() ? { apiKey: key } : {}),
        ...(cloud === 'gcp-service-account' ? { settings: { ...provider.settings, vertex: { project: vertex.project.trim(), location: vertex.location } } } : {}),
      },
      {
        onSuccess: () => {
          setKey('');
          setFieldsEpoch((n) => n + 1);
          toast(t('common.saved'), 'success');
        },
        onError: (e) => toast(errorText(e), 'error'),
      },
    );

  return (
    <>
      {/* A provider with a key list (settings.key_pool) edits its keys there; the row's own key is only a mirror of the first. */}
      {provider.settings.key_pool !== true && (
      <Group title={t('providers.section.auth')} footer={t('providers.apiKeyStored')}>
        {cloud ? (
          <>
            <Row label={t(cloud === 'aws-sigv4' ? 'providers.cloud.aws.key' : 'providers.cloud.gcp.keyFile')} detail={provider.hasApiKey ? provider.apiKeyMasked ?? '••••' : t('providers.noKey')} />
            <div className="grid gap-3 p-4">
              {cloud === 'aws-sigv4' ? (
                <>
                  <AwsKeyFields key={fieldsEpoch} onChange={setKey} />
                  <AwsRegionHint endpoints={provider.endpoints} />
                </>
              ) : (
                <>
                  <ServiceAccountField key={fieldsEpoch} onChange={setKey} />
                  <VertexTargetFields project={vertex.project} location={vertex.location} onChange={setVertex} />
                </>
              )}
              <div>
                <Button variant="primary" disabled={key.trim().length === 0 && !vertexChanged} loading={update.isPending} onClick={save}>
                  {t('common.save')}
                </Button>
              </div>
            </div>
          </>
        ) : (
          <Row label={t('providers.apiKey')} detail={provider.hasApiKey ? provider.apiKeyMasked ?? '••••' : t('providers.noKey')}>
            <div className="flex items-center gap-2">
              <Input type="password" autoComplete="off" className="w-64 font-mono" aria-label={t('providers.apiKey')} placeholder={t('providers.replaceKey')} value={key} onChange={(e) => setKey(e.target.value)} />
              <Button variant="primary" disabled={key.trim().length === 0} loading={update.isPending} onClick={save}>
                {t('common.save')}
              </Button>
            </div>
          </Row>
        )}
      </Group>
      )}
      {!cloud && provider.authScheme !== 'none' && <ProviderKeyList provider={provider} />}
      <section className="card my-4 flex flex-col gap-2 p-4">
        <h3 className="text-[13px] font-medium">{t('providers.usage.title')}</h3>
        {usage.isError && <Alert tone="danger" title={t('providers.usage.error')}>{errorText(usage.error)}</Alert>}
        <AccountUsageStats usage={usage.data?.accounts.find((u) => !u.accountId)} />
        <ProviderUsageHint timeZone={usage.data?.timeZone} />
      </section>
      <ProviderQuotaSection provider={provider} />
    </>
  );
}

// ---------- settings tab ----------

function toUpdate(p: Provider): ProviderUpdate {
  return {
    name: p.name,
    apiKey: '',
    endpoints: p.endpoints,
    preferredUpstreamProtocols: p.preferredUpstreamProtocols,
    authScheme: p.authScheme,
    extraHeaders: p.extraHeaders,
    httpProxy: p.httpProxy ?? null,
    priceMultiplier: p.priceMultiplier,
    priceKey: p.priceKey ?? null,
    settings: p.settings,
    enabled: p.enabled,
    notes: p.notes ?? null,
  };
}

function SettingsTab({ provider }: { provider: Provider }) {
  const { t } = useI18n();
  const { toast } = useFeedback();
  const update = useUpdateProvider(provider.id);
  const priceKeys = usePriceKeys();
  const base = useMemo(() => toUpdate(provider), [provider]);
  const [form, setForm] = useState<ProviderUpdate>(base);
  const [headers, setHeaders] = useState<[string, string][]>(Object.entries(provider.extraHeaders));
  const [endpointOpen, setEndpointOpen] = useState(false);
  const [headerOpen, setHeaderOpen] = useState(false);

  useEffect(() => {
    setForm(base);
    setHeaders(Object.entries(base.extraHeaders));
  }, [base]);

  const set = (patch: Partial<ProviderUpdate>) => setForm((f) => ({ ...f, ...patch }));
  const formWithHeaders = { ...form, extraHeaders: Object.fromEntries(headers.filter(([k]) => k.trim())) };
  const dirty = JSON.stringify(formWithHeaders) !== JSON.stringify(base);

  const save = () => {
    const patch: Partial<ProviderUpdate> = {};
    for (const k of Object.keys(formWithHeaders) as (keyof ProviderUpdate)[]) {
      if (k === 'apiKey') continue;
      if (JSON.stringify(formWithHeaders[k]) !== JSON.stringify(base[k])) (patch as Record<string, unknown>)[k] = formWithHeaders[k];
    }
    if (form.apiKey) patch.apiKey = form.apiKey;
    update.mutate(patch, { onSuccess: () => toast(t('common.saved'), 'success'), onError: (e) => toast(errorText(e), 'error') });
  };

  const setEndpoint = (i: number, patch: Partial<TemplateEndpoint>) => set({ endpoints: form.endpoints.map((e, j) => (j === i ? { ...e, ...patch } : e)) });

  return (
    <>
      <Group title={t('providers.section.basic')}>
        <Row label={t('providers.name')}>
          <Input className="w-64" aria-label={t('providers.name')} value={form.name} onChange={(e) => set({ name: e.target.value })} />
        </Row>
        <Row label={t('common.enabled')}>
          <Switch checked={form.enabled} label={t('common.enabled')} onChange={(enabled) => set({ enabled })} />
        </Row>
        <Row label={t('providers.notes')}>
          <Input className="w-64" aria-label={t('providers.notes')} value={form.notes ?? ''} onChange={(e) => set({ notes: e.target.value || null })} />
        </Row>
      </Group>

      {/* API Key 与订阅账户在各自的标签页里；这里只剩认证方式。 */}
      <Group title={t('providers.section.auth')}>
        <Row label={t('providers.authScheme')}>
          <Select className="w-48" value={form.authScheme} onChange={(authScheme) => set({ authScheme })} options={AUTH_OPTIONS} />
        </Row>
      </Group>

      <Group
        title={t('providers.section.endpoints')}
        footer={t('providers.endpointsFooter')}
      >
        {form.endpoints.map((e, i) => (
          <div key={i} className="flex flex-wrap items-center gap-2 px-4 py-3">
            <Select className="w-48" value={e.protocol} onChange={(protocol) => setEndpoint(i, { protocol })} options={PROTOCOL_OPTIONS} />
            <Input className="min-w-[min(100%,15rem)] flex-1 font-mono" aria-label={t('providers.baseUrl')} value={e.baseUrl} onChange={(ev) => setEndpoint(i, { baseUrl: ev.target.value })} />
            <label className="flex items-center gap-2 text-[12px] text-[var(--text-secondary)]">
              <Switch checked={Boolean(e.fullUrl)} label={t('providers.fullUrl')} onChange={(fullUrl) => setEndpoint(i, { fullUrl })} />
              {t('providers.fullUrl')}
            </label>
            <Button size="sm" variant="plain" icon={<Trash2 className="size-3.5" />} aria-label={t('common.delete')} onClick={() => set({ endpoints: form.endpoints.filter((_, j) => j !== i) })} />
          </div>
        ))}
        <div className="px-4 py-2">
          <Button size="sm" variant="plain" icon={<Plus className="size-3.5" />} onClick={() => setEndpointOpen(true)}>
            {t('providers.addEndpoint')}
          </Button>
        </div>
        <Row
          label={t('providers.preferred')}
          detail={
            <>
              {t('providers.preferredHint')}
              {/* A protocol with no endpoint address is skipped when the upstream is picked, so say which ones are dead weight. */}
              {form.preferredUpstreamProtocols.filter((p) => !form.endpoints.some((e) => e.protocol === p)).map((p) => (
                <span key={p} className="mt-1 block text-[var(--warning)]">
                  {t('providers.preferredMissing', { protocol: PROTOCOL_OPTIONS.find((o) => o.value === p)?.label ?? p })}
                </span>
              ))}
            </>
          }
        >
          <ChipGroup
            label={t('providers.preferred')}
            options={PROTOCOL_OPTIONS.map((o) => {
              const idx = form.preferredUpstreamProtocols.indexOf(o.value);
              return { value: o.value, label: idx >= 0 ? `${idx + 1}. ${o.label}` : o.label };
            })}
            value={form.preferredUpstreamProtocols}
            onValueChange={(next) => {
              // The chips report options order; keep the priority order in which protocols were picked.
              const kept = form.preferredUpstreamProtocols.filter((x) => next.includes(x));
              const added = next.filter((x) => !kept.includes(x as ApiProtocol)) as ApiProtocol[];
              set({ preferredUpstreamProtocols: [...kept, ...added] });
            }}
          />
        </Row>
      </Group>

      <Group title={t('providers.section.billing')} footer={t('providers.billingFooter')}>
        <Row label={t('providers.priceKey')} detail={t('providers.priceKeyHint')}>
          <Select
            className="w-56"
            value={form.priceKey == null ? 'inherit' : `price:${form.priceKey}`}
            onChange={(v) => set({ priceKey: v === 'inherit' ? null : v.slice('price:'.length) })}
            options={[
              { value: 'inherit', label: t('providers.priceKeyDefault', { id: provider.templateId ?? '—' }) },
              { value: 'price:', label: t('providers.priceKeyNone') },
              ...(priceKeys.data ?? []).map((k) => ({ value: `price:${k.priceKey}`, label: k.label, detail: k.priceKey })),
            ]}
          />
        </Row>
        <Row label={t('providers.multiplier')} detail={t('providers.multiplierHint')}>
          <NumberInput className="w-28" label={t('providers.multiplier')} step={0.01} min={0} value={form.priceMultiplier} onChange={(v) => set({ priceMultiplier: v ?? 1 })} />
        </Row>
      </Group>

      {isCopilotProvider(provider) && (
        <CopilotImageCompressionGroup settings={form.settings} onChange={(settings) => set({ settings })} />
      )}

      <Group title={t('providers.section.advanced')}>
        {form.authScheme !== 'oauth-subscription' && form.authScheme !== 'plugin' && form.endpoints.some((e) => e.protocol === 'anthropic') && (
          <Row label={t('providers.mimicClaudeCode')} detail={t('providers.mimicClaudeCode.hint')}>
            <Switch
              checked={mimicOf(form.settings)}
              label={t('providers.mimicClaudeCode')}
              onChange={(on) => set({ settings: { ...form.settings, subscription: { ...(form.settings.subscription as object | undefined), mimic_claude_code: on } } })}
            />
          </Row>
        )}
        <Row label={t('providers.proxy')} detail={t('providers.proxyHint')}>
          <Input className="w-64 font-mono" aria-label={t('providers.proxy')} placeholder="http://127.0.0.1:7890" value={form.httpProxy ?? ''} onChange={(e) => set({ httpProxy: e.target.value || null })} />
        </Row>
        <div className="px-4 py-3">
          <div className="mb-2 text-[13px]">{t('providers.headers')}</div>
          {headers.map(([k, v], i) => (
            <div key={i} className="mb-2 flex flex-wrap items-center gap-2">
              <Input className="w-48 max-w-full font-mono" aria-label={t('providers.headerName')} placeholder="Header" value={k} onChange={(e) => setHeaders(headers.map((h, j) => (j === i ? [e.target.value, h[1]] : h)))} />
              <Input className="min-w-[min(100%,10rem)] flex-1 font-mono" aria-label={t('providers.headerValue')} placeholder="value" value={v} onChange={(e) => setHeaders(headers.map((h, j) => (j === i ? [h[0], e.target.value] : h)))} />
              <Button size="sm" variant="plain" icon={<Trash2 className="size-3.5" />} aria-label={t('common.delete')} onClick={() => setHeaders(headers.filter((_, j) => j !== i))} />
            </div>
          ))}
          <Button size="sm" variant="plain" icon={<Plus className="size-3.5" />} onClick={() => setHeaderOpen(true)}>
            {t('providers.addHeader')}
          </Button>
        </div>
        {Object.keys(provider.settings).length > 0 && (
          <div className="px-4 py-3">
            <TextArea
              key={JSON.stringify(form.settings)}
              label={t('providers.adapterSettings')}
              rows={4}
              className="w-full font-mono"
              defaultValue={pretty(form.settings)}
              onBlur={(e) => {
                try {
                  set({ settings: JSON.parse(e.target.value) as Record<string, unknown> });
                } catch {
                  toast(t('common.invalidJson'), 'error');
                }
              }}
            />
          </div>
        )}
      </Group>

      <Group title={t('providers.section.info')}>
        <div className="px-4 py-3">
          <KV label="ID">{provider.id}</KV>
          {provider.adapterId && <KV label={t('providers.adapter')}>{provider.adapterId}</KV>}
          <KV label={t('providers.boundClients')}>{provider.boundClients.map((k) => CLIENT_META[k as ClientKind]?.name ?? k).join(', ') || '—'}</KV>
        </div>
      </Group>

      <AddEndpointSheet open={endpointOpen} onOpenChange={setEndpointOpen} onAdd={(e) => set({ endpoints: [...form.endpoints, e] })} />
      <AddHeaderSheet open={headerOpen} onOpenChange={setHeaderOpen} onAdd={(h) => setHeaders([...headers.filter(([k]) => k.toLowerCase() !== h[0].toLowerCase()), h])} />

      <div className="sticky bottom-2 flex justify-end">
        {dirty && (
          <div className="glass flex items-center gap-2 rounded-full p-1 pl-4 text-[12px]">
            <span className="text-[var(--text-secondary)]">{t('common.unsaved')}</span>
            <Button size="sm" onClick={() => { setForm(base); setHeaders(Object.entries(base.extraHeaders)); }}>
              {t('common.revert')}
            </Button>
            <Button size="sm" variant="primary" loading={update.isPending} onClick={save}>
              {t('common.save')}
            </Button>
          </div>
        )}
      </div>
    </>
  );
}


function AddEndpointSheet({ open, onOpenChange, onAdd }: { open: boolean; onOpenChange: (o: boolean) => void; onAdd: (e: TemplateEndpoint) => void }) {
  const { t } = useI18n();
  const [protocol, setProtocol] = useState<ApiProtocol>('openai-chat');
  const [baseUrl, setBaseUrl] = useState('');
  const [fullUrl, setFullUrl] = useState(false);
  useEffect(() => {
    if (open) {
      setBaseUrl('');
      setFullUrl(false);
    }
  }, [open]);
  const valid = /^https?:\/\/\S+$/.test(baseUrl.trim());
  return (
    <Sheet
      open={open}
      onOpenChange={onOpenChange}
      title={t('providers.addEndpoint')}
      description={t('providers.addEndpointDetail')}
      footer={
        <>
          <Button onClick={() => onOpenChange(false)}>{t('common.cancel')}</Button>
          <Button
            variant="primary"
            disabled={!valid}
            onClick={() => {
              onAdd({ protocol, baseUrl: baseUrl.trim(), ...(fullUrl ? { fullUrl: true } : {}) });
              onOpenChange(false);
            }}
          >
            {t('common.add')}
          </Button>
        </>
      }
    >
      <div className="grid gap-3">
        <Field label={t('providers.protocol')}>
          <Select value={protocol} onChange={setProtocol} options={PROTOCOL_OPTIONS} />
        </Field>
        <Field label={t('providers.baseUrl')} hint={fullUrl ? t('providers.fullUrlHint') : t('providers.baseUrlHint')}>
          <Input autoFocus className="font-mono" placeholder="https://api.example.com/v1" value={baseUrl} invalid={baseUrl !== '' && !valid} onChange={(e) => setBaseUrl(e.target.value)} />
        </Field>
        <label className="flex items-center gap-2 text-[12px] text-[var(--text-secondary)]">
          <Switch checked={fullUrl} onChange={setFullUrl} label={t('providers.fullUrl')} />
          {t('providers.fullUrl')}
        </label>
      </div>
    </Sheet>
  );
}

function AddHeaderSheet({ open, onOpenChange, onAdd }: { open: boolean; onOpenChange: (o: boolean) => void; onAdd: (h: [string, string]) => void }) {
  const { t } = useI18n();
  const [name, setName] = useState('');
  const [value, setValue] = useState('');
  useEffect(() => {
    if (open) {
      setName('');
      setValue('');
    }
  }, [open]);
  const valid = /^[A-Za-z0-9-]+$/.test(name.trim());
  return (
    <Sheet
      open={open}
      onOpenChange={onOpenChange}
      title={t('providers.addHeader')}
      description={t('providers.addHeaderDetail')}
      footer={
        <>
          <Button onClick={() => onOpenChange(false)}>{t('common.cancel')}</Button>
          <Button
            variant="primary"
            disabled={!valid}
            onClick={() => {
              onAdd([name.trim(), value]);
              onOpenChange(false);
            }}
          >
            {t('common.add')}
          </Button>
        </>
      }
    >
      <div className="grid gap-3">
        <Field label={t('providers.headerName')}>
          <Input autoFocus className="font-mono" placeholder="X-Custom-Header" value={name} invalid={name !== '' && !valid} onChange={(e) => setName(e.target.value)} />
        </Field>
        <Field label={t('providers.headerValue')}>
          <Input className="font-mono" value={value} onChange={(e) => setValue(e.target.value)} />
        </Field>
      </div>
    </Sheet>
  );
}
