import { afterEach, describe, expect, it, vi } from 'vitest';

describe('cli entry', () => {
  afterEach(() => {
    vi.restoreAllMocks();
    vi.resetModules();
  });

  it('registers every command without a name clash and prints help', async () => {
    const out: string[] = [];
    vi.spyOn(process.stdout, 'write').mockImplementation((chunk) => {
      out.push(String(chunk));
      return true;
    });
    vi.spyOn(process, 'exit').mockImplementation((() => undefined) as never);
    const argv = process.argv;
    process.argv = ['node', 'astra', 'plugin', '--help'];
    try {
      await import('../src/index');
    } finally {
      process.argv = argv;
    }
    const help = out.join('');
    expect(help).toContain('upgrade [options] [name]');
    expect(help).toContain('update|up [name]');
  });
});
