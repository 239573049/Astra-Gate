import { RotateCcw } from 'lucide-react';
import type { Provider } from '../api/types';
import { useI18n } from '../i18n';
import { Button, Group, NumberInput, Row, Switch } from './ui/controls';
import { Select } from './ui/overlays';

export type ImageCompressionFormat = 'jpeg' | 'webp';

export interface CopilotImageCompressionConfig {
  enabled: boolean;
  threshold_kb: number;
  target_max_kb: number;
  max_dimension: number;
  quality: number;
  format: ImageCompressionFormat;
}

export const COPILOT_IMAGE_COMPRESSION_DEFAULTS: CopilotImageCompressionConfig = {
  enabled: true,
  threshold_kb: 512,
  target_max_kb: 3500,
  max_dimension: 2048,
  quality: 75,
  format: 'jpeg',
};

const COPILOT_PROVIDER_KEY = 'github-copilot-subscription';

/** Same rule as server-side CopilotModelIds.IsCopilot. */
export function isCopilotProvider(provider: Pick<Provider, 'id' | 'templateId' | 'priceKey'>): boolean {
  return (provider.templateId ?? provider.priceKey ?? provider.id) === COPILOT_PROVIDER_KEY;
}

function clampInt(value: unknown, fallback: number, min: number, max: number): number {
  if (typeof value !== 'number' || !Number.isFinite(value)) return fallback;
  return Math.min(max, Math.max(min, Math.round(value)));
}

function clampMaxDimension(value: unknown): number {
  if (typeof value !== 'number' || !Number.isFinite(value)) return COPILOT_IMAGE_COMPRESSION_DEFAULTS.max_dimension;
  const n = Math.round(value);
  if (n <= 0) return 0;
  return Math.min(8192, Math.max(256, n));
}

export function imageCompressionOf(settings: Record<string, unknown>): CopilotImageCompressionConfig {
  const raw = settings.image_compression;
  if (!raw || typeof raw !== 'object' || Array.isArray(raw)) return { ...COPILOT_IMAGE_COMPRESSION_DEFAULTS };
  const o = raw as Record<string, unknown>;
  const fmt = typeof o.format === 'string' ? o.format.trim().toLowerCase() : '';
  return {
    enabled: typeof o.enabled === 'boolean' ? o.enabled : COPILOT_IMAGE_COMPRESSION_DEFAULTS.enabled,
    threshold_kb: clampInt(o.threshold_kb, COPILOT_IMAGE_COMPRESSION_DEFAULTS.threshold_kb, 1, 5120),
    target_max_kb: clampInt(o.target_max_kb, COPILOT_IMAGE_COMPRESSION_DEFAULTS.target_max_kb, 128, 5120),
    max_dimension: clampMaxDimension(o.max_dimension),
    quality: clampInt(o.quality, COPILOT_IMAGE_COMPRESSION_DEFAULTS.quality, 20, 95),
    format: fmt === 'webp' ? 'webp' : 'jpeg',
  };
}

export function withImageCompression(
  settings: Record<string, unknown>,
  next: CopilotImageCompressionConfig,
): Record<string, unknown> {
  return {
    ...settings,
    image_compression: {
      enabled: next.enabled,
      threshold_kb: clampInt(next.threshold_kb, COPILOT_IMAGE_COMPRESSION_DEFAULTS.threshold_kb, 1, 5120),
      target_max_kb: clampInt(next.target_max_kb, COPILOT_IMAGE_COMPRESSION_DEFAULTS.target_max_kb, 128, 5120),
      max_dimension: clampMaxDimension(next.max_dimension),
      quality: clampInt(next.quality, COPILOT_IMAGE_COMPRESSION_DEFAULTS.quality, 20, 95),
      format: next.format === 'webp' ? 'webp' : 'jpeg',
    },
  };
}

