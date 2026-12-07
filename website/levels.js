// Interactive restriction level slider synced with the plan comparison table.
(() => {
  const section = document.getElementById('levels');
  if (!section) return;

  const levels = [
    {
      id: 'light',
      name: 'Light',
      summary: 'A quick gambling filter you can turn off or uninstall anytime. No account removal or pairing, and ready for app stores.',
    },
    {
      id: 'standard',
      name: 'Standard',
      summary: 'Adds a 7-day wait or trusted-person PIN and optional email alerts while keeping quick setup and your Windows admin rights.',
    },
    {
      id: 'strict',
      name: 'Strict',
      summary: 'Our full lock: Android device-owner mode or a Windows standard account so KeepTomorrow cannot be stopped or uninstalled on impulse.',
    },
  ];

  const range = document.getElementById('level-range');
  const summaryEl = document.getElementById('level-summary');
  const stops = [...section.querySelectorAll('[data-level-stop]')];
  const cols = [...section.querySelectorAll('[data-level-col]')];

  function select(index) {
    const clamped = Math.max(0, Math.min(levels.length - 1, Number(index) || 0));
    const current = levels[clamped];
    section.dataset.level = current.id;
    if (range) {
      range.value = String(clamped);
      range.setAttribute('aria-valuetext', `${current.name} (Free)`);
    }
    if (summaryEl) summaryEl.textContent = current.summary;
    stops.forEach((btn, i) => {
      const active = i === clamped;
      btn.classList.toggle('is-active', active);
      btn.setAttribute('aria-pressed', active ? 'true' : 'false');
    });
    cols.forEach((el) => {
      el.classList.toggle('is-active', el.dataset.levelCol === current.id);
    });
  }

  if (range) {
    range.addEventListener('input', () => select(range.value));
    range.addEventListener('change', () => select(range.value));
  }

  stops.forEach((btn, i) => {
    btn.addEventListener('click', () => select(i));
  });

  section.querySelectorAll('[data-level-pick]').forEach((btn) => {
    btn.addEventListener('click', () => {
      const idx = levels.findIndex((item) => item.id === btn.dataset.levelPick);
      if (idx >= 0) select(idx);
    });
  });

  select(range ? range.value : 2);
})();
