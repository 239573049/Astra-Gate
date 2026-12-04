import { useQueryClient } from '@tanstack/react-query';
import { Globe } from 'lucide-react';
import { AnimatePresence, motion, type Transition } from 'motion/react';
import {
  createContext,
  Suspense,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useState,
} from 'react';
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router';

import { useHealth, usePluginsV2, useSettings, useTunnel } from '../../api/hooks';
import type { PluginV2Page } from '../../api/types';
import { ContributionsContext, useContributions } from '../../plugin-ui/contributions';
import { PluginNotifier, PluginPermissionRequests } from '../../plugin-ui/PluginsV2Panel';
import { Icon as PluginIcon } from '../../plugin-ui/render';
import { useI18n, useT } from '../../i18n';
import { cn } from '../../lib/cn';
import { useMediaQuery } from '../../lib/hooks';
import { isDesktop, isMac, platform } from '../../shell/bridge';
import { commandForKey, emitCommand, isEditable, useCommands } from '../../shell/commands';
import { CommandPalette, usePluginKeybindings } from '../../plugin-ui/palette';
import { systemActions } from '../../shell/systemActions';
import { AstraLogo } from '../AstraLogo';
import { TrayTitleSource } from '../tray/TrayTitleSource';
import { hasTrayPanel } from '../tray/useTrayBridge';
import { Button, Dot, Tile } from '../ui/controls';
import { useFeedback } from '../ui/overlays';
import { ConnectionBanner } from './ConnectionBanner';
import { NAV_GROUPS, NAV_PATHS } from './nav';

export const SIDEBAR_EXPANDED = 224;
/** Collapsed sidebar hides completely (0px) so the workspace expands to full width. */
export const SIDEBAR_COLLAPSED = 0;

const SIDEBAR_TRANSITION: Transition = { duration: 0.22, ease: [0.22, 1, 0.36, 1] };
const SIDEBAR_KEY = 'astra.sidebar';

type SidebarMode = 'expanded' | 'hidden' | 'drawer';

interface ShellLayout {
  sidebarMode: SidebarMode;
  sidebarWidth: number;
  drawerOpen: boolean;
  setDrawerOpen: (open: boolean) => void;
  /** Expanded ⇄ completely hidden (drawer open/close on narrow browser windows). */
  toggleSidebar: () => void;
  narrow: boolean;
}

const LayoutContext = createContext<ShellLayout | null>(null);

export function useShellLayout(): ShellLayout {
  const ctx = useContext(LayoutContext);
  if (!ctx) throw new Error('useShellLayout outside AppShell');
  return ctx;
}

function readSidebarPref(): boolean | null {
  try {
    const v = localStorage.getItem(SIDEBAR_KEY);
    return v === 'collapsed' ? true : v === 'expanded' ? false : null;
  } catch {
    return null;
  }
}

