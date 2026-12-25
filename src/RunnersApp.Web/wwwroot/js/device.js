let watchId = null;
let wakeLock = null;

async function toPng(svg) {
  const url = URL.createObjectURL(new Blob([svg], { type: 'image/svg+xml' }));
  try {
    const image = new Image();
    image.src = url;
    await image.decode();
    const canvas = document.createElement('canvas');
    canvas.width = image.naturalWidth;
    canvas.height = image.naturalHeight;
    canvas.getContext('2d').drawImage(image, 0, 0);
    return await new Promise((resolve, reject) =>
      canvas.toBlob(blob => blob ? resolve(blob) : reject(new Error('Geen afbeelding')), 'image/png'));
  } finally {
    URL.revokeObjectURL(url);
  }
}

function save(blob, fileName) {
  const link = document.createElement('a');
  link.href = URL.createObjectURL(blob);
  link.download = fileName;
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
}

export async function share(title, text, url, svg, fileName) {
  if (!navigator.share) {
    return 'unsupported';
  }

  const file = new File([await toPng(svg)], fileName, { type: 'image/png' });
  const withImage = { title, text: `${text}\n${url}`, files: [file] };
  try {
    await navigator.share(navigator.canShare?.(withImage) ? withImage : { title, text, url });
    return 'shared';
  } catch (error) {
    if (error.name === 'AbortError') {
      return 'cancelled';
    }

    throw error;
  }
}

export async function copy(text) {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    return false;
  }
}

export const download = (fileName, type, content) => save(new Blob([content], { type }), fileName);

export const downloadImage = async (fileName, svg) => save(await toPng(svg), fileName);

// De service worker zet gedeelde bestanden klaar in deze cache (zie service-worker.published.js).
export async function takeShared() {
  const cache = await caches.open('shared-inbox');
  const response = await cache.match('content');
  await caches.delete('shared-inbox');
  return response ? await response.json() : null;
}

async function keepAwake() {
  if (watchId !== null && document.visibilityState === 'visible') {
    // Zonder schermvergrendeling loopt de opname door; niet elke browser ondersteunt dit.
    wakeLock = await navigator.wakeLock?.request('screen').catch(() => null) ?? null;
  }
}

export async function watchPosition(listener) {
  await stopWatching();
  if (!navigator.geolocation) {
    await listener.invokeMethodAsync('OnPositionError', 2);
    return;
  }

  watchId = navigator.geolocation.watchPosition(
    ({ coords, timestamp }) => listener.invokeMethodAsync(
      'OnPosition', coords.latitude, coords.longitude, coords.accuracy, coords.altitude, timestamp),
    error => listener.invokeMethodAsync('OnPositionError', error.code),
    { enableHighAccuracy: true, maximumAge: 0, timeout: 20_000 });
  document.addEventListener('visibilitychange', keepAwake);
  await keepAwake();
}

export async function stopWatching() {
  if (watchId !== null) {
    navigator.geolocation.clearWatch(watchId);
    watchId = null;
  }

  document.removeEventListener('visibilitychange', keepAwake);
  await wakeLock?.release();
  wakeLock = null;
}
