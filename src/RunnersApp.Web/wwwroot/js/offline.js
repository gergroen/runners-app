// De kaart op het apparaat, in Cache Storage: daar kan de service worker ook bij, die er de kaartbeelden
// uit haalt. Bewust geen IndexedDB: een nieuwere databaseversie zou een opname in een tabblad met de
// vorige app-versie afbreken.
const open = () => caches.open('offline-map');

const put = async (cache, url, body) => {
  await cache.put(url, new Response(body, { headers: { 'X-Size': body.size } }));
};

export async function saveImages(urls) {
  const cache = await open();
  await Promise.all(urls.map(async url => {
    const response = await fetch(url);
    if (!response.ok) {
      throw new Error(`Status ${response.status}`);
    }

    await put(cache, url, await response.blob());
  }));
}

export const saveText = async (url, text) => put(await open(), url, new Blob([text], { type: 'text/plain' }));

export const readText = async url => await (await (await open()).match(url))?.text() ?? null;

export async function missing(urls) {
  const saved = new Set((await (await open()).keys()).map(request => request.url));
  return urls.filter(url => !saved.has(new URL(url).href));
}

export async function measure(urls) {
  const cache = await open();
  const sizes = await Promise.all(urls.map(async url => Number((await cache.match(url))?.headers.get('X-Size') ?? 0)));
  return sizes.reduce((sum, size) => sum + size, 0);
}

export async function remove(urls) {
  const cache = await open();
  await Promise.all(urls.map(url => cache.delete(url)));
}

export const clear = () => caches.delete('offline-map');
