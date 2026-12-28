// IndexedDB heeft geen .NET-API; dit is de kleinst mogelijke brug. Waarden zijn JSON-teksten uit C#.
const stores = ['activities', 'routes', 'tracks', 'settings'];
let database;

// Andere tabbladen houden activiteiten in het geheugen en moeten het weten als er iets verandert.
const others = new BroadcastChannel('runners-app');

export const listen = listener => others.onmessage = () => listener.invokeMethodAsync('OnChangedElsewhere');

function open() {
  return database ??= new Promise((resolve, reject) => {
    const request = indexedDB.open('runners-app', 1);
    request.onupgradeneeded = () => {
      for (const store of stores) {
        if (!request.result.objectStoreNames.contains(store)) {
          request.result.createObjectStore(store);
        }
      }
    };
    request.onsuccess = () => {
      // Laat een nieuwere versie in een ander tabblad niet wachten.
      request.result.onversionchange = () => {
        request.result.close();
        database = undefined;
      };
      resolve(request.result);
    };
    request.onerror = () => {
      database = undefined;
      reject(request.error);
    };
  });
}

function completed(transaction) {
  return new Promise((resolve, reject) => {
    transaction.oncomplete = () => {
      others.postMessage('changed');
      resolve(true);
    };
    transaction.onerror = transaction.onabort = () => reject(transaction.error);
  });
}

async function read(store, action) {
  const request = action((await open()).transaction(store).objectStore(store));
  return new Promise((resolve, reject) => {
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });
}

// Als bytes: teksten gaan anders nog een keer als JSON verpakt naar .NET, en dat is bij jaren aan loopjes veel werk.
export const getAll = async store => new TextEncoder().encode(`[${(await read(store, s => s.getAll())).join(',')}]`);

export const get = async (store, key) => await read(store, s => s.get(key)) ?? null;

export async function write(names, keys, values) {
  if (names.length === 0) {
    return true;
  }

  const transaction = (await open()).transaction([...new Set(names)], 'readwrite');
  const done = completed(transaction);
  names.forEach((name, i) => {
    const store = transaction.objectStore(name);
    if (values[i] === null) {
      store.delete(keys[i]);
    } else {
      store.put(values[i], keys[i]);
    }
  });
  // Meteen vastleggen: wordt de app nu weggeveegd, dan is dit toch bewaard.
  transaction.commit?.();
  return done;
}

export async function clear() {
  const transaction = (await open()).transaction(stores, 'readwrite');
  const done = completed(transaction);
  stores.forEach(store => transaction.objectStore(store).clear());
  return done;
}

export const persist = async () =>
  (await navigator.storage?.persisted?.()) || (await navigator.storage?.persist?.()) || false;
