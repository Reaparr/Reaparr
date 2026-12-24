import { readFileSync } from 'node:fs';

const { tagName, isDraft, isPrerelease, url, body } = JSON.parse(readFileSync(0, 'utf8'));
if (!tagName || tagName !== process.argv[2] || isDraft !== false) {
  throw new Error('Expected a published release matching the requested tag.');
}

// release-notes.mjs prepends installer and portable tables through the Getting Started paragraph.
let notes = body;
if (body.startsWith('## Download Reaparr')) {
  const end = /^Phones can connect .*\[Getting Started\].*\r?\n\r?\n/m.exec(body);
  if (!end) throw new Error('Could not identify the end of the generated download section.');
  notes = body.slice(end.index + end[0].length);
}
if (!notes.trim()) throw new Error('The published changelog is empty.');

const attach = notes.length > 4096;
const payload = {
  username: 'Reaparr',
  avatar_url: 'https://raw.githubusercontent.com/Reaparr/Reaparr/refs/heads/dev/export/reaparr/logo/reaparr-full-1024.png',
  allowed_mentions: { parse: [] },
  embeds: [{
    title: `📝 ${isPrerelease ? 'Development' : 'Stable'} Release Changelog - ${tagName.replace(/^v/, '')}`,
    color: isPrerelease ? 0xff8c00 : 0xff0000,
    url,
    description: attach ? `[View the release on GitHub](${url}). The full changelog is attached.` : notes,
  }],
};

const filename = `changelog-${tagName}.md`;
const request = { method: 'POST', redirect: 'error' };
if (attach) {
  request.body = new FormData();
  request.body.set('payload_json', JSON.stringify(payload));
  request.body.set('files[0]', new Blob([notes], { type: 'text/markdown' }), filename);
} else {
  request.headers = { 'Content-Type': 'application/json' };
  request.body = JSON.stringify(payload);
}

if (!URL.canParse(process.env.DISCORD_WEBHOOK)) throw new Error('Missing or invalid Discord webhook.');
const webhook = new URL(process.env.DISCORD_WEBHOOK);
webhook.searchParams.set('wait', 'true');
const response = await fetch(webhook, request);
if (response.status !== 200) throw new Error(`Discord did not confirm delivery (HTTP ${response.status}).`);
const message = await response.json();
if (!message.id) throw new Error('Discord did not return a message ID.');
if (attach && !message.attachments?.some(file => file.filename === filename && file.size === Buffer.byteLength(notes))) {
  throw new Error(`Discord message ${message.id} did not confirm the complete attachment.`);
}
console.log(`Discord confirmed changelog for ${tagName}: message ${message.id} (${attach ? filename : 'inline'}).`);
