import { PanelLeft } from 'lucide-react';
import type { ReactNode } from 'react';

import { useT } from '../../i18n';
import { isDesktop, isMac, modKey } from '../../shell/bridge';
import { cn } from '../../lib/cn';
import { Tooltip } from '../arc/tooltip/tooltip';
import { Button } from '../ui/controls';
import { TOOLBAR_RIGHT_RESERVE, useShellLayout } from './AppShell';

/** Left clearance for macOS traffic lights (x 20..74 + 12px gap) when the sidebar is completely hidden. */
const MAC_HIDDEN_SIDEBAR_LEFT = 86;

/**
 * A page: calm frameless toolbar (title + actions, drag region on desktop) and scrolling
 * content that softly fades under the toolbar.
 */
export function Page({
  title,
  subtitle,
  actions,
  leading,
  children,
  contentClassName,
}: {
  title: ReactNode;
  subtitle?: ReactNode;
  actions?: ReactNode;
  leading?: ReactNode;
  children: ReactNode;
  contentClassName?: string;
}) {
  const t = useT();
  const layout = useShellLayout();
  const toggleLabel = layout.sidebarMode === 'expanded' ? t('shell.collapseSidebar') : t('shell.expandSidebar');
  const clearTrafficLights = isDesktop && isMac && layout.sidebarMode === 'hidden';
  const sidebarHidden = layout.sidebarMode !== 'expanded';

  return (
    <div className="absolute inset-0 flex flex-col">
      <header
        className="drag chrome flex min-h-[52px] shrink-0 flex-wrap items-center gap-x-2 gap-y-2 py-2 pr-5 pl-3 transition-[padding-left] duration-200"
        style={{
          paddingLeft: clearTrafficLights ? MAC_HIDDEN_SIDEBAR_LEFT : undefined,
          paddingRight: TOOLBAR_RIGHT_RESERVE ? TOOLBAR_RIGHT_RESERVE + 16 : undefined,
        }}
      >
        <Tooltip side="bottom" content={`${toggleLabel}${isDesktop ? ` (${modKey}${isMac ? '⌥' : 'Alt+'}S)` : ''}`}>
          <Button
            variant="plain"
            icon={<PanelLeft className="size-4" />}
            aria-label={toggleLabel}
            aria-expanded={layout.sidebarMode === 'drawer' ? layout.drawerOpen : layout.sidebarMode === 'expanded'}
            onClick={layout.toggleSidebar}
          />
        </Tooltip>
        {leading}
        <div className="min-w-[min(100%,8rem)] flex-1">
          <h1 className="truncate text-[15px] leading-tight font-semibold tracking-[-0.015em]">{title}</h1>
          {subtitle && <div className="truncate text-[11px] text-[var(--text-secondary)]">{subtitle}</div>}
        </div>
        {actions && (
          <div className="ml-auto flex max-w-full flex-wrap items-center justify-end gap-2 [&>*]:max-w-full">{actions}</div>
        )}
      </header>
      <div
        className={cn(
          'scroll scroll-edge min-h-0 flex-1 pt-3 pb-10 pr-5',
          sidebarHidden ? 'pl-5' : 'pl-3',
          contentClassName,
        )}
      >
        {children}
      </div>
    </div>
  );
}
