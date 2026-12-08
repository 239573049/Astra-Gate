import { spawn } from 'node:child_process';

// A missing opener (xdg-open on a headless box) is reported as an async 'error' event,
// which try/catch cannot see; without a listener it crashes the CLI.
function launch(command: string, args: string[], extra: { windowsHide?: boolean } = {}): void {
  const child = spawn(command, args, { detached: true, stdio: 'ignore', ...extra });
  child.on('error', () => {});
  child.unref();
}

export function openInBrowser(url: string, platform: string = process.platform): void {
  try {
    if (platform === 'darwin') {
      launch('open', [url]);
      return;
    }
    if (platform === 'win32') {
      launch('rundll32', ['url.dll,FileProtocolHandler', url], { windowsHide: true });
      return;
    }
    launch('xdg-open', [url]);
  } catch {
    // Nothing worked — the URL is printed anyway by the caller.
  }
}
