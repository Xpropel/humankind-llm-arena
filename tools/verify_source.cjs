#!/usr/bin/env node
'use strict';

// Read-only release gate. Install at tools/verify_source.cjs in the independent checkout.
// Usage: node tools/verify_source.cjs [--history] [--git <absolute executable>]
// Scan the entire index by default. History mode scans all local refs and HEAD.
// Git objects never reach the shell. XML validation needs a local PowerShell XML reader.
// Use Git with --no-lazy-fetch support. The checker never sets PATH or invokes a package manager.
// Status 0 = passed, 1 = policy findings, 2 = incomplete check. Both failures block release.
const fs = require('node:fs');
const path = require('node:path');
const { createHash } = require('node:crypto');
const { spawnSync } = require('node:child_process');
const { TextDecoder } = require('node:util');

const win = process.platform === 'win32';
const root = path.resolve(__dirname, '..');
const limit = 5 * 1024 * 1024;
const utf8 = new TextDecoder('utf-8', { fatal: true, ignoreBOM: true });
const digest = data => createHash('sha256').update(data).digest('hex').slice(0, 16);
const issues = new Set();
let stage = 'arguments';
let gitExe, oidLength;

function requireCheck(ok) {
  if (!ok) throw new Error('Check incomplete');
}

function executable(file) {
  if (!file || !path.isAbsolute(file) || (win && !/^[A-Za-z]:[\\/]/.test(file))) return null;
  try {
    const real = fs.realpathSync.native(file);
    const relative = path.relative(fs.realpathSync.native(root), real);
    if (!path.isAbsolute(relative) && !relative.startsWith('..' + path.sep)) return null;
    return fs.statSync(real).isFile() ? real : null;
  } catch {
    return null;
  }
}

function selectGit(explicit) {
  const name = win ? 'git.exe' : 'git';
  if (explicit !== undefined) {
    requireCheck(path.basename(explicit).toLowerCase() === name);
    return executable(explicit);
  }
  // Resolve an absolute binary outside the checkout. Ignore empty and relative PATH entries.
  for (let dir of (process.env.PATH || '').split(path.delimiter)) {
    if (win && dir.startsWith('"') && dir.endsWith('"')) dir = dir.slice(1, -1);
    if (!path.isAbsolute(dir)) continue;
    const found = executable(path.join(dir, name));
    if (found) return found;
  }
  return null;
}

function run(file, args, input) {
  requireCheck(file);
  const p = spawnSync(file, args, {
    cwd: root, shell: false, windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'],
    input: input || Buffer.alloc(0), maxBuffer: 64 * 1024 * 1024
  });
  requireCheck(!p.error && p.status === 0 && !p.signal && Buffer.isBuffer(p.stdout));
  return p.stdout;
}

function git(args, input) {
  return run(gitExe, ['--no-pager', '--no-optional-locks', '--no-replace-objects',
    '--no-lazy-fetch', '-c', 'core.fsmonitor=false', '-c', 'protocol.allow=never', ...args], input);
}

function lines(raw) {
  if (!raw.length) return [];
  const value = utf8.decode(raw);
  requireCheck(value.endsWith('\n'));
  return value.slice(0, -1).split('\n').map(s => s.endsWith('\r') ? s.slice(0, -1) : s);
}

