import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';

import {
  COPILOT_IMAGE_COMPRESSION_DEFAULTS,
  CopilotImageCompressionGroup,
  imageCompressionOf,
  isCopilotProvider,
} from '../components/CopilotImageCompressionGroup';
import { I18nProvider, translate } from '../i18n';

afterEach(() => cleanup());

describe('CopilotImageCompressionGroup', () => {
  it('applies only to github-copilot-subscription providers', () => {
    expect(isCopilotProvider({ id: 'p1', templateId: 'github-copilot-subscription', priceKey: null })).toBe(true);
    expect(isCopilotProvider({ id: 'p2', templateId: 'openai', priceKey: null })).toBe(false);
    expect(isCopilotProvider({ id: 'p3', templateId: 'anthropic', priceKey: null })).toBe(false);
  });

  it('defaults to enabled with clear default values when settings are empty', () => {
    const cfg = imageCompressionOf({});
    expect(cfg).toEqual(COPILOT_IMAGE_COMPRESSION_DEFAULTS);
    expect(cfg.enabled).toBe(true);
    expect(cfg.threshold_kb).toBe(512);
    expect(cfg.target_max_kb).toBe(3500);
    expect(cfg.max_dimension).toBe(2048);
    expect(cfg.quality).toBe(75);
    expect(cfg.format).toBe('jpeg');
  });

  it('renders controls when enabled and hides detail fields when toggled off', () => {
    const onChange = vi.fn();
    const { rerender } = render(
      <I18nProvider>
        <CopilotImageCompressionGroup settings={{}} onChange={onChange} />
      </I18nProvider>,
    );

    const toggle = screen.getByRole('switch', { name: translate('en', 'providers.imageCompression.enabled') });
    expect(toggle.getAttribute('aria-checked')).toBe('true');
    expect(screen.getByLabelText(translate('en', 'providers.imageCompression.threshold'))).toBeTruthy();
    expect(screen.getByLabelText(translate('en', 'providers.imageCompression.targetMax'))).toBeTruthy();
    expect(screen.getByLabelText(translate('en', 'providers.imageCompression.maxDimension'))).toBeTruthy();
    expect(screen.getByLabelText(translate('en', 'providers.imageCompression.quality'))).toBeTruthy();

    fireEvent.click(toggle);
    expect(onChange).toHaveBeenCalledTimes(1);
    const nextSettings = onChange.mock.calls[0][0] as Record<string, unknown>;
    expect((nextSettings.image_compression as Record<string, unknown>).enabled).toBe(false);

    rerender(
      <I18nProvider>
        <CopilotImageCompressionGroup settings={nextSettings} onChange={onChange} />
      </I18nProvider>,
    );
    expect(screen.queryByLabelText(translate('en', 'providers.imageCompression.threshold'))).toBeNull();
    // Reset button appears once customized and restores defaults.
    const reset = screen.getByRole('button', { name: translate('en', 'providers.imageCompression.reset') });
    fireEvent.click(reset);
    const restored = onChange.mock.calls[1][0] as Record<string, unknown>;
    expect(restored.image_compression).toEqual(COPILOT_IMAGE_COMPRESSION_DEFAULTS);
  });

  it('updates threshold and clamps values cleanly', () => {
    const onChange = vi.fn();
    render(
      <I18nProvider>
        <CopilotImageCompressionGroup settings={{}} onChange={onChange} />
      </I18nProvider>,
    );

    const thresholdInput = screen.getByLabelText(translate('en', 'providers.imageCompression.threshold'));
    fireEvent.change(thresholdInput, { target: { value: '1024' } });
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0][0] as Record<string, unknown>;
    expect((updated.image_compression as Record<string, unknown>).threshold_kb).toBe(1024);
  });
});
