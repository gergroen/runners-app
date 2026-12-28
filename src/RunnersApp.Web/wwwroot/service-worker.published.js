// Gebaseerd op de Blazor PWA-template (https://aka.ms/blazor-offline-considerations).
// Afwijkingen: adressen volgen de map waarin de app staat, bijwerken op verzoek, en het
// ontvangen van bestanden via het deelmenu van de telefoon (share_target). Kaartbeelden komen uit
// 'offline-map' als ze daar staan; js/offline.js beheert die.

self.importScripts('./service-worker-assets.js');
self.addEventListener('install', event => event.waitUntil(onInstall()));
self.addEventListener('activate', event => event.waitUntil(onActivate()));
self.addEventListener('fetch', onFetch);
self.addEventListener('message', event => {
  if (event.data === 'skip-waiting') {
    self.skipWaiting();
  }
});

const cacheNamePrefix = 'offline-cache-';
const cacheName = `${cacheNamePrefix}${self.assetsManifest.version}`;
const include = [/\.dll$/, /\.pdb$/, /\.wasm$/, /\.html$/, /\.js$/, /\.json$/, /\.css$/, /\.png$/, /\.svg$/, /\.ico$/, /\.blat$/, /\.dat$/, /\.webmanifest$/];
const exclude = [/^service-worker\.js$/];
const baseUrl = self.registration.scope;
const assetUrls = new Set(self.assetsManifest.assets.map(asset => new URL(asset.url, baseUrl).href));

async function onInstall() {
  // De integriteitscontrole garandeert dat alle bestanden bij dezelfde versie horen.
  const requests = self.assetsManifest.assets
    .filter(asset => include.some(pattern => pattern.test(asset.url)))
    .filter(asset => !exclude.some(pattern => pattern.test(asset.url)))
    .map(asset => new Request(new URL(asset.url, baseUrl), { integrity: asset.hash, cache: 'no-cache' }));
  const cache = await caches.open(cacheName);
  await cache.addAll(requests);
}

async function onActivate() {
  const keys = await caches.keys();
  await Promise.all(keys
    .filter(key => key.startsWith(cacheNamePrefix) && key !== cacheName)
    .map(key => caches.delete(key)));
}

function onFetch(event) {
  const { request } = event;
  const url = new URL(request.url);
  if (request.method === 'POST' && url.href === new URL('ontvangen', baseUrl).href) {
    event.respondWith(receiveShare(request));
  } else if (request.method === 'GET' && url.href.startsWith(baseUrl)) {
    event.respondWith(fromCache(request, url));
  } else if (request.method === 'GET' && url.href.startsWith('https://service.pdok.nl/brt/') && request.destination === 'image') {
    event.respondWith(mapImage(request, url));
  }
}

async function mapImage(request, url) {
  const saved = address => caches.match(address, { cacheName: 'offline-map' });
  try {
    return await saved(url.href) ?? await fetch(request);
  } catch {
    // Een omgeving die met een oudere app bewaard is, heeft de kaart nog in grijs.
    return await saved(url.href.replace('/standaard/', '/grijs/')) ?? Response.error();
  }
}

async function fromCache(request, url) {
  const isPage = request.mode === 'navigate' && !assetUrls.has(url.origin + url.pathname);
  const cache = await caches.open(cacheName);
  const cached = await cache.match(isPage ? new URL('index.html', baseUrl).href : request);
  return cached ?? fetch(request);
}

async function receiveShare(request) {
  const form = await request.formData();
  // Het veld heet nog 'gpx': Android werkt het manifest van een geinstalleerde app pas later bij.
  const files = form.getAll('gpx').filter(file => file instanceof File && file.size > 0);
  const content = {
    text: ['title', 'text', 'url'].map(name => form.get(name)).filter(Boolean).join(' ') || null,
    names: files.map(file => file.name)
  };
  await caches.delete('shared-inbox');
  const inbox = await caches.open('shared-inbox');
  await Promise.all(files.map((file, index) => inbox.put(`file-${index}`, new Response(file))));
  await inbox.put('content', new Response(JSON.stringify(content), { headers: { 'Content-Type': 'application/json' } }));
  return Response.redirect(new URL('importeren?gedeeld=1', baseUrl).href, 303);
}
