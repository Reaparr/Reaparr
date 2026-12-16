import { readFileSync } from 'node:fs';

const [repository, expectedTag, channel] = process.argv.slice(2);
const { tagName, isDraft, body, assets } = JSON.parse(readFileSync(0, 'utf8'));

if (tagName !== expectedTag || !isDraft) {
  console.error(`::error::Expected a draft release for ${expectedTag}, got ${tagName}.`);
  process.exit(1);
}

// Velopack names installers and portable archives after the pack ID and channel.
const platforms = [
  ['Windows', 'x64', 'win-x64', '-Setup.exe'],
  ['Windows', 'ARM64', 'win-arm64', '-Setup.exe'],
  ['macOS', 'Apple silicon', 'osx-arm64', '-Setup.pkg'],
  ['macOS', 'Intel', 'osx-x64', '-Setup.pkg'],
  ['Linux', 'x64', 'linux-x64', '.AppImage'],
  ['Linux', 'ARM64', 'linux-arm64', '.AppImage'],
];
const uploaded = new Set(assets.filter(asset => asset.state === 'uploaded').map(asset => asset.name));
const downloadBase = `https://github.com/${repository}/releases/download/${encodeURIComponent(tagName)}`;
const row = (platform, architecture, name) => `| ${platform} | ${architecture} | [${name}](${downloadBase}/${encodeURIComponent(name)}) |`;
const installers = [];
const portable = [];
for (const [platform, architecture, rid, installerSuffix] of platforms) {
  const prefix = `Reaparr-${rid}-${channel}`;
  const installer = `${prefix}${installerSuffix}`;
  if (uploaded.has(installer)) {
    installers.push(row(platform, architecture, installer));
  } else {
    console.error(`::error::Release ${tagName} is missing the desktop installer for ${rid}: ${installer}`);
    process.exitCode = 1;
  }

  const archive = `${prefix}-Portable.zip`;
  if (uploaded.has(archive)) portable.push(row(platform, architecture, archive));
}

const table = rows => ['| Platform | Architecture | Download |', '| --- | --- | --- |', ...rows].join('\n');
const docs = path => `https://www.reaparr.rocks/docs/${path}?utm_source=github&utm_medium=referral&utm_campaign=release_notes&utm_content=${path.split('/').pop()}`;
const sections = [
  '## Download Reaparr',
  table(installers),
  ...(portable.length ? ['### Portable downloads', table(portable)] : []),
  `Installation guides: [Docker](${docs('installation/docker')}) · [Unraid](${docs('installation/unraid')}) · [Synology](${docs('installation/synology')}).`,
  `Phones can connect to a running Reaparr instance in a browser, but don’t run Reaparr themselves. See [Getting Started](${docs('getting-started')}).`,
];
process.stdout.write(`${sections.join('\n\n')}\n\n${body}`);
