import { readdir, readFile, stat } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const defaultRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const exists = async file => stat(file).then(() => true, () => false);
function scalar(value) {
  const text = value?.trim() ?? '';
  if (text.startsWith('"')) {
    const quoted = text.match(/^"(?:[^"\\]|\\.)*"(?=\s+#|$)/)?.[0];
    if (!quoted) return '';
    try { return JSON.parse(quoted); } catch { return ''; }
  }
  if (text.startsWith("'")) return text.match(/^'((?:[^']|'')*)'(?=\s+#|$)/)?.[1].replaceAll("''", "'") ?? '';
  return text.replace(/(?:^|\s+)#.*$/, '');
}

const frontmatter = text => {
  const match = text.match(/^---\r?\n([\s\S]*?)\r?\n---(?:\r?\n|$)/);
  if (!match) return null;
  const name = scalar(match[1].match(/^name:[ \t]*(.*)$/m)?.[1]);
  const field = match[1].match(/^description:[ \t]*(.*)((?:\r?\n(?:[ \t]+.*|(?=\r?\n)))*)/m);
  const description = /^[>|][+\d-]*(?:\s+#.*)?\s*$/.test(field?.[1])
    ? field[2].trim().replace(/\s+/g, ' ')
    : scalar(field?.[1]).trim();
  return { name, header: match[1], description };
};

function workflowCommands(text) {
  const commands = [];
  let steps = -1, stepKey = -1, block = -1;
  for (const line of text.split(/\r?\n/)) {
    const content = line.trimStart();
    if (!content || content.startsWith('#')) continue;
    const indent = line.length - content.length;
    if (block >= 0 && indent > block) {
      commands.push(content.trimEnd());
      continue;
    }
    block = -1;
    if (/^steps:\s*(?:&[\w-]+\s*)?(?:#.*)?$/.test(content)) {
      steps = indent;
      stepKey = -1;
      continue;
    }
    const prefix = content.match(/^-\s+/)?.[0] ?? '';
    if (indent < steps || (indent === steps && !prefix)) steps = -1;
    if (steps < 0) continue;
    if (prefix && (stepKey < 0 || indent < stepKey)) stepKey = indent + prefix.length;
    if (indent + prefix.length !== stepKey) continue;
    const run = content.slice(prefix.length).match(/^run:\s+(.*)$/)?.[1];
    if (!run) continue;
    if (/^[|>]/.test(run)) block = stepKey;
    else commands.push(scalar(run));
  }
  return commands;
}

export async function checkSkillIntegrity(root = defaultRoot) {
  const errors = [];
  const warnings = [];
  const skillsDir = path.join(root, '.skillshare/skills');
  const entries = await readdir(skillsDir, { withFileTypes: true });
  const skills = new Map();
  const docs = [];
  const owners = new Map();
  for (const file of ['AGENTS.md', '.skillshare/evaluations.md']) docs.push([file, await readFile(path.join(root, file), 'utf8')]);
  for (const entry of entries.filter(item => item.isDirectory())) {
    const folder = entry.name;
    const files = await readdir(path.join(skillsDir, folder));
    if (!files.includes('SKILL.md')) errors.push(`${folder}: missing SKILL.md`);
    for (const file of files.filter(name => name.endsWith('.md'))) {
      const fullPath = path.join(skillsDir, folder, file);
      const content = await readFile(fullPath, 'utf8');
      docs.push([path.relative(root, fullPath), content]);
      if (file === 'SKILL.md') {
        const parsed = frontmatter(content);
        if (!parsed?.description) errors.push(`${fullPath}: missing frontmatter description`);
        const triggers = parsed?.header.match(/^[ \t]*triggers:\s*\n((?:[ \t]+- [^\n]+\n?)+)/m)?.[1] ?? '';
        for (const value of [parsed?.description, ...triggers.split('\n')].filter(Boolean)) {
          const key = value.trim().toLowerCase();
          if (owners.has(key) && owners.get(key) !== folder) warnings.push(`possible ownership overlap: ${owners.get(key)} / ${folder}: ${key}`);
          owners.set(key, folder);
        }
        if (!parsed?.name) errors.push(`${fullPath}: missing valid frontmatter name`);
        else {
          const names = skills.get(parsed.name) ?? [];
          names.push(fullPath);
          skills.set(parsed.name, names);
          if (parsed.name !== folder) errors.push(`${fullPath}: name '${parsed.name}' does not match skill folder '${folder}'`);
        }
      }
    }
  }
  for (const [name, files] of skills) if (files.length > 1) errors.push(`duplicate skill name '${name}': ${files.join(', ')}`);
  const skillNames = new Set(skills.keys());
  for (const [file, text] of docs) {
    const refs = [...text.matchAll(/`(?:skill:\/\/)?(reaparr-[a-z0-9-]+|media-overview-cache)`/g)].map(match => match[1]);
    for (const ref of new Set(refs)) if (!skillNames.has(ref)) errors.push(`${file}: references missing skill '${ref}'`);
    for (const [, target] of text.matchAll(/\[[^\]]*\]\(([^)#]+)(?:#[^)]*)?\)/g)) {
      if (target.startsWith('http:') || target.startsWith('https:') || target.startsWith('#')) continue;
      const source = file === 'AGENTS.md' && target.startsWith('.skillshare/skills/')
        ? path.join(root, target)
        : path.resolve(path.dirname(path.join(root, file)), target);
      if (!await exists(source)) errors.push(`${file}: broken reference '${target}'`);
    }
    for (const [, target] of text.matchAll(/`((?:\.skillshare|\.agents|\.github|src|tests|tools)\/[\w./-]+\.(?:cs|csproj|ts|vue|mjs|json|ya?ml|md))(?::[\d-]+)?`/g)) {
      const clientRelative = /^\.skillshare\/skills\/reaparr-(?:frontend|pinia-store)/.test(file)
        && /^(?:src|tests)\/.*\.(?:ts|vue|mjs)$/.test(target) && !target.startsWith('src/AppHost/');
      const base = clientRelative ? path.join(root, 'src/AppHost/ClientApp') : root;
      if (!await exists(path.join(base, target))) errors.push(`${file}: missing harness path '${target}'`);
    }
  }

  const evaluation = docs[1][1];
  const knownNames = new Set([...skillNames].map(name => name.replace(/^reaparr-/, '')));
  const key = evaluation.split('## Decision key')[1] ?? '';
  for (const [, cell] of key.matchAll(/^\| [A-Z]\d+ \| (`[\w-]+`(?:, `[\w-]+`)*)/gm)) {
    for (const [, name] of cell.matchAll(/`([a-z][a-z0-9-]*)`/g)) {
      if (!knownNames.has(name)) errors.push(`.skillshare/evaluations.md: references missing skill '${name}'`);
    }
  }

  const packageFiles = ['package.json', 'src/AppHost/ClientApp/package.json'];
  const scripts = new Set();
  for (const file of packageFiles) {
    const fullPath = path.join(root, file);
    if (!await exists(fullPath)) continue;
    const pkg = JSON.parse(await readFile(fullPath, 'utf8'));
    for (const command of Object.keys(pkg.scripts ?? {})) scripts.add(command);
    const lockfile = path.join(path.dirname(fullPath), 'bun.lock');
    if (!await exists(lockfile)) continue;
    const lock = await readFile(lockfile, 'utf8');
    const { packages } = JSON.parse(lock.replace(/"(?:[^"\\]|\\.)*"|,(?=\s*[}\]])/g, token => token === ',' ? '' : token));
    for (const name of Object.keys({ ...pkg.dependencies, ...pkg.devDependencies, ...pkg.optionalDependencies })) {
      const bin = packages[name]?.[2]?.bin;
      if (typeof bin === 'string') scripts.add(name.split('/').at(-1));
      else for (const command of Object.keys(bin ?? {})) scripts.add(command);
    }
  }
  for (const [file, text] of docs) {
    for (const [, command] of text.matchAll(/\bbun run ([\w:-]+)/g)) {
      if (!scripts.has(command) && !await exists(path.join(root, 'src/AppHost/ClientApp', command))) errors.push(`${file}: unknown package command 'bun run ${command}'`);
    }
    for (const [, target] of text.matchAll(/\bnode (?:--test )?((?:\.github|\.skillshare)\/[\w./-]+\.mjs)\b/g)) {
      if (!await exists(path.join(root, target))) errors.push(`${file}: missing command target '${target}'`);
    }
  }
  const workflows = await readdir(path.join(root, '.github/workflows'));
  const workflowText = await Promise.all(workflows.filter(file => file.endsWith('.yml') || file.endsWith('.yaml')).map(file => readFile(path.join(root, '.github/workflows', file), 'utf8')));
  const commands = workflowText.flatMap(workflowCommands);
  for (const [, command] of evaluation.matchAll(/`(node --test \.skillshare\/evaluations\/[^`]+)`/g)) {
    if (!commands.some(line => line === command || line.startsWith(`${command} `))) errors.push(`workflow command not found: ${command}`);
  }
  return { pass: errors.length === 0, errors, warnings };
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const result = await checkSkillIntegrity(process.argv[2] ? path.resolve(process.argv[2]) : defaultRoot);
  console.log(JSON.stringify(result, null, 2));
  if (!result.pass) process.exitCode = 1;
}