function isDefaultConfig(cfg: CopilotImageCompressionConfig): boolean {
  return (
    cfg.enabled === COPILOT_IMAGE_COMPRESSION_DEFAULTS.enabled &&
    cfg.threshold_kb === COPILOT_IMAGE_COMPRESSION_DEFAULTS.threshold_kb &&
    cfg.target_max_kb === COPILOT_IMAGE_COMPRESSION_DEFAULTS.target_max_kb &&
    cfg.max_dimension === COPILOT_IMAGE_COMPRESSION_DEFAULTS.max_dimension &&
    cfg.quality === COPILOT_IMAGE_COMPRESSION_DEFAULTS.quality &&
    cfg.format === COPILOT_IMAGE_COMPRESSION_DEFAULTS.format
  );
}

/**
 * GitHub Copilot request image compression settings (settings.image_compression).
 * Enabled by default for Copilot providers; compresses only images above threshold_kb to fit safely under Copilot's 5 MB limit.
 */
export function CopilotImageCompressionGroup({
  settings,
  onChange,
}: {
  settings: Record<string, unknown>;
  onChange: (nextSettings: Record<string, unknown>) => void;
}) {
  const { t } = useI18n();
  const cfg = imageCompressionOf(settings);
  const update = (patch: Partial<CopilotImageCompressionConfig>) =>
    onChange(withImageCompression(settings, { ...cfg, ...patch }));
  const customized = !isDefaultConfig(cfg);

  return (
    <Group title={t('providers.imageCompression.title')} footer={t('providers.imageCompression.footer')}>
      <Row label={t('providers.imageCompression.enabled')} detail={t('providers.imageCompression.enabledHint')}>
        <Switch
          checked={cfg.enabled}
          label={t('providers.imageCompression.enabled')}
          onChange={(enabled) => update({ enabled })}
        />
      </Row>
      {cfg.enabled && (
        <>
          <Row label={t('providers.imageCompression.threshold')} detail={t('providers.imageCompression.thresholdHint')}>
            <NumberInput
              className="w-28"
              label={t('providers.imageCompression.threshold')}
              step={64}
              min={1}
              value={cfg.threshold_kb}
              onChange={(v) => {
                if (v !== null) update({ threshold_kb: v });
              }}
            />
          </Row>
          <Row label={t('providers.imageCompression.targetMax')} detail={t('providers.imageCompression.targetMaxHint')}>
            <NumberInput
              className="w-28"
              label={t('providers.imageCompression.targetMax')}
              step={100}
              min={128}
              value={cfg.target_max_kb}
              onChange={(v) => {
                if (v !== null) update({ target_max_kb: v });
              }}
            />
          </Row>
          <Row label={t('providers.imageCompression.maxDimension')} detail={t('providers.imageCompression.maxDimensionHint')}>
            <NumberInput
              className="w-28"
              label={t('providers.imageCompression.maxDimension')}
              step={128}
              min={0}
              value={cfg.max_dimension}
              onChange={(v) => {
                if (v !== null) update({ max_dimension: v });
              }}
            />
          </Row>
          <Row label={t('providers.imageCompression.quality')} detail={t('providers.imageCompression.qualityHint')}>
            <NumberInput
              className="w-28"
              label={t('providers.imageCompression.quality')}
              step={5}
              min={20}
              value={cfg.quality}
              onChange={(v) => {
                if (v !== null) update({ quality: v });
              }}
            />
          </Row>
          <Row label={t('providers.imageCompression.format')} detail={t('providers.imageCompression.formatHint')}>
            <Select
              className="w-60"
              value={cfg.format}
              onChange={(format) => update({ format: format as ImageCompressionFormat })}
              options={[
                { value: 'jpeg', label: t('providers.imageCompression.format.jpeg') },
                { value: 'webp', label: t('providers.imageCompression.format.webp') },
              ]}
            />
          </Row>
        </>
      )}
      {customized && (
        <div className="px-4 py-2">
          <Button
            size="sm"
            variant="plain"
            icon={<RotateCcw className="size-3.5" />}
            onClick={() => onChange(withImageCompression(settings, { ...COPILOT_IMAGE_COMPRESSION_DEFAULTS }))}
          >
            {t('providers.imageCompression.reset')}
          </Button>
        </div>
      )}
    </Group>
  );
}