export function AppShell() {
  const navigate = useNavigate();
  const location = useLocation();
  const { locale } = useI18n();
  const contributions = usePluginsV2(locale).data?.contributions;
  const [paletteOpen, setPaletteOpen] = useState(false);
  // a plugin's keybinding runs its command unless the console already uses that key (the host wins, 05 §8)
  usePluginKeybindings(contributions, (e) => commandForKey(e, { desktop: isDesktop, mac: isMac }, isEditable(e.target)) !== null);
  const qc = useQueryClient();
  const narrow = useMediaQuery('(max-width: 767px)');
  const medium = useMediaQuery('(max-width: 1099px)');
  // null = no explicit choice yet: follow the window width (browser only).
  const [collapsedPref, setCollapsedPref] = useState<boolean | null>(readSidebarPref);
  const [drawerOpen, setDrawerOpen] = useState(false);

  const collapsed = collapsedPref ?? (!isDesktop && medium);
  const sidebarMode: SidebarMode =
    !isDesktop && narrow ? 'drawer' : collapsed ? 'hidden' : 'expanded';
  const sidebarWidth = sidebarMode === 'expanded' ? SIDEBAR_EXPANDED : SIDEBAR_COLLAPSED;

  useEffect(() => setDrawerOpen(false), [location.pathname]);

  const toggleSidebar = useCallback(() => {
    if (sidebarMode === 'drawer') {
      setDrawerOpen((o) => !o);
      return;
    }
    const next = !collapsed;
    setCollapsedPref(next);
    try {
      localStorage.setItem(SIDEBAR_KEY, next ? 'collapsed' : 'expanded');
    } catch {
      // ignore
    }
  }, [sidebarMode, collapsed]);

  useCommands(
    useCallback(
      (cmd) => {
        if (cmd.startsWith('nav:')) {
          navigate(NAV_PATHS[cmd.slice(4) as keyof typeof NAV_PATHS]);
          return;
        }
        switch (cmd) {
          case 'toggle-sidebar':
            toggleSidebar();
            return;
          case 'palette':
            setPaletteOpen(true);
            return;
          case 'settings:tray':
            navigate('/settings/tray');
            return;
          case 'refresh':
            void qc.invalidateQueries();
            return;
          case 'new-provider':
            if (!location.pathname.startsWith('/providers')) navigate('/providers?new=1');
            else emitCommand(cmd);
            return;
          default:
            emitCommand(cmd);
        }
      },
      [navigate, qc, toggleSidebar, location.pathname],
    ),
  );

  const layout = useMemo<ShellLayout>(
    () => ({
      sidebarMode,
      sidebarWidth,
      drawerOpen,
      setDrawerOpen,
      toggleSidebar,
      narrow: !isDesktop && narrow,
    }),
    [sidebarMode, sidebarWidth, drawerOpen, toggleSidebar, narrow],
  );

  return (
    <ContributionsContext.Provider value={contributions}>
      <CommandPalette open={paletteOpen} onOpenChange={setPaletteOpen} contributions={contributions} />
      <LayoutContext.Provider value={layout}>
        <div className="wallpaper relative h-full overflow-hidden">
          {/* The menu-bar title is reported from here until the tray panel window has been created. */}
          {hasTrayPanel() && <TrayTitleSource />}
          {sidebarMode !== 'drawer' && <Sidebar hidden={sidebarMode === 'hidden'} />}
          <AnimatePresence>
            {sidebarMode === 'drawer' && drawerOpen && (
              <>
                <motion.div
                  className="fixed inset-0 z-30 bg-black/25"
                  initial={{ opacity: 0 }}
                  animate={{ opacity: 1 }}
                  exit={{ opacity: 0 }}
                  onClick={() => setDrawerOpen(false)}
                />
                <motion.div
                  className="fixed inset-y-0 left-0 z-40 shadow-[var(--shadow-floating)]"
                  style={{ width: SIDEBAR_EXPANDED }}
                  initial={{ x: -SIDEBAR_EXPANDED }}
                  animate={{ x: 0 }}
                  exit={{ x: -SIDEBAR_EXPANDED }}
                  transition={SIDEBAR_TRANSITION}
                >
                  <Sidebar hidden={false} drawer />
                </motion.div>
              </>
            )}
          </AnimatePresence>
          {/* The content area starts to the right of the sidebar, expanding cleanly to left: 0 when hidden. */}
          <motion.main
            className="absolute inset-y-0 right-0 flex flex-col"
            initial={false}
            animate={{ left: sidebarWidth }}
            transition={SIDEBAR_TRANSITION}
          >
            <ConnectionBanner />
            <PluginPermissionRequests />
            <PluginNotifier enabled={!location.pathname.startsWith('/tray')} />
            <div className="relative min-h-0 flex-1">
              {/* Pages are lazy chunks (App.tsx): the shell stays up while one loads. */}
              <Suspense fallback={null}>
                <Outlet />
              </Suspense>
            </div>
          </motion.main>
        </div>
      </LayoutContext.Provider>
    </ContributionsContext.Provider>
  );
}

