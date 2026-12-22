/**
 * Publishes a release folder to the Windows update feed, or shows what the feed offers. The feed is the Cloudflare R2
 * bucket linkmanager-updates, served at https://updates.aelbak.dev/linkmanager/win, and uploads go through wrangler with
 * the owner's OAuth session (wrangler login), with no token. Packages go first and indexes last, with a short cache so
 * that clients soon see the new version; then the previous version leaves, as the feed keeps only the latest.
 *
 *   node tools/feed.mjs publish <folder> <version> [<previous version>]
 *   node tools/feed.mjs show
 */
import { spawnSync } from 'node:child_process';
import { join } from 'node:path';

const ACCOUNT_ID = '26348306293a4d0633a34634128acd44';
const BUCKET = 'linkmanager-updates';
const FEED = 'linkmanager/win/';
const FEED_URL = `https://updates.aelbak.dev/${FEED}`;
const INDEXES = ['RELEASES', 'releases.win.json'];
const INDEX_CACHE = 'public, max-age=60';
const PACKAGE_CACHE = 'public, max-age=2592000';
const [command, folder, version, previous] = process.argv.slice(2);

const packages = (release) => [`LinkManager-${release}-full.nupkg`, `LinkManager-${release}-delta.nupkg`];

function wrangler(...args) {
  const line = ['pnpm dlx --allow-build=esbuild --allow-build=workerd wrangler@4', ...args.map((arg) => `"${arg}"`)];
  const { status } = spawnSync(line.join(' '), {
    shell: true,
    stdio: 'inherit',
    env: { ...process.env, CLOUDFLARE_ACCOUNT_ID: ACCOUNT_ID },
  });
  if (status !== 0) throw new Error(`wrangler ${args.join(' ')} exited with ${status}`);
}

function putR2(name, cacheControl) {
  const contentType = name.endsWith('.json') ? 'application/json' : 'application/octet-stream';
  wrangler('r2', 'object', 'put', `${BUCKET}/${FEED}${name}`, '--file', join(folder, name), '--remote',
    '--content-type', contentType, '--cache-control', cacheControl);
  console.log('uploaded', name);
}

/** Lists each package the public index offers, with its indexed size and what the domain answers for it. */
async function show() {
  const index = await (await fetch(`${FEED_URL}releases.win.json`)).json();
  for (const { FileName, Size } of index.Assets) {
    const head = await fetch(FEED_URL + FileName, { method: 'HEAD' });
    console.log(FileName, Size, head.status, head.headers.get('content-length'));
  }
}

function publish() {
  for (const name of packages(version)) putR2(name, PACKAGE_CACHE);
  for (const name of INDEXES) putR2(name, INDEX_CACHE);
  if (!previous) return;
  for (const name of packages(previous)) {
    wrangler('r2', 'object', 'delete', `${BUCKET}/${FEED}${name}`, '--remote');
    console.log('removed', name);
  }
}

if (command === 'publish') publish();
await show();
