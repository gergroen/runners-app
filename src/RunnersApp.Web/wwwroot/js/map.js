// Gebaren op de kaart. Tijdens een gebaar schuift alleen het beeld mee met de vinger; wat er daarna in
// beeld komt, rekent MapWindow.cs uit.

const tapDistance = 8;
const still = { scale: 1, x: 0, y: 0 };

export function attach(svg, listener) {
  const ending = new AbortController();
  const pointers = new Map();
  let view = still;
  let base = still;
  let from = null;
  let handle = null;
  let moved = false;

  const call = (name, ...args) => {
    if (!ending.signal.aborted) {
      listener.invokeMethodAsync(name, ...args);
    }
  };

  const place = event => {
    const box = svg.getBoundingClientRect();
    return { x: event.clientX - box.left, y: event.clientY - box.top };
  };

  // Het midden van de vingers, en hoe ver ze uit elkaar staan.
  const measure = () => {
    const [a, b = a] = [...pointers.values()];
    return { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2, size: Math.hypot(a.x - b.x, a.y - b.y) };
  };

  const show = () => {
    const layer = svg.querySelector('.moving');
    if (layer) {
      layer.style.transform = view === still ? '' : `translate(${view.x}px, ${view.y}px) scale(${view.scale})`;
    }
  };

  const shiftHandle = (element, x, y) => element.firstElementChild.style.transform = x || y ? `translate(${x}px, ${y}px)` : '';

  const down = event => {
    if (event.button !== 0) {
      return;
    }

    svg.setPointerCapture(event.pointerId);
    if (pointers.size === 0) {
      view = still;
      moved = false;
      handle = event.target.closest('[data-stop]');
    } else {
      // Een tweede vinger: dan is het zoomen, geen tik en geen punt verslepen.
      moved = true;
      if (handle) {
        shiftHandle(handle, 0, 0);
        handle = null;
      }
    }

    pointers.set(event.pointerId, place(event));
    base = view;
    from = measure();
  };

  const move = event => {
    if (!pointers.has(event.pointerId)) {
      return;
    }

    pointers.set(event.pointerId, place(event));
    const to = measure();
    if (!moved && Math.hypot(to.x - from.x, to.y - from.y) < tapDistance) {
      return;
    }

    moved = true;
    if (handle) {
      shiftHandle(handle, to.x - from.x, to.y - from.y);
      return;
    }

    const factor = from.size && to.size ? to.size / from.size : 1;
    view = {
      scale: base.scale * factor,
      x: to.x + (base.x - from.x) * factor,
      y: to.y + (base.y - from.y) * factor
    };
    show();
  };

  const up = event => {
    if (!pointers.has(event.pointerId)) {
      return;
    }

    const at = place(event);
    pointers.delete(event.pointerId);
    if (pointers.size > 0) {
      base = view;
      from = measure();
    } else if (handle) {
      const stop = Number(handle.dataset.stop);
      if (moved) {
        call('OnStopMoved', stop, at.x - from.x, at.y - from.y);
      } else {
        call('OnStopTapped', stop);
      }
    } else if (moved) {
      call('OnMoved', view.scale, view.x, view.y);
    } else if (event.type === 'pointerup') {
      call('OnTapped', at.x, at.y);
    }
  };

  const wheel = event => {
    event.preventDefault();
    const { x, y } = place(event);
    call('OnZoomed', -event.deltaY * (event.deltaMode ? 30 : 1) / 300, x, y);
  };

  const key = event => {
    const { width, height } = svg.getBoundingClientRect();
    const shift = { ArrowLeft: [60, 0], ArrowRight: [-60, 0], ArrowUp: [0, 60], ArrowDown: [0, -60] }[event.key];
    const stop = event.target.closest('[data-stop]');
    if (shift) {
      call('OnMoved', 1, ...shift);
    } else if (event.key === '+' || event.key === '=') {
      call('OnZoomed', 1, width / 2, height / 2);
    } else if (event.key === '-') {
      call('OnZoomed', -1, width / 2, height / 2);
    } else if (event.key === 'Enter' && stop) {
      call('OnStopTapped', Number(stop.dataset.stop));
    } else if (event.key === 'Enter') {
      call('OnTapped', width / 2, height / 2);
    } else {
      return;
    }

    event.preventDefault();
  };

  const { signal } = ending;
  svg.addEventListener('pointerdown', down, { signal });
  svg.addEventListener('pointermove', move, { signal });
  svg.addEventListener('pointerup', up, { signal });
  svg.addEventListener('pointercancel', up, { signal });
  svg.addEventListener('wheel', wheel, { signal, passive: false });
  svg.addEventListener('keydown', key, { signal });
  // Lang indrukken opent anders het menu van de browser.
  svg.addEventListener('contextmenu', event => event.preventDefault(), { signal });

  window.addEventListener('online', () => call('OnOnline'), { signal });

  const observer = new ResizeObserver(([{ contentRect }]) => call('OnResized', contentRect.width, contentRect.height));
  observer.observe(svg);

  return {
    // De nieuwe tekening staat er: het meeschuiven vervalt, ook als er alweer een volgend gebaar bezig is.
    settle() {
      view = still;
      base = still;
      if (pointers.size > 0) {
        from = measure();
      }

      show();
      for (const element of svg.querySelectorAll('[data-stop]')) {
        if (element !== handle || pointers.size === 0) {
          shiftHandle(element, 0, 0);
        }
      }
    },
    detach() {
      ending.abort();
      observer.disconnect();
    }
  };
}
