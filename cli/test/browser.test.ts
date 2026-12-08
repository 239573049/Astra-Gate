import { EventEmitter } from 'node:events';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const spawnMock = vi.hoisted(() => vi.fn());
vi.mock('node:child_process', () => ({ spawn: spawnMock }));

import { openInBrowser } from '../src/lib/browser.js';

// A child whose binary is missing reports ENOENT as an async 'error' event, not a throw.
// An EventEmitter with no 'error' listener throws on emit, which is what crashes the CLI.
function fakeChild() {
  const child = Object.assign(new EventEmitter(), { unref: vi.fn() });
  spawnMock.mockReturnValue(child);
  return child;
}

describe('openInBrowser', () => {
  beforeEach(() => spawnMock.mockReset());

  it.each([
    ['linux', 'xdg-open'],
    ['darwin', 'open'],
    ['win32', 'rundll32'],
  ])('launches %s with %s', (platform, bin) => {
    fakeChild();
    openInBrowser('http://127.0.0.1:1', platform);
    expect(spawnMock.mock.calls[0]?.[0]).toBe(bin);
  });

  it.each(['linux', 'darwin', 'win32'])('does not crash when the opener binary is missing (%s)', (platform) => {
    const child = fakeChild();
    openInBrowser('http://127.0.0.1:1', platform);
    const err = Object.assign(new Error('spawn xdg-open ENOENT'), { code: 'ENOENT' });
    expect(() => child.emit('error', err)).not.toThrow();
  });
});