function Sidebar({ hidden, drawer = false }: { hidden: boolean; drawer?: boolean }) {
  const t = useT();
  // Traffic lights live inside the sidebar header on macOS desktop; elsewhere this row shows the logo.
  const trafficLights = isDesktop && isMac;
  const hiddenNav = useSettings().data?.hiddenNav ?? [];
  const groups = NAV_GROUPS.map((g) => ({
    ...g,
    items: g.items.filter((item) => !hiddenNav.includes(item.id)),
  })).filter((g) => g.items.length > 0);
  // v2 plugins' pages (ui.pages): under the group their manifest names; tools / plugins get a group of their own
  const pluginPages = useContributions()?.pages ?? [];
  const pagesIn = (nav: PluginV2Page['nav'][]) => pluginPages.filter((p) => nav.includes(p.nav));
  const groupNav = (title?: string): PluginV2Page['nav'][] =>
    title === undefined
      ? ['overview']
      : title === 'nav.group.config'
        ? ['gateway']
        : title === 'nav.group.resources'
          ? ['resources']
          : [];
  const extra = pagesIn(['tools', 'plugins']);

  return (
    <motion.nav
      aria-label="Astra"
      aria-hidden={hidden || undefined}
      className={cn(
        'chrome absolute inset-y-0 left-0 z-20 flex flex-col overflow-hidden bg-[var(--canvas)]',
        drawer && 'border-r border-[var(--border)]',
        hidden && 'pointer-events-none',
      )}
      initial={false}
      animate={{ width: hidden ? 0 : SIDEBAR_EXPANDED, opacity: hidden ? 0 : 1 }}
      transition={SIDEBAR_TRANSITION}
    >
      <div className="flex h-full flex-col" style={{ width: SIDEBAR_EXPANDED }}>
        <div className="drag flex h-[52px] shrink-0 items-center gap-2.5 px-4">
          {!trafficLights && (
            <>
              <AstraLogo className="size-6 shrink-0 rounded-[6px]" />
              <span className="truncate text-[14px] font-semibold tracking-[-0.015em]">Astra</span>
            </>
          )}
        </div>
        <div className="scroll min-h-0 flex-1 overflow-x-hidden px-3 pb-2">
          {groups.map((g, gi) => (
            <div key={gi} className={gi > 0 ? 'mt-3' : undefined}>
              {g.title && (
                <div className="px-2.5 pt-1 pb-1 text-[11px] font-medium text-[var(--text-muted)]">
                  {t(g.title)}
                </div>
              )}
              {g.items.map((item) => (
                <NavLink
                  key={item.id}
                  to={item.path}
                  end={item.path === '/'}
                  tabIndex={hidden ? -1 : undefined}
                  aria-label={t(item.label)}
                  className={({ isActive }) =>
                    cn(
                      'relative my-px flex h-8 items-center gap-2.5 rounded-[9px] px-2.5 text-[13px] transition-colors',
                      isActive
                        ? 'font-medium text-[var(--foreground)]'
                        : 'text-[var(--text-secondary)] hover:bg-[var(--surface-muted)] hover:text-[var(--foreground)]',
                    )
                  }
                >
                  {({ isActive }) => (
                    <>
                      {isActive && (
                        <motion.span
                          layoutId="sidebar-selection"
                          transition={{ type: 'spring', stiffness: 440, damping: 36 }}
                          className="absolute inset-0 rounded-[9px] bg-[var(--nav-active-bg)] shadow-[var(--nav-active-shadow)]"
                        />
                      )}
                      <Tile size={18} className={cn('relative', isActive ? 'text-[var(--accent)]' : 'text-current opacity-80')}>
                        {item.icon}
                      </Tile>
                      <span className="relative truncate whitespace-nowrap">{t(item.label)}</span>
                    </>
                  )}
                </NavLink>
              ))}
              {pagesIn(groupNav(g.title)).map((p) => (
                <PluginNavLink key={p.plugin + p.id} page={p} hidden={hidden} />
              ))}
            </div>
          ))}
          {extra.length > 0 && (
            <div className="mt-3">
              <div className="px-2.5 pt-1 pb-1 text-[11px] font-medium text-[var(--text-muted)]">
                {t('nav.group.pluginPages')}
              </div>
              {extra.map((p) => (
                <PluginNavLink key={p.plugin + p.id} page={p} hidden={hidden} />
              ))}
            </div>
          )}
        </div>
        <ServiceStatus hidden={hidden} />
      </div>
    </motion.nav>
  );
}

