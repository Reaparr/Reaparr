import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { readFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

const script = fileURLToPath(new URL('./discord-changelog.mjs', import.meta.url));
const dev = {
  tagName: 'v1.1.0-dev.1', isDraft: false, isPrerelease: true,
  url: 'https://github.com/Reaparr/Reaparr/releases/tag/v1.1.0-dev.1',
  body: '## Fixes\n\n* Preserve @everyone and <@123> without notifying anyone.',
};

async function post(release, { tag = release.tagName, status = 200, reply } = {}) {
  const requests = [];
  const server = createServer(async (req, res) => {
    const body = new Response(req, { headers: req.headers });
    const form = req.headers['content-type'].startsWith('multipart/') ? await body.formData() : null;
    const payload = form ? JSON.parse(form.get('payload_json')) : await body.json();
    const file = form?.get('files[0]');
    requests.push({ method: req.method, url: req.url, payload, file });
    res.writeHead(status, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify(reply ?? {
      id: '123456789', attachments: file ? [{ filename: file.name, size: file.size }] : [],
    }));
  });
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  try {
    const child = spawn(process.execPath, [script, tag], {
      env: { DISCORD_WEBHOOK: `http://127.0.0.1:${server.address().port}/hook?thread_id=1` },
    });
    let output = '';
    child.stdout.on('data', chunk => { output += chunk; });
    child.stderr.on('data', chunk => { output += chunk; });
    child.stdin.end(JSON.stringify(release));
    const [code] = await once(child, 'close');
    return { code, output, requests };
  } finally {
    server.close();
  }
}

async function checkDelivery(release, expected, attached) {
  const { code, output, requests } = await post(release);
  assert.equal(code, 0, output);
  assert.match(output, /message 123456789/);
  assert.equal(requests.length, 1);
  const [{ method, url, payload, file }] = requests;
  assert.equal(method, 'POST');
  assert.equal(url, '/hook?thread_id=1&wait=true');
  assert.deepEqual(payload.allowed_mentions, { parse: [] });
  const [embed] = payload.embeds;
  assert.equal(embed.url, release.url);
  assert.match(embed.title, release.isPrerelease ? /Development/ : /Stable/);
  if (attached) {
    assert.ok(embed.description.includes(release.url));
    assert.ok(embed.description.length <= 4096);
    assert.equal(file.name, `changelog-${release.tagName}.md`);
    assert.equal(file.type, 'text/markdown');
    assert.equal(await file.text(), expected);
  } else {
    assert.equal(file, undefined);
    assert.equal(embed.description, expected);
  }
}

test('short notes without installer tables stay inline up to the embed limit', async () => {
  const body = dev.body.padEnd(4096, 'x');
  await checkDelivery({ ...dev, body }, body, false);
});

test('one character over the limit sends a single complete UTF-8 attachment', async () => {
  const notes = '## Changes\n* café\n'.padEnd(4097, 'x');
  const body = '## Download Reaparr\n\n| Platform | Architecture | Download |\n\n### Portable downloads\n\n'
    + 'Phones can connect via a browser. See [Getting Started](https://www.reaparr.rocks/docs/getting-started).\n\n' + notes;
  await checkDelivery({ ...dev, body }, notes, true);
});

test('draft, mismatched tag and missing changelog never reach the webhook', async () => {
  for (const release of [{ ...dev, isDraft: true }, { ...dev, tagName: 'v1.0.0' }, { ...dev, body: ' ' }]) {
    const { code, requests } = await post(release, { tag: dev.tagName });
    assert.equal(code, 1);
    assert.equal(requests.length, 0);
  }
});

test('rejects HTTP errors, unconfirmed messages and missing attachments without resending', async () => {
  for (const options of [{ status: 429 }, { status: 204 }, { reply: {} }, { reply: { id: '123', attachments: [] } }]) {
    const { code, requests } = await post({ ...dev, body: 'x'.repeat(4097) }, options);
    assert.equal(code, 1);
    assert.equal(requests.length, 1);
  }
});

// Pass saved gh release view JSON files to exercise published payloads without a live webhook.
for (const path of process.argv.slice(2)) {
  const release = JSON.parse(readFileSync(path, 'utf8'));
  const start = release.body.indexOf(`# [${release.tagName.slice(1)}]`);
  assert.notEqual(start, -1);
  const notes = release.body.slice(start);
  test(`${release.tagName}: ${Buffer.byteLength(notes)} changelog bytes`, async () => {
    await checkDelivery(release, notes, notes.length > 4096);
  });
}