// Historical source only. No scanner, including this one, is exempt from content checks.
const legacy = 'tools/verify_source.py';
const exact = new Set([
  '.gitattributes', '.gitignore', 'README.md', 'AGENTS.md', 'SECURITY.md', 'Directory.Build.props',
  'HumankindLLMArena.sln', 'BuildSafety/Build-Source.ps1', 'BuildSafety/Invoke-Guarded.ps1',
  'BuildSafety/Probe-Child.ps1', 'docs/Architecture.md', 'docs/Baselines.md', 'docs/Development.md',
  'docs/DynamicSchemaEnumAudit-37.csv', 'docs/DynamicSchemaEnumAudit-37.json',
  'docs/FallbackAuditAllowlist.json', 'docs/FieldProvenanceAndFallbackRegistry.csv',
  'docs/FieldProvenanceAndFallbackRegistry.json', 'docs/Native411RouteAnd13SystemMatrix.json',
  'docs/Native411RouteAnd13SystemMatrix.md', 'docs/NativeOrders17.md', 'docs/NativeRoutes-v0.6.17.csv',
  'docs/RouteProofMatrix-411.csv', 'docs/RouteProofMatrix-411.json',
  legacy, 'tools/verify_source.cjs', 'tools/RuntimeBindingCheck/HarmonyWindow.cs',
  'tools/Observer/atlas/Atlas.md',
  'tools/Observer/atlas/arena.html',
  'tools/Observer/atlas/arena.js',
  'tools/Observer/atlas/arena.css',
  'tools/Observer/atlas/survey.cjs',
  'tools/Observer/atlas/seat-counts.cjs',
  'tools/Observer/atlas/landscape.cjs',
  'tools/Observer/atlas/observer.cjs',
  'tools/Observer/atlas/atlas-check.cjs',
  'tools/Observer/atlas/atlas-state-check.cjs',
  'tools/Observer/atlas/atlas-window-check.cjs',
  'tools/Observer/atlas/atlas-pause-check.cjs',
  'tools/Observer/atlas/atlas-age-check.cjs',
  'tools/Observer/atlas/observer-window.cjs',
  'tools/NativeArenaCli/build_mac.sh', 'tools/NativeArenaCli/build_win.ps1',
  'tools/NativeArenaCli/README.md', 'tools/PlayerDataAudit/native_route_sources.json',
  'tools/PlayerDataAudit/baseline-0618.csv'
]);
const allowed = [
  /^(?:src\/(?:HumankindArena\.[A-Za-z]+|HumankindLLMBridge|PlayerScope)|tools\/(?:BindingVerifier|MercuryApiDumper|Observer|PlayerDataAudit|TransferAudit|ScenarioBank))\/[\p{L}\p{N}_./-]+\.cs(?:proj)?$/u,
  /^tools\/NativeArenaCli\/[\p{L}\p{N}_.-]+\.(?:cpp|hpp)$/u,
  /^src\/HumankindArena\.WebDashboard\/wwwroot\/[\p{L}\p{N}_.-]+\.(?:js|css|html)$/u,
  /^(?:src\/HumankindArena\.WebDashboard\/tests|tools\/Observer)\/[\p{L}\p{N}_.-]+\.cjs$/u,
  /^tools\/ScenarioBank\/[\p{L}\p{N}_.-]+\.(?:cjs|js|css|html)$/u,
  /^manuals\/\p{Nd}{2}_[\p{L}\p{N}_-]+\.md$/u,
  /^scripts\/profiles\/[\p{L}\p{N}_-]+\.example\.json$/u
];
const blocked = /(?:^|\/)(?:\.git|\.local|\.private|\.cli|\.dotnet|\.nuget|\.vs|\.idea|\.vscode|__pycache__|bin|obj|publish|deploy_stage[^/]*|dist|logs?|captures?|runs(?:_archive)?|evidence|proof|replays?|backups?|saves?|savegames?|profiles\.local|managed|humankind_data|bepinex|node_modules|artifacts)(?:\/|$)|(?:\.local|\.private)\.|(?:^|\/)\.env/i;
const rules = [
  ['service token', /(?:\bsk-[\w-]{9,}|github_pat_\w{20,}|gh[pousr]_\w{20,}|\b(?:AKIA|ASIA)[A-Z0-9]{16}\b|AIza[\w-]{30,}|xox[baprs]-[\w-]{10,}|\beyJ[\w-]{8,}\.[\w-]{6,}\.[\w-]{6,}|\bBearer[\t-\r ]+[\w+.~/-]{10,})/i],
  ['private key', /-----BEGIN (?:[A-Z0-9 ]+ )?PRIVATE KEY-----/],
  ['embedded data', /[A-Za-z0-9+/]{300,}={0,2}|data:[\w/.-]+;base64,/],
  ['private path', /(?:[a-z]:[\\/]+(?:users|gaming)[\\/]+|\/(?:Users|home)\/)/i],
  ['credential URL', /https?:\/\/[^\t-\r /@'"<>]{1,100}:[^\t-\r /@'"<>]{8,100}@/i],
  ['secret query', /[?&](?:api[_-]?key|access_token|auth_token|password|client_secret)=[\w.%+-]{8,}/i]
];
const assignment = /\b(?:api[-_]?key|password|passwd|secret|client[-_]?secret|access[-_]?token|refresh[-_]?token|auth[-_]?token|private[-_]?key|credential)\b[\\'"\t-\r ]{0,6}(?:=|:)[\t-\r ]*[@$\\]*['"]([^'"\\\r\n]{3,})['"]/gi;
const fixtures = new Set(['****', 'first', 'irrelevant reply content', 'fixture', 'sk-live-', 'sk-', 'test',
  'xs-test-token', 'test-only', 'k-test-never-logged', 'sr21-test-secret', 'test-key', 'my-anthropic-secret-999']);
const origins = new Set(['https://api.deepseek.com', 'https://relay.example.invalid/v1',
  'http://127.0.0.1:18765', '.\\runs']);
const secretField = /api[-_]?key|secret|password|credential|authorization|access[-_]?token|cookie/iu;

// Reject duplicate profile fields before a later value can mask an unsafe endpoint.
function uniqueProfile(text, obj) {
  let keys = 0, quoted = false;
  for (let i = 0; i < text.length; ++i) {
    if (quoted && text[i] === '\\') ++i;
    else if (text[i] === '"') quoted = !quoted;
    else if (!quoted && text[i] === ':') ++keys;
  }
  return safeProfile(obj, () => --keys) && keys === 0;
}

function safeProfile(obj, count) {
  if (obj === null || typeof obj !== 'object') return typeof obj !== 'string' || !obj.includes('://') || origins.has(obj);
  for (const [key, value] of Object.entries(obj)) {
    if (!Array.isArray(obj)) count();
    if (secretField.test(key.replace(/[\u0130\u0131]/g, 'i')) || (typeof value === 'string' &&
        /(?:url|directory|path|file)$/iu.test(key) && !origins.has(value)) || !safeProfile(value, count)) return false;
  }
  return true;
}

// Match bytes, including the BOM, with ASCII word boundaries. Never echo a match.
function scan(raw, where, name) {
  const src = raw.toString('latin1');
  const line = n => {
    let count = 1;
    for (let i = 0; i < n; ++i) if (raw[i] === 10) ++count;
    return count;
  };
  for (const [label, pattern] of rules) {
    const hit = pattern.exec(src);
    if (hit) issues.add(where + ':' + line(hit.index) + ' | ' + label);
  }
  const fixture = name.includes('/Tests/') && name.endsWith('Tests.cs');
  let index = 0, current = 1;
  for (const hit of src.matchAll(assignment)) {
    if (fixture && fixtures.has(hit[1])) continue;
    while (index < hit.index) if (raw[index++] === 10) ++current;
    issues.add(where + ':' + current + ' | credential literal');
  }
}

// Use a fixed XML reader, never executable input from the checkout. Only encoded documents
// go to stdin. Disable DTDs and external resolution even for an otherwise trusted project.
const xmlReader = [
  "$ErrorActionPreference = 'Stop'",
  '$opt = [System.Xml.XmlReaderSettings]::new()',
  '$opt.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit',
  '$opt.XmlResolver = $null',
  '$opt.MaxCharactersInDocument = 5242880',
  '$opt.CheckCharacters = $true',
  '$utf = [System.Text.UTF8Encoding]::new($false,$true)',
  'while ($null -ne ($line = [Console]::In.ReadLine())) {',
  "  $ok = '0'; $xml = $null; $src = $null",
  '  try {',
  '    $src = [System.IO.StringReader]::new($utf.GetString([Convert]::FromBase64String($line)))',
  '    $xml = [System.Xml.XmlReader]::Create($src,$opt)',
  '    while ($xml.Read()) {}',
  "    $ok = '1'",
  "  } catch { $ok = '0' } finally {",
  '    if ($null -ne $xml) { $xml.Dispose() }',
  '    if ($null -ne $src) { $src.Dispose() }',
  '  }',
  '  [Console]::Out.WriteLine($ok)',
  '}'
].join('\n');

function checkXml(documents) {
  if (!documents.length) return;
  stage = 'XML validation';
  const paths = win ? ['C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe']
    : ['/usr/bin/pwsh', '/usr/local/bin/pwsh', '/opt/homebrew/bin/pwsh', '/opt/microsoft/powershell/7/pwsh'];
  const host = paths.map(executable).find(Boolean);
  const input = documents.map(x => Buffer.from(x.text, 'utf8').toString('base64') + '\n').join('');
  const results = lines(run(host, ['-NoLogo', '-NoProfile', '-NonInteractive', '-Command', xmlReader], input));
  requireCheck(results.length === documents.length);
  results.forEach((item, i) => {
    requireCheck(item === '0' || item === '1');
    if (item === '0') issues.add(documents[i].where + ' | invalid XML');
  });
}

function content(raw, where, name, xml) {
  if (raw.length > limit || raw.includes(0) || raw.subarray(0, 2).toString('latin1') === 'MZ' ||
      raw.subarray(0, 4).toString('hex') === '504b0304' || raw.subarray(0, 2).toString('hex') === '1f8b') {
    issues.add(where + ' | binary or oversized file');
    return null;
  }
  let text;
  try {
    text = utf8.decode(raw).replace(/^\uFEFF/, '');
    if (name.endsWith('.json')) {
      const obj = JSON.parse(text);
      if (name.endsWith('.example.json') && !uniqueProfile(text, obj)) issues.add(where + ' | unsafe profile');
    }
  } catch {
    issues.add(where + ' | invalid UTF-8 or JSON');
    return null;
  }
  if (name.endsWith('.csproj') || name.endsWith('.props')) xml.push({ where, text });
  scan(raw, where, name);
  return text;
}

const oidOk = s => s.length === oidLength && /^[0-9a-f]+$/.test(s);
const inputIds = ids => Buffer.from(ids.join('\n') + '\n', 'ascii');
const location = obj => obj.type + ':' + obj.id.slice(0, 16);
const fileLocation = (id, name) => 'path:' + digest(name) + '/blob:' + id.slice(0, 16);

// First check sizes without asking Git to expand an unchecked blob into memory.
function inventory(keys) {
  stage = 'object inventory';
  const ids = [...keys], records = new Map();
  for (let base = 0; base < ids.length; base += 4096) {
    const group = ids.slice(base, base + 4096);
    requireCheck(group.every(oidOk));
    const heads = lines(git(['cat-file', '--batch-check'], inputIds(group)));
    requireCheck(heads.length === group.length);
    heads.forEach((line, i) => {
      const m = /^([a-f0-9]+) (blob|tree|commit|tag) (0|[1-9]\d*)$/.exec(line);
      requireCheck(m && m[1] === group[i] && Number.isSafeInteger(Number(m[3])));
      const obj = { id: m[1], type: m[2], size: Number(m[3]) };
      if (obj.size > limit) issues.add(location(obj) + ' | binary or oversized object');
      records.set(obj.id, obj);
    });
  }
  return records;
}

// Batch by both object count and bytes. Header and delimiter newlines can differ on Windows.
// Object contents are consumed exactly as stored, without CRLF or text conversions.
function readObjects(records, inspect) {
  let batch = [], bytes = 0;
  function flush() {
    if (!batch.length) return;
    stage = 'object read';
    const payload = git(['cat-file', '--batch'], inputIds(batch.map(x => x.id)));
    const xml = [];
    let pos = 0;
    for (const obj of batch) {
      const eol = payload.indexOf(10, pos);
      requireCheck(eol > pos);
      const head = payload.subarray(pos, eol).toString('latin1').replace(/\r$/, '');
      requireCheck(head === obj.id + ' ' + obj.type + ' ' + obj.size);
      pos = eol + 1;
      const raw = payload.subarray(pos, pos + obj.size);
      requireCheck(raw.length === obj.size);
      pos += obj.size;
      if (payload[pos] === 13) ++pos;
      requireCheck(payload[pos++] === 10);
      const hash = createHash(oidLength === 40 ? 'sha1' : 'sha256');
      requireCheck(hash.update(obj.type + ' ' + obj.size + '\0').update(raw).digest('hex') === obj.id);
      inspect(obj, raw, xml);
    }
    requireCheck(pos === payload.length);
    checkXml(xml);
    batch = [];
    bytes = 0;
  }
  for (const obj of records) {
    if (obj.size > limit) continue;
    if (batch.length >= 512 || bytes + obj.size > 8 * 1024 * 1024) flush();
    batch.push(obj);
    bytes += obj.size;
  }
  flush();
}

const files = new Map();
const fold = s => s.normalize('NFKC').toLowerCase().toUpperCase().toLowerCase();
function addFile(seen, mode, name, id) {
  requireCheck(oidOk(id));
  const where = fileLocation(id, name);
  if (mode !== '100644' && mode !== '100755') {
    issues.add(where + ' | link, submodule or invalid mode');
    if (mode === '160000') return;
  }
  if ((!exact.has(name) && !allowed.some(pattern => pattern.test(name))) ||
      blocked.test(name) || /[\0-\x1f\x7f\\]/.test(name) ||
      name.split('/').some(part => !part || part === '.' || part === '..' || part.endsWith('.'))) {
    issues.add(where + ' | unexpected path');
  }
  const key = fold(name);
  if (seen.has(key)) issues.add(where + ' | path collision');
  seen.add(key);
  if (!files.has(id)) files.set(id, new Set());
  const paths = files.get(id);
  if (!paths.has(name)) scan(Buffer.from(name), where + '/name', '');
  paths.add(name);
}

function rootFiles(seen, revision) {
  // Only the published GitHub README bootstrap commit predates the project files.
  if (revision === '5df4e0dbad5946362f7d2d650da5d1f61c5ec952' && seen.size === 1 && seen.has('readme.md')) return;
  if (!['directory.build.props', 'humankindllmarena.sln', 'readme.md'].every(key => seen.has(key))) {
    issues.add((revision ? 'commit:' + revision.slice(0, 16) : 'index') + ' | missing project root files');
  }
}

function staged() {
  stage = 'index entries';
  const read = () => git(['ls-files', '--stage', '--full-name', '-z']);
  const raw = read();
  const seen = new Set();
  for (let pos = 0; pos < raw.length;) {
    const end = raw.indexOf(0, pos), tab = raw.indexOf(9, pos);
    requireCheck(end > pos && tab > pos && tab < end);
    const m = /^(\d+) ([0-9a-f]+) ([0-3])$/.exec(raw.subarray(pos, tab).toString('latin1'));
    requireCheck(m && oidOk(m[2]));
    const name = utf8.decode(raw.subarray(tab + 1, end));
    if (m[3] !== '0') issues.add(fileLocation(m[2], name) + ' | unresolved index entry');
    addFile(seen, m[1], name, m[2]);
    pos = end + 1;
  }
  rootFiles(seen, null);
  return { trees: 1, objects: inventory(files.keys()), unchanged: () => raw.equals(read()) };
}

const identities = /^[^<>\0-\x1f\x7f]+ <(?:[a-z0-9+._\[\]-]+@users\.noreply\.github\.com|noreply@github\.com)> -?\d+ [+-]\d{4}$/i;

function metadata(obj, text, objects, roots) {
  stage = 'commit and tag metadata';
  const cut = text.indexOf('\n\n');
  requireCheck(cut > 0);
  const header = text.slice(0, cut).split('\n');
  function values(key) {
    return header.filter(h => h.startsWith(key + ' ')).map(h => h.slice(key.length + 1));
  }
  function one(key) {
    const items = values(key);
    requireCheck(items.length === 1 && items[0]);
    return items[0];
  }
  for (const key of obj.type === 'tag' ? ['tagger'] : ['author', 'committer']) {
    if (!identities.test(one(key))) issues.add(location(obj) + ' | invalid ' + key + ' identity');
  }
  if (obj.type === 'tag') {
    const target = one('object'), kind = one('type');
    one('tag');
    requireCheck(oidOk(target) && objects.get(target)?.type === kind && (kind === 'tag' || kind === 'commit'));
    return;
  }
  for (const parent of values('parent')) {
    requireCheck(oidOk(parent) && objects.get(parent)?.type === 'commit');
  }
  const tree = one('tree');
  requireCheck(oidOk(tree) && objects.get(tree)?.type === 'tree');
  roots.set(obj.id, tree);
}

function treeEntries(raw) {
  stage = 'tree entries';
  const entries = [], siblings = new Set();
  for (let pos = 0; pos < raw.length;) {
    const space = raw.indexOf(32, pos), end = raw.indexOf(0, pos);
    requireCheck(space > pos && end > space + 1 && end + 1 + oidLength / 2 <= raw.length);
    const mode = raw.subarray(pos, space).toString('latin1');
    const part = utf8.decode(raw.subarray(space + 1, end));
    requireCheck(part !== '.' && part !== '..' && !part.includes('/'));
    pos = end + 1;
    const id = raw.subarray(pos, pos + oidLength / 2).toString('hex');
    pos += oidLength / 2;
    const key = fold(part);
    if (siblings.has(key)) issues.add('component:' + digest(part) + ' | path collision');
    siblings.add(key);
    entries.push({ mode, part, id });
  }
  requireCheck(entries.length);
  return entries;
}

function history() {
  stage = 'history completeness';
  requireCheck(lines(git(['rev-parse', '--is-shallow-repository'])).join('') === 'false');
  const readRefs = () => git(['for-each-ref', '--format=%(objectname) %(refname)']);
  const readTip = () => git(['rev-parse', '--verify', 'HEAD']);
  const refs = readRefs(), tip = readTip();
  const ids = new Set(lines(git(['rev-list', '--objects', '--all', '--no-object-names'])));
  // Keep the annotated tag objects themselves, even when a revision walks to the peeled commit.
  const named = lines(refs);
  for (const row of named) ids.add(row.slice(0, oidLength));
  requireCheck(ids.size > 0);
  const objects = inventory(ids), roots = new Map(), trees = new Map();
  stage = 'reference coverage';
  for (const row of named) {
    const id = row.slice(0, oidLength), name = row.slice(oidLength + 1);
    requireCheck(oidOk(id) && row[oidLength] === ' ' && name.startsWith('refs/') &&
      ['tag', 'commit'].includes(objects.get(id)?.type) && !name.startsWith('refs/replace/'));
    scan(Buffer.from(name), 'ref:' + digest(name), '');
  }
  // Parse raw tree entries once. Object names printed by rev-list would omit alias paths.
  readObjects([...objects.values()].filter(x => x.type !== 'blob'), (obj, raw, xml) => {
    if (obj.type === 'tree') {
      trees.set(obj.id, treeEntries(raw));
      return;
    }
    const text = content(raw, location(obj), '', xml);
    if (text !== null) metadata(obj, text, objects, roots);
  });
  stage = 'history paths';
  requireCheck(roots.size > 0);
  const visited = new Set(), rootCache = new Map();
  function visit(tree, prefix, seen) {
    requireCheck(trees.has(tree) && prefix.length <= 4096);
    visited.add(tree);
    for (const entry of trees.get(tree)) {
      const name = prefix + entry.part;
      if (entry.mode === '40000') visit(entry.id, name + '/', seen);
      else addFile(seen, entry.mode, name, entry.id);
    }
  }
  for (const [commit, tree] of roots) {
    if (!rootCache.has(tree)) {
      const seen = new Set();
      visit(tree, '', seen);
      // Only these four facts are needed to apply the single bootstrap exception.
      const names = ['directory.build.props', 'humankindllmarena.sln', 'readme.md'];
      const keys = new Set(names.filter(k => seen.has(k)));
      if (seen.size !== keys.size) keys.add('other');
      rootCache.set(tree, keys);
    }
    rootFiles(rootCache.get(tree), commit);
  }
  requireCheck(visited.size === trees.size);
  return { trees: roots.size, objects, unchanged: () => refs.equals(readRefs()) && tip.equals(readTip()) };
}

function main(args) {
  let all = false, explicit;
  for (let i = 0; i < args.length; ++i) {
    if (args[i] === '--history' && !all) all = true;
    else if (args[i] === '--git' && explicit === undefined && i + 1 < args.length) explicit = args[++i];
    else if (args.length === 1 && ['--help', '-h'].includes(args[i])) {
      console.log('Usage: node tools/verify_source.cjs [--history] [--git <absolute executable>]');
      return;
    } else requireCheck(false);
  }
  stage = 'Git executable';
  gitExe = selectGit(explicit);
  requireCheck(gitExe);
  stage = 'checkout scope';
  const top = lines(git(['rev-parse', '--show-toplevel']));
  requireCheck(top.length === 1 && path.relative(fs.realpathSync.native(root), fs.realpathSync.native(top[0])) === '');
  const format = lines(git(['rev-parse', '--show-object-format']));
  requireCheck(format.length === 1 && ['sha1', 'sha256'].includes(format[0]));
  oidLength = format[0] === 'sha1' ? 40 : 64;
  const { trees, objects, unchanged } = all ? history() : staged();
  stage = 'blob coverage';
  for (const id of files.keys()) requireCheck(objects.get(id)?.type === 'blob');
  const blobs = [...objects.values()].filter(x => x.type === 'blob');
  requireCheck(blobs.length === files.size);
  const project = new Set(blobs.filter(x =>
    [...files.get(x.id)].some(n => n.endsWith('.csproj') || n.endsWith('.props'))).map(x => x.id));
  blobs.sort((a, b) => Number(project.has(b.id)) - Number(project.has(a.id)));
  readObjects(blobs, (obj, raw, xml) => {
    stage = 'file validation';
    for (const name of files.get(obj.id)) content(raw, fileLocation(obj.id, name), name, xml);
  });
  stage = 'snapshot changed';
  requireCheck(unchanged());
  for (const issue of [...issues].sort().slice(0, 40)) console.error(issue);
  console.log('trees=' + trees + ' unique_blobs=' + files.size + ' findings=' + issues.size);
  if (issues.size) process.exitCode = 1;
}

try {
  main(process.argv.slice(2));
} catch {
  // Never print untrusted filenames, data, Git output, or exception text.
  console.error('Publication check incomplete | ' + stage);
  process.exitCode = 2;
}
