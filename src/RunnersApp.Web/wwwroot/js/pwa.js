// Registreert de service worker en laat de gebruiker kiezen wanneer een nieuwe versie ingaat.
if ('serviceWorker' in navigator) {
  const banner = document.getElementById('update-banner');
  let waiting = null;

  const offer = worker => {
    waiting = worker;
    banner.hidden = false;
  };

  navigator.serviceWorker.register('service-worker.js', { updateViaCache: 'none' }).then(registration => {
    if (registration.waiting && navigator.serviceWorker.controller) {
      offer(registration.waiting);
    }

    registration.addEventListener('updatefound', () => {
      const worker = registration.installing;
      worker.addEventListener('statechange', () => {
        // Zonder controller is dit de eerste installatie, geen update.
        if (worker.state === 'installed' && navigator.serviceWorker.controller) {
          offer(worker);
        }
      });
    });
  });

  // Alleen het tabblad waarin is geklikt herlaadt; een opname elders loopt gewoon door.
  document.getElementById('update-now').addEventListener('click', () => {
    navigator.serviceWorker.addEventListener('controllerchange', () => location.reload(), { once: true });
    waiting?.postMessage('skip-waiting');
  });
  document.getElementById('update-later').addEventListener('click', () => banner.hidden = true);
}
