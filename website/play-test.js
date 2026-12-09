// Highlights the active Google Play closed-testing step (1 -> 2 -> 3) while keeping every step clickable.
(() => {
  const list = document.getElementById('play-steps');
  if (!list) return;
  const buttons = Array.from(list.querySelectorAll('[data-play-step]'));
  if (!buttons.length) return;

  const key = 'kt_play_test_step';
  let current = 1;

  function render(step) {
    current = Math.min(3, Math.max(1, step));
    for (const btn of buttons) {
      const n = Number(btn.dataset.playStep);
      btn.classList.toggle('is-done', n < current);
      btn.classList.toggle('is-current', n === current);
      btn.classList.toggle('is-upcoming', n > current);
      if (n === current) {
        btn.setAttribute('aria-current', 'step');
      } else {
        btn.removeAttribute('aria-current');
      }
    }
  }

  try {
    const saved = Number(localStorage.getItem(key));
    if (saved >= 1 && saved <= 3) render(saved);
  } catch {}

  for (const btn of buttons) {
    btn.addEventListener('click', () => {
      const clicked = Number(btn.dataset.playStep);
      const next = Math.min(3, clicked + 1);
      if (next <= current) return;
      try { localStorage.setItem(key, String(next)); } catch {}
      // Update after the click triggers navigation so the clicked link opens cleanly.
      setTimeout(() => render(next), 0);
    });
  }
})();
