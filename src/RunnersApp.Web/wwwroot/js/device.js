let watchId = null;
let stayAwake = false;
let wakeLock = null;
let audio = null;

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

const toPicked = (name, blob) => ({ name, size: blob.size, content: DotNet.createJSObjectReference(blob) });

export function takeFiles(input) {
  const files = [...input.files].map(file => toPicked(file.name, file));
  // Leeg maken, anders geeft hetzelfde bestand opnieuw kiezen geen melding.
  input.value = '';
  return files;
}

// In stukken lezen: een export van Apple Gezondheid past niet in het geheugen van een telefoon.
export const readBlob = async (blob, start, end) => new Uint8Array(await blob.slice(start, end).arrayBuffer());

// De service worker zet gedeelde bestanden klaar in deze cache (zie service-worker.published.js).
export async function takeShared() {
  const cache = await caches.open('shared-inbox');
  const response = await cache.match('content');
  if (!response) {
    return null;
  }

  const { text, names } = await response.json();
  const files = await Promise.all(names.map(async (name, index) =>
    toPicked(name, await (await cache.match(`file-${index}`)).blob())));
  await caches.delete('shared-inbox');
  return { text, files };
}

async function holdScreen() {
  if (stayAwake && document.visibilityState === 'visible') {
    // Lukt dit niet, dan loopt de opname gewoon door; niet elke browser ondersteunt dit.
    wakeLock = await navigator.wakeLock?.request('screen').catch(() => null) ?? null;
  }
}

export async function keepAwake() {
  stayAwake = true;
  // De browser laat het scherm los zodra de app naar de achtergrond gaat; vraag het daarna opnieuw.
  document.addEventListener('visibilitychange', holdScreen);
  await holdScreen();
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
  await keepAwake();
}

export async function stopWatching() {
  if (watchId !== null) {
    navigator.geolocation.clearWatch(watchId);
    watchId = null;
  }

  stayAwake = false;
  document.removeEventListener('visibilitychange', holdScreen);
  await wakeLock?.release();
  wakeLock = null;
}

// Rechtstreeks in de tik, niet via .NET: vooral Safari staat geluid alleen op dat moment toe. Elke tik,
// want na een telefoontje zet de telefoon het geluid stil.
function unlockAudio() {
  audio ??= new AudioContext();
  if (audio.state !== 'running') {
    audio.resume().catch(() => { });
  }
}

export const enableSound = () => document.addEventListener('click', unlockAudio, true);

export async function disableSound() {
  document.removeEventListener('click', unlockAudio, true);
  const closing = audio;
  audio = null;
  await closing?.close();
}

export async function playSound(samples, sampleRate) {
  if (audio && audio.state !== 'running') {
    // Even wachten: een bluetooth-koptelefoon wordt niet meteen wakker. Daarna komt het signaal te laat.
    await Promise.race([audio.resume().catch(() => { }), new Promise(resolve => setTimeout(resolve, 1_000))]);
  }

  if (audio?.state !== 'running') {
    return false;
  }

  const data = new Float32Array(samples.slice().buffer);
  const buffer = audio.createBuffer(1, data.length, sampleRate);
  buffer.copyToChannel(data, 0);
  const source = new AudioBufferSourceNode(audio, { buffer });
  source.connect(audio.destination);
  source.start();
  return true;
}
