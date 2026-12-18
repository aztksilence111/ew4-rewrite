'use strict';
// Publish verified binary snapshots while preserving the repository's existing main branch.
const fs = require('node:fs'), path = require('node:path'), https = require('node:https');
const crypto = require('node:crypto'), cp = require('node:child_process');
const build = path.resolve(process.argv[2]), date = process.argv[3], repo = 'aztksilence111/ew4-rewrite';
const manifest = JSON.parse(fs.readFileSync(path.join(build, 'assets/release-manifest.json')));
if (manifest.sourceKind !== 'working-tree-snapshot' || !/^\d{8}$/.test(date)) throw Error('Expected snapshot manifest and date');
const sha = bytes => crypto.createHash('sha256').update(bytes).digest('hex');
if (sha(fs.readFileSync(path.join(build, 'source-inventory.json'))) !== manifest.sourceSnapshotSha256) throw Error('Snapshot inventory mismatch');
const names = [...manifest.files.map(file => file.name), 'release-manifest.json', 'SHA256SUMS.txt'];
if (new Set(names).size !== names.length || names.some(name => name !== path.basename(name))) throw Error('Invalid assets');
for (const file of manifest.files) {
  const bytes = fs.readFileSync(path.join(build, 'assets', file.name));
  if (bytes.length !== file.bytes || sha(bytes) !== file.sha256) throw Error('Local asset mismatch: ' + file.name);
}
const credential = cp.execFileSync('git', ['credential', 'fill'], {
  input: 'protocol=https\nhost=github.com\n\n', encoding: 'utf8',
  env: {...process.env, GIT_TERMINAL_PROMPT: '0', GCM_INTERACTIVE: 'never'}
});
const token = credential.split(/\r?\n/).find(line => line.startsWith('password='))?.slice(9);
if (!token) throw Error('GitHub credential unavailable');
async function request(route, method = 'GET', body, file) {
  const url = new URL(route.startsWith('https:') ? route : 'https://api.github.com' + route);
  if (!['api.github.com', 'uploads.github.com'].includes(url.hostname)) throw Error('Unexpected API host');
  const bytes = body === undefined ? undefined : Buffer.from(JSON.stringify(body));
  return new Promise((resolve, reject) => {
    const req = https.request(url, {method, lookup: (host, options, callback) => {
      const address = host === 'uploads.github.com' ? '20.205.243.161' : '20.205.243.168';
      callback(null, options.all ? [{address, family: 4}] : address, 4);
    }, headers: {
      Authorization: 'Bearer ' + token, Accept: 'application/vnd.github+json', 'User-Agent': 'ew4-snapshot-release',
      'X-GitHub-Api-Version': '2022-11-28',
      ...(file ? {'Content-Type': 'application/octet-stream', 'Content-Length': fs.statSync(file).size} :
        bytes ? {'Content-Type': 'application/json', 'Content-Length': bytes.length} : {})
    }}, res => {
      const chunks = []; res.on('data', chunk => chunks.push(chunk)); res.on('end', () => {
        let value; const text = Buffer.concat(chunks).toString();
        try { value = JSON.parse(text); } catch { value = text; }
        if (res.statusCode < 200 || res.statusCode >= 300) reject(Error(method + ' ' + url.pathname + ' HTTP ' + res.statusCode));
        else resolve(value);
      });
    });
    req.setTimeout(60000, () => req.destroy(Error('GitHub request timeout'))); req.on('error', reject);
    if (file) fs.createReadStream(file).pipe(req); else req.end(bytes);
  });
}
(async () => {
  const tag = 'v' + manifest.version + '-' + date;
  const notes = fs.readFileSync(path.join(build, 'RELEASE_NOTES.md'), 'utf8');
  let release = (await request('/repos/' + repo + '/releases?per_page=100')).find(item => item.tag_name === tag);
  if (!release) release = await request('/repos/' + repo + '/releases', 'POST', {
    tag_name: tag, target_commitish: manifest.source, name: manifest.version + ' - ' + (process.env.EW4_RELEASE_TITLE || '运行与体验优化'),
    body: notes, draft: true, prerelease: false
  });
  if (release.assets.some(asset => !names.includes(asset.name))) throw Error('Unexpected remote asset');
  const matches = (asset, file) => asset && asset.size === fs.statSync(file).size && asset.digest === 'sha256:' + sha(fs.readFileSync(file));
  for (const name of names) {
    const file = path.join(build, 'assets', name);
    let asset = release.assets.find(item => item.name === name);
    if (asset && !matches(asset, file) && process.argv.includes('--replace-draft-assets')) {
      if (!release.draft) throw Error('Refusing to replace a published release asset');
      await request('/repos/' + repo + '/releases/assets/' + asset.id, 'DELETE');
      asset = undefined;
    }
    if (!asset) {
      console.log('Uploading ' + name);
      asset = await request(release.upload_url.split('{')[0] + '?name=' + encodeURIComponent(name), 'POST', undefined, file);
    }
    if (!matches(asset, file)) throw Error('Remote checksum mismatch: ' + name);
    console.log('Verified ' + name);
  }
  release = await request('/repos/' + repo + '/releases/' + release.id);
  if (release.assets.length !== names.length || names.some(name => !matches(release.assets.find(asset => asset.name === name), path.join(build, 'assets', name)))) throw Error('Remote inventory mismatch');
  if (!process.argv.includes('--stage'))
    release = await request('/repos/' + repo + '/releases/' + release.id, 'PATCH', {draft: false, make_latest: 'true', body: notes});
  const report = {url: release.html_url, tag, source: manifest.source, sourceKind: manifest.sourceKind,
    sourceSnapshotSha256: manifest.sourceSnapshotSha256, id: release.id, draft: release.draft,
    assets: release.assets.map(({name, size, digest, browser_download_url}) => ({name, size, digest, browser_download_url})), errors: 0};
  fs.writeFileSync(path.join(build, 'release-remote.json'), JSON.stringify(report, null, 2) + '\n');
  console.log(JSON.stringify({url: report.url, assets: report.assets.length, errors: 0}));
})().catch(error => { console.error(error.message); process.exitCode = 1; });