function PluginNavLink({ page, hidden }: { page: PluginV2Page; hidden: boolean }) {
  return (
    <NavLink
      to={`/plugins/v2/${encodeURIComponent(page.plugin)}/${encodeURIComponent(page.id)}`}
      tabIndex={hidden ? -1 : undefined}
      aria-label={page.title}
      className={({ isActive }) =>
        cn(
          'relative my-px flex h-8 items-center gap-2.5 rounded-[9px] px-2.5 text-[13px] transition-colors',
          isActive
            ? 'bg-[var(--nav-active-bg)] font-medium text-[var(--foreground)] shadow-[var(--nav-active-shadow)]'
            : 'text-[var(--text-secondary)] hover:bg-[var(--surface-muted)] hover:text-[var(--foreground)]',
        )
      }
    >
      {({ isActive }) => (
        <>
          <Tile size={18} className={cn('relative', isActive ? 'text-[var(--accent)]' : 'text-current opacity-80')}>
            <PluginIcon name={page.icon ?? 'puzzle'} className="size-4" />
          </Tile>
          <span className="relative truncate whitespace-nowrap">{page.title}</span>
        </>
      )}
    </NavLink>
  );
}

const DISCORD_URL = 'https://discord.gg/Qf6Jv4Rthe';
const GITHUB_URL = 'https://github.com/239573049/Astra-Gate';

function DiscordIcon({ className }: { className?: string }) {
  return (
    <svg viewBox="0 0 24 24" fill="currentColor" className={className} aria-hidden>
      <path d="M20.32 4.37A19.8 19.8 0 0 0 15.43 2.85a.07.07 0 0 0-.08.04c-.21.38-.44.87-.6 1.26a18.3 18.3 0 0 0-5.5 0 12.6 12.6 0 0 0-.62-1.26.08.08 0 0 0-.08-.04A19.74 19.74 0 0 0 3.67 4.37a.07.07 0 0 0-.03.03C.53 9.05-.32 13.58.1 18.06a.08.08 0 0 0 .03.06 19.9 19.9 0 0 0 5.99 3.03.08.08 0 0 0 .08-.03c.46-.63.87-1.3 1.23-2a.08.08 0 0 0-.04-.1 13.1 13.1 0 0 1-1.87-.9.08.08 0 0 1 0-.13c.13-.09.25-.19.37-.29a.07.07 0 0 1 .08-.01c3.93 1.8 8.18 1.8 12.06 0a.07.07 0 0 1 .08.01c.12.1.24.2.37.29a.08.08 0 0 1 0 .13c-.6.35-1.22.65-1.87.9a.08.08 0 0 0-.04.1c.36.7.77 1.37 1.23 2a.08.08 0 0 0 .08.03 19.84 19.84 0 0 0 6-3.03.08.08 0 0 0 .03-.05c.5-5.18-.84-9.67-3.55-13.66a.06.06 0 0 0-.03-.03ZM8.02 15.33c-1.18 0-2.16-1.09-2.16-2.42s.96-2.42 2.16-2.42c1.21 0 2.18 1.1 2.16 2.42 0 1.33-.96 2.42-2.16 2.42Zm7.97 0c-1.18 0-2.16-1.09-2.16-2.42s.95-2.42 2.16-2.42c1.21 0 2.18 1.1 2.16 2.42 0 1.33-.95 2.42-2.16 2.42Z" />
    </svg>
  );
}

