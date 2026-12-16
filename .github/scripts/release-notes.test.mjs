import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

const script = fileURLToPath(new URL('./release-notes.mjs', import.meta.url));
const repository = 'Reaparr/Reaparr';
const changelog = '## Changes\n\n* Keep [the original notes](https://example.com/changes).\n\n';
const stableInstallers = [
  'Reaparr-win-x64-stable-Setup.exe',
  'Reaparr-win-arm64-stable-Setup.exe',
  'Reaparr-osx-arm64-stable-Setup.pkg',
  'Reaparr-osx-x64-stable-Setup.pkg',
  'Reaparr-linux-x64-stable.AppImage',
  'Reaparr-linux-arm64-stable.AppImage',
];
const devInstallers = stableInstallers.map(name => name.replace('-stable', '-dev'));

function render(tag, channel, names, { isDraft = true, expectedTag = tag } = {}) {
  return spawnSync(process.execPath, [script, repository, expectedTag, channel], {
    encoding: 'utf8',
    input: JSON.stringify({
      tagName: tag,
      isDraft,
      body: changelog,
      assets: names.map(name => ({ name, state: 'uploaded' })),
    }),
  });
}

function assertNotes(notes, tag, installers, portable = []) {
  const [downloads, originalBody] = notes.split(/(?=^## Changes$)/m);
  assert.equal(originalBody, changelog);
  assert.match(downloads, /^## Download Reaparr\n\n\| Platform \| Architecture \| Download \|/);
  const [main, portableSection] = downloads.split('### Portable downloads\n\n');
  const downloadLinks = section => [...section.matchAll(/\[([^\]]+)\]\(([^)]+\/releases\/download\/[^)]+)\)/g)]
    .map(([, name, url]) => [name, url]);
  const expectedLinks = names => names.map(name => [name, `https://github.com/${repository}/releases/download/${tag}/${name}`]);
  assert.deepEqual(downloadLinks(main), expectedLinks(installers));
  if (portable.length) {
    assert.deepEqual(downloadLinks(portableSection), expectedLinks(portable));
  } else {
    assert.equal(portableSection, undefined);
  }
  assert.doesNotMatch(downloads, /releases\.latest|releases\/latest|releases\.[\w-]+\.json|\.nupkg|\.sha256/);
  for (const path of ['installation/docker', 'installation/unraid', 'installation/synology', 'getting-started']) {
    assert.ok(downloads.includes(`](https://www.reaparr.rocks/docs/${path}?utm_source=github&utm_medium=referral&utm_campaign=release_notes&utm_content=${path.split('/').pop()})`));
  }
}

test('stable notes show the uploaded installers and list portable downloads separately', () => {
  const tag = 'v0.40.0';
  const portable = ['Reaparr-win-x64-stable-Portable.zip', 'Reaparr-osx-arm64-stable-Portable.zip'];
  const { status, stdout, stderr } = render(tag, 'stable', [
    ...stableInstallers, ...portable, 'releases.win-x64-stable.json',
    'Reaparr-0.40.0-win-x64-stable-full.nupkg', 'Reaparr-win-x64-stable-Setup.exe.sha256',
  ]);
  assert.equal(status, 0, stderr);
  assertNotes(stdout, tag, stableInstallers, portable);
  assert.match(stdout, /^\| macOS \| Apple silicon \| \[Reaparr-osx-arm64-stable-Setup\.pkg\]/m);
  assert.match(stdout, /^\| macOS \| Intel \| \[Reaparr-osx-x64-stable-Setup\.pkg\]/m);
});

test('dev notes link to the prerelease and omit an unavailable optional macOS portable archive', () => {
  const tag = 'v0.41.0-dev.10';
  const portable = ['Reaparr-osx-x64-dev-Portable.zip'];
  const { status, stdout, stderr } = render(tag, 'dev', [
    ...devInstallers, ...portable, 'Reaparr-osx-arm64-stable-Portable.zip',
    'Reaparr-0.41.0-dev.10-osx-arm64-dev-full.nupkg', 'releases.osx-arm64-dev.json',
  ]);
  assert.equal(status, 0, stderr);
  assertNotes(stdout, tag, devInstallers, portable);
});

test('a missing expected installer is omitted and fails verification even with updater assets for that RID', () => {
  const tag = 'v0.41.0-dev.10';
  const installers = devInstallers.slice(0, -1);
  const { status, stdout, stderr } = render(tag, 'dev', [
    ...installers, 'Reaparr-linux-arm64-stable.AppImage',
    'Reaparr-0.41.0-dev.10-linux-arm64-dev-full.nupkg', 'releases.linux-arm64-dev.json',
  ]);
  assert.equal(status, 1);
  assert.match(stderr, /missing the desktop installer for linux-arm64: Reaparr-linux-arm64-dev\.AppImage/);
  assertNotes(stdout, tag, installers);
});

test('a different tag or an already published release cannot generate replacement notes', () => {
  for (const options of [{ expectedTag: 'v0.41.1' }, { isDraft: false }]) {
    const { status, stdout, stderr } = render('v0.40.0', 'stable', stableInstallers, options);
    assert.equal(status, 1);
    assert.equal(stdout, '');
    assert.match(stderr, /Expected a draft release/);
  }
});
