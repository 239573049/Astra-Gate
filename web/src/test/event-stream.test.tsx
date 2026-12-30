import { act, cleanup, renderHook } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';

import * as api from '../api/client';
import { peekLiveRequest, useLiveRequestFeed, useLiveRequestList } from '../api/liveRequests';
import type { RequestSummary } from '../api/types';

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

it('preserves empty data, comments and mixed SSE delimiters at every chunk boundary', () => {
  const stream =
    ': ping\r\n\r\nevent: delta\r\ndata: 中文😀\r\ndata:\r\ndata: end\r\n\r\ndata:\r\rdata: 42\n\n';
  for (let size = 1; size <= stream.length; size++) {
    const parse = api.createSseParser();
    const messages = [];
    for (let i = 0; i < stream.length; i += size) {
      messages.push(...parse(stream.slice(i, i + size)), ...parse(''));
    }
    expect(messages).toEqual([
      { event: 'delta', data: '中文😀\n\nend' },
      { event: '', data: '' },
      { event: '', data: 42 },
    ]);
  }
});

it('joins a large JSON frame once and separates the next frame in the same read', () => {
  const parse = api.createSseParser();
  const chunk = 'x'.repeat(8192);
  parse('data: {"text":"');
  for (let i = 0; i < 128; i++) expect(parse(chunk)).toEqual([]);
  expect(parse('"}\r\n\r')).toEqual([]);
  const result = parse('\ndata: next\n\n');
  expect(result).toHaveLength(2);
  expect((result[0].data as { text: string }).text === chunk.repeat(128)).toBe(true);
  expect(result[1]).toEqual({ event: '', data: 'next' });
});

it('keeps the list stable on progress but refreshes it for attempts, stages and filter fields', async () => {
  const client = new QueryClient();
  vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible');
  let emit!: (message: api.SseMessage) => void;
  vi.spyOn(api, 'apiEventStream').mockImplementation((_path, send, signal) => {
    emit = send;
    return new Promise<void>((resolve) => signal?.addEventListener('abort', () => resolve()));
  });
  const { result, unmount } = renderHook(
    () => {
      useLiveRequestFeed(true);
      return useLiveRequestList();
    },
    {
      wrapper: ({ children }) => (
        <QueryClientProvider client={client}>{children}</QueryClientProvider>
      ),
    },
  );
  const attempt = { providerId: 'a', accountId: 'b', startMs: 0 };
  let row = { id: 'r', status: 'pending', attempts: [attempt] } as RequestSummary;
  const update = async (patch: Partial<RequestSummary>) => {
    row = { ...row, ...patch };
    await act(async () => emit({ event: '', data: { type: 'updated', request: row } }));
  };
  await update({});
  const initial = result.current;
  expect(initial[0]).toBe(row);
  await update({ totalOutputTokens: 42, attempts: [{ ...attempt, startMs: 1 }] });
  expect(result.current).toBe(initial);
  expect(peekLiveRequest(row.id)).toBe(row);
  for (const patch of [
    { attempts: [{ ...attempt, endMs: 50 }] },
    { attempts: [{ ...attempt, endMs: 50, status: 429 }] },
    { attempts: [attempt, attempt] },
    { stage: 'thinking' },
    { requestedModel: 'new-model' },
    { remote: true },
    { turnId: 'next-turn' },
  ]) {
    await update(patch);
    expect(result.current[0]).toBe(row);
  }
  unmount();
  expect(peekLiveRequest(row.id)).toBeUndefined();
  client.clear();
});
