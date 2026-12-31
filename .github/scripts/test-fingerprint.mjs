import { createHash } from 'node:crypto';

const hash = parts => createHash('sha256').update(JSON.stringify(parts)).digest('hex').slice(0, 16);

export function fingerprints(category, type, message, source, identity) {
  const text = String(message ?? '');
  const directory = type === 'System.IO.DirectoryNotFoundException';
  let normalized = text.replace(/\x1b\[[0-9;]*m/g, '').replaceAll('\\', '/')
    .replace(/(?:[A-Za-z]:)?\/[^\s'"<>]*?\/(?=(?:src|tests|tools)\/)/g, '/')
    .replace(/\b(localhost|127\.0\.0\.1|\[::1\]):\d+\b/g, '$1:<port>')
    .replace(/\/tmp\/[\w.-]+\//g, '/tmp/<temp>/')
    .replace(/\b(?:pid|process id)[:= ]+\d+\b/gi, '<pid>')
    .replace(/\b\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?Z\b/g, '<time>')
    .replace(/\b[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}\b/gi, '<guid>');
  if (directory) normalized = normalized.replace(/\/[^/']+(?='\.?$)/, '/<file>');
  return {
    signature: hash([category, type, source, identity, text]),
    causalSignature: hash([category, type, source, directory && source ? null : identity, normalized]),
  };
}