function GithubIcon({ className }: { className?: string }) {
  return (
    <svg viewBox="0 0 24 24" fill="currentColor" className={className} aria-hidden>
      <path d="M12 .5C5.65.5.5 5.65.5 12c0 5.08 3.29 9.39 7.86 10.91.58.1.79-.25.79-.56v-2c-3.2.7-3.87-1.37-3.87-1.37-.52-1.33-1.28-1.69-1.28-1.69-1.04-.71.08-.7.08-.7 1.15.08 1.76 1.18 1.76 1.18 1.02 1.76 2.69 1.25 3.35.96.1-.74.4-1.25.73-1.54-2.55-.29-5.24-1.28-5.24-5.69 0-1.26.45-2.28 1.18-3.09-.12-.29-.51-1.46.11-3.05 0 0 .97-.31 3.17 1.18a11 11 0 0 1 5.77 0c2.2-1.49 3.17-1.18 3.17-1.18.62 1.59.23 2.76.11 3.05.74.81 1.18 1.83 1.18 3.09 0 4.42-2.69 5.39-5.25 5.68.41.36.78 1.06.78 2.14v3.17c0 .31.21.67.8.56A11.5 11.5 0 0 0 23.5 12C23.5 5.65 18.35.5 12 .5Z" />
    </svg>
  );
}

const EXTERNAL_LINKS = [
  { href: GITHUB_URL, labelKey: 'shell.github', Icon: GithubIcon },
  { href: DISCORD_URL, labelKey: 'shell.discord', Icon: DiscordIcon },
] as const;

function ServiceStatus({ hidden }: { hidden: boolean }) {
  const t = useT();
  const health = useHealth();
  const settings = useSettings();
  const up = health.isSuccess && !health.isError;
  const tunnel = useTunnel(up);
  const { toast } = useFeedback();
  const [starting, setStarting] = useState(false);
  // Always visible while the gateway is open to the internet, so it is never left on by accident.
  const remoteOn = up && tunnel.data?.enabled === true;
  const address = settings.data?.gatewayBaseUrl?.replace(/^https?:\/\//, '');
  const status = up
    ? t('shell.running')
    : health.isLoading
      ? t('shell.connecting')
      : t('shell.disconnected');

  const start = async () => {
    setStarting(true);
    const r = await systemActions.startService();
    setStarting(false);
    if (r && !r.ok) toast(r.error || t('shell.startFailed'), 'error');
    void health.refetch();
  };

  return (
    <div className="relative mx-3 mb-3 mt-1 shrink-0">
      <div className="rounded-[12px] border border-[var(--card-border)] bg-[var(--surface)] px-3 py-2 text-[11px] whitespace-nowrap text-[var(--text-secondary)] shadow-[var(--card-shadow)]">
        <div className="flex items-center gap-2">
          <div className="min-w-0 flex-1">
            <div className="flex items-center gap-1.5">
              <Dot tone={up ? 'green' : health.isLoading ? 'neutral' : 'red'} />
              <span className="truncate font-medium text-[var(--foreground)]">{status}</span>
            </div>
            {up && address && (
              <div className="mt-0.5 truncate font-mono text-[10.5px] text-[var(--text-muted)] selectable">
                {address}
              </div>
            )}
            {remoteOn && (
              <NavLink
                to="/settings/remote"
                tabIndex={hidden ? -1 : undefined}
                className="mt-1 flex items-center gap-1 text-[var(--accent)] hover:underline"
              >
                <Globe className="size-3 shrink-0" />
                <span className="truncate">{t('shell.remoteOn')}</span>
              </NavLink>
            )}
          </div>
          <div className="-my-1 -mr-1 flex shrink-0 flex-col">
            {EXTERNAL_LINKS.map(({ href, labelKey, Icon }) => (
              <a
                key={href}
                href={href}
                target="_blank"
                rel="noreferrer"
                tabIndex={hidden ? -1 : undefined}
                title={t(labelKey)}
                aria-label={t(labelKey)}
                className="grid size-7 place-items-center rounded-md text-[var(--text-muted)] transition-colors hover:text-[var(--foreground)]"
              >
                <Icon className="size-[17px]" />
              </a>
            ))}
          </div>
        </div>
        {!up && !health.isLoading && isDesktop && (
          <Button
            size="sm"
            variant="primary"
            className="mt-1.5 w-full"
            loading={starting}
            onClick={() => void start()}
          >
            {t('shell.startService')}
          </Button>
        )}
      </div>
    </div>
  );
}

/** Right padding the toolbar keeps free for the Windows caption buttons (titleBarOverlay). */
export const TOOLBAR_RIGHT_RESERVE = isDesktop && platform === 'win32' ? 140 : 0;
