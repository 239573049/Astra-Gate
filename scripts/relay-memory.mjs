// Compare two astra-server builds on macOS/Linux with Node 24:
//   node scripts/relay-memory.mjs /path/to/astra-server [--responses] [--escaped] [--parallel] [--footprint] [--waves N]
// --waves repeats the whole batch in the same process and prints one JSON record per batch.
// --responses translates Responses to Chat. The default passes Chat through.
// --escaped uses a first user message full of newlines and quotes to exercise fingerprinting.
// --footprint samples macOS physical footprint and its peak to that point (requires vmmap).
// Upload one prompt at a time (or all at once with --parallel), hold all replies, then drain them together.
// ps samples the relay alone. RSS includes runtime and pool pages, not just live objects.
import assert from 'node:assert/strict';
import { execFileSync, spawn } from 'node:child_process';
import { once } from 'node:events';
import { accessSync, constants, mkdtempSync, rmSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';
import { parseArgs } from 'node:util';

const { positionals, values } = parseArgs({
  options: {
    responses: { type: 'boolean' },
    escaped: { type: 'boolean' },
    parallel: { type: 'boolean' },
    footprint: { type: 'boolean' },
    waves: { type: 'string', default: '1' },
  },
  allowPositionals: true,
});
const waves = Number(values.waves);
assert.ok(Number.isSafeInteger(waves) && waves > 0, '--waves must be a positive integer');
const binary = resolve(positionals[0] ?? 'out/publish/astra-server');
accessSync(binary, constants.X_OK);
const translate = values.responses;
const streams = 16;
const history = values.escaped ? 'abcd\n "'.repeat(262144) : 'a'.repeat(2 * 1024 * 1024);
const pending = [];
const host = '127.0.0.1';
async function listen(server) {
  server.listen(0, host);
  await once(server, 'listening');
  return server.address().port;
}

const upstream = createServer(async (request, response) => {
  if (request.url === '/v1/models') {
    response.setHeader('content-type', 'application/json');
    return response.end(
      JSON.stringify({ data: [{ id: 'gpt-5', supported_endpoints: ['/chat/completions'] }] }),
    );
  }
  assert.ok(request.url.endsWith('/chat/completions'), request.url);
  let size = 0;
  for await (const chunk of request) size += chunk.length;
  response.writeHead(200, { 'content-type': 'text/event-stream' });
  response.write(': ready\n\n');
  const finish = () =>
    response.end(
      'data: {"choices":[{"index":0,"delta":{"content":"hello"},"finish_reason":"stop"}]}\n\ndata: [DONE]\n\n',
    );
  if (size >= history.length) pending.push(finish);
  else finish();
});

const upstreamPort = await listen(upstream);
const probe = createServer();
const port = await listen(probe);
await new Promise((done) => probe.close(done));
const home = mkdtempSync(join(tmpdir(), 'astra-memory-'));
const relay = spawn(
  binary,
  ['relay', '--provider', 'deepseek', '--base-url', 'http://' + host + ':' + upstreamPort],
  {
    env: {
      ...process.env,
      ASTRA_HOME: home,
      HOME: home,
      ASTRA_HOST: host,
      ASTRA_PORT: String(port),
      ASTRA_STRICT_PORT: 'true',
    },
    stdio: ['ignore', 'ignore', 'inherit'],
  },
);
const exited = once(relay, 'close');
const rss = () => Number(execFileSync('ps', ['-o', 'rss=', '-p', String(relay.pid)])) / 1024;
function footprint() {
  const map = execFileSync('vmmap', ['-summary', String(relay.pid)], { encoding: 'utf8' });
  const toMiB = (match) => {
    assert.ok(match, 'Missing physical footprint in vmmap');
    return Number(match[1]) * { K: 1 / 1024, M: 1, G: 1024 }[match[2]];
  };
  return {
    footprintMiB: toMiB(map.match(/^Physical footprint:\s+([\d.]+)([KMG])/m)),
    peakFootprintMiB: toMiB(map.match(/^Physical footprint \(peak\):\s+([\d.]+)([KMG])/m)),
  };
}
const base = 'http://' + host + ':' + port;
function encode(content) {
  const messages = [
    { role: 'user', content: values.escaped ? content : 'hi' },
    { role: 'assistant', content: values.escaped ? 'ok' : content },
    { role: 'user', content: 'go' },
  ];
  return JSON.stringify({
    model: 'gpt-5',
    stream: true,
    ...(translate
      ? { input: messages, metadata: { run: 'benchmark' } }
      : { stream_options: { include_usage: true }, messages }),
  });
}
async function chat(body) {
  const response = await fetch(base + (translate ? '/v1/responses' : '/v1/chat/completions'), {
    method: 'POST',
    headers: { authorization: 'Bearer local-memory-test', 'content-type': 'application/json' },
    body,
    signal: AbortSignal.timeout(30000),
  });
  assert.equal(response.status, 200);
  return response;
}

async function measure() {
  const warmMiB = rss();
  const responses = [];
  const sharedBody = values.parallel ? Buffer.from(encode(history)) : undefined;
  const start = performance.now();
  if (sharedBody)
    responses.push(...(await Promise.all(Array.from({ length: streams }, () => chat(sharedBody)))));
  else for (let i = 0; i < streams; i++) responses.push(await chat(encode(history)));
  const uploadMs = performance.now() - start;
  assert.equal(pending.length, streams);
  await sleep(250);
  const heldMiB = rss();
  const memory = values.footprint ? footprint() : {};
  for (const finish of pending.splice(0)) finish();
  for (const response of responses) {
    const text = await response.text();
    assert.match(text, /hello/);
    if (translate) {
      assert.match(text, /response\.completed/);
      assert.match(text, /"run":"benchmark"/);
    }
  }
  await sleep(300);
  return { warmMiB, heldMiB, ...memory, drainedMiB: rss(), uploadMs };
}

try {
  for (let tries = 0; ; tries++) {
    assert.ok(tries < 200 && relay.exitCode === null, 'Relay failed to start');
    try {
      const ready = await fetch(base + '/readyz', { signal: AbortSignal.timeout(2000) });
      await ready.text();
      if (ready.ok) break;
    } catch (error) {
      if (error.cause?.code !== 'ECONNREFUSED') throw error;
    }
    await sleep(50);
  }
  for (let i = 0; i < 40; i++) await (await chat(encode('hello'))).text();
  for (let wave = 1; wave <= waves; wave++) {
    const sample = await measure();
    console.log(JSON.stringify(waves > 1 ? { wave, ...sample } : sample));
  }
} finally {
  upstream.close();
  upstream.closeAllConnections();
  if (relay.exitCode === null) relay.kill();
  const timer = setTimeout(() => relay.kill('SIGKILL'), 5000);
  try {
    await exited;
  } finally {
    clearTimeout(timer);
    rmSync(home, { recursive: true, force: true });
  }
}
