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
    if (svg.includes('<image')) {
      // Safari laat de kaart in de afbeelding de eerste keer soms weg; de tweede keer staat hij er wel.
      await new Promise(resolve => setTimeout(resolve, 150));
      canvas.getContext('2d').drawImage(image, 0, 0);
    }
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

  const files = svg ? [new File([await toPng(svg)], fileName, { type: 'image/png' })] : [];
  const withImage = { title, text: `${text}\n${url}`, files };
  try {
    await navigator.share(svg && navigator.canShare?.(withImage) ? withImage : { title, text, url });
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

// Tot wanneer er iets wordt ingedrukt. De klik komt net na het loslaten. Soms blijft het loslaten uit,
// zoals bij een keuzelijst; na anderhalve seconde is het ook geen tik meer.
let pressedUntil = 0;
const pressFor = ms => () => pressedUntil = performance.now() + ms;
document.addEventListener('pointerdown', pressFor(1500), true);
document.addEventListener('pointerup', pressFor(50), true);
document.addEventListener('pointercancel', pressFor(0), true);

export async function released() {
  while (performance.now() < pressedUntil) {
    await new Promise(resolve => setTimeout(resolve, 25));
  }
}

export const focusFirstProblem = () => document.querySelector('[aria-invalid=true]')?.focus();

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

export const getPosition = () => new Promise(resolve => {
  if (navigator.geolocation) {
    navigator.geolocation.getCurrentPosition(
      ({ coords }) => resolve([coords.latitude, coords.longitude]),
      () => resolve(null),
      { enableHighAccuracy: true, maximumAge: 30_000, timeout: 15_000 });
  } else {
    resolve(null);
  }
});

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

// Het fluitje voor een telefoon die op slot gaat: een lang geluid met het hele schema erin (WhistleTrack.cs).
let track = null;
let trackListener = null;

// Wat de app wil. Doet het geluid iets anders, dan kwam dat van buiten: het vergrendelscherm, een
// telefoontje of een koptelefoon die wegvalt.
let trackShouldPlay = false;

// Het moment waarop de groep begon, of null als de loper alleen loopt.
let groupStart = null;
let lastCorrection = 0;

async function startTrack() {
  trackShouldPlay = true;
  try {
    await track.play();
    return true;
  } catch {
    trackShouldPlay = false;
    return false;
  }
}

// Net als bij unlockAudio: rechtstreeks in de tik, omdat Safari het afspelen anders kan weigeren.
function playInTap(event) {
  if (track && event.target.closest?.('[data-play-track]')) {
    startTrack();
  }
}

// In een groep bepaalt de klok waar het geluid is, ook na een telefoontje of terugspoelen op het
// vergrendelscherm. Zo klinkt het fluitje bij iedereen tegelijk.
function keepInStep() {
  if (groupStart === null || !track || track.paused || performance.now() - lastCorrection < 2_000) {
    return;
  }

  const place = Math.max(0, (Date.now() - groupStart) / 1_000);
  if (place < track.duration && Math.abs(track.currentTime - place) > 0.15) {
    lastCorrection = performance.now();
    track.currentTime = place;
  }
}

export function followGroup(startedAt) {
  groupStart = startedAt;
  lastCorrection = 0;
  setLockScreenButtons();
}

function setLockScreenButtons() {
  const inGroup = groupStart !== null;
  // Zonder eigen afhandeling pauzeert de browser zelf. In een groep doet die knop dus niets.
  navigator.mediaSession?.setActionHandler('pause', track && inGroup ? () => { } : null);
  navigator.mediaSession?.setActionHandler('nexttrack', track && !inGroup ? () => trackListener.invokeMethodAsync('OnTrackSkipped') : null);
}

export function loadTrack(listener, title, header, quiet, sounds, cues, position) {
  unloadTrack();

  // Een Blob verwijst naar zijn delen; de stilte staat dus maar een keer in het geheugen.
  const quietBlob = new Blob([quiet]);
  const soundBlobs = sounds.map(sound => new Blob([sound]));
  const parts = [header];
  for (const { sound, quietBytes } of cues) {
    parts.push(soundBlobs[sound]);
    for (let left = quietBytes; left > 0; left -= quietBlob.size) {
      parts.push(left < quietBlob.size ? quietBlob.slice(0, left) : quietBlob);
    }
  }

  const audio = new Audio(URL.createObjectURL(new Blob(parts, { type: 'audio/wav' })));
  audio.preload = 'auto';
  audio.addEventListener('loadedmetadata', () => audio.currentTime = position, { once: true });
  const report = playing => {
    if (audio === track && !audio.ended && playing !== trackShouldPlay) {
      trackShouldPlay = playing;
      listener.invokeMethodAsync('OnTrackToggled', playing);
    }
  };
  audio.addEventListener('play', () => report(true));
  audio.addEventListener('pause', () => report(false));
  // Anders begint het schema opnieuw als iemand op het vergrendelscherm nog eens op afspelen tikt.
  audio.addEventListener('ended', () => audio === track && unloadTrack());
  for (const event of ['playing', 'seeked', 'timeupdate']) {
    audio.addEventListener(event, keepInStep);
  }

  track = audio;
  trackListener = listener;
  document.addEventListener('click', playInTap, true);

  if (navigator.mediaSession) {
    navigator.mediaSession.metadata = new MediaMetadata({ title, artist: 'Runners App' });
  }

  setLockScreenButtons();
}

export async function playTrack(position) {
  if (!track) {
    return false;
  }

  // Een klein verschil laten staan: springen hoor je, een halve seconde niet.
  if (Math.abs(track.currentTime - position) > 0.5) {
    track.currentTime = position;
  }

  return await startTrack();
}

export function pauseTrack() {
  trackShouldPlay = false;
  track?.pause();
}

export function unloadTrack() {
  const audio = track;
  track = null;
  trackShouldPlay = false;
  groupStart = null;
  document.removeEventListener('click', playInTap, true);
  if (audio) {
    audio.pause();
    URL.revokeObjectURL(audio.src);
    audio.removeAttribute('src');
    audio.load();
    setLockScreenButtons();
  }
}
