/**
 * Publishes a release folder to the Windows update feed, or shows what the feed offers. The feed is the Cloudflare R2
 * bucket linkmanager-updates, served at https://updates.aelbak.dev/linkmanager/win, and uploads go through wrangler with
 * the owner's OAuth session (wrangler login), with no token. Packages go first and indexes last, with a short cache so
 * that clients soon see the new version; then the previous version leaves, as the feed keeps only the latest.
 *
 * The transition command publishes to R2 and then to the old feed in Vercel Blob, which installs up to 1.10.0 still
 * read. It needs the dependencies and BLOB_READ_WRITE_TOKEN from a file kept out of the repository.
 *
 *   node tools/feed.mjs publish <folder> <version> [<previous version>]
 *   node tools/feed.mjs show
 *   pnpm --dir tools install
 *   node --env-file=<token file> tools/feed.mjs transition <folder> <version> <previous version>
 */
import { spawnSync } from 'node:child_process';
import { readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';

const ACCOUNT_ID = '26348306293a4d0633a34634128acd44';
const BUCKET = 'linkmanager-updates';
const FEED = 'linkmanager/win/';
const FEED_URL = `https://updates.aelbak.dev/${FEED}`;
const BLOB_FEED = 'updates/win/';
const INDEXES = ['RELEASES', 'releases.win.json'];
const INDEX_MAX_AGE_SECONDS = 60;
const INDEX_CACHE = `public, max-age=${INDEX_MAX_AGE_SECONDS}`;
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

/** Publishes the release to the Vercel Blob feed the way it was done before R2, then lists that feed. */
async function publishBlob() {
  const { del, list, put } = await import('@vercel/blob');
  for (const name of packages(version)) {
    const path = join(folder, name);
    await put(BLOB_FEED + name, readFileSync(path), {
      access: 'public',
      addRandomSuffix: false,
      allowOverwrite: true,
      multipart: statSync(path).size > 50_000_000,
    });
    console.log('uploaded to Blob', name);
  }
  for (const name of INDEXES) {
    await put(BLOB_FEED + name, readFileSync(join(folder, name)), {
      access: 'public',
      addRandomSuffix: false,
      allowOverwrite: true,
      cacheControlMaxAge: INDEX_MAX_AGE_SECONDS,
    });
    console.log('uploaded to Blob', name);
  }
  const { blobs } = await list({ prefix: BLOB_FEED });
  for (const blob of blobs.filter((item) => previous && item.pathname.includes(`LinkManager-${previous}-`))) {
    await del(blob.url);
    console.log('removed from Blob', blob.pathname);
  }
  for (const blob of (await list({ prefix: BLOB_FEED })).blobs) console.log(blob.pathname, blob.size);
}

if (command === 'publish' || command === 'transition') publish();
if (command === 'transition') await publishBlob();
await show();
