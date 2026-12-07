// Syncs the three restriction level buttons with the comparison table and tailored download CTA.
(() => {
  const section = document.getElementById('levels');
  if (!section) return;

  const levels = [
    {
      id: 'light',
      summary: 'A quick gambling filter you can turn off or uninstall anytime. No account removal or pairing, and ready for app stores.',
      ctaText: 'Get Light for Android (APK)',
      ctaHref: '/get-android#on-your-phone',
      secondaryText: null,
      secondaryHref: null,
      note: 'Quick local VPN setup. Google Play, Windows and Apple editions coming soon.',
    },
    {
      id: 'standard',
      summary: 'Adds a 7-day wait or trusted-person PIN and optional email alerts while keeping quick setup and your Windows admin rights.',
      ctaText: 'Get Standard for Android (APK)',
      ctaHref: '/get-android#on-your-phone',
      secondaryText: null,
      secondaryHref: null,
      note: 'Quick setup with 7-day wait or PIN. Google Play, Windows and Apple editions coming soon.',
    },
    {
      id: 'strict',
      summary: 'Our full lock: Android device-owner mode or a Windows standard account so KeepTomorrow cannot be stopped or uninstalled on impulse.',
      ctaText: 'Get Strict for Android (APK)',
      ctaHref: '/get-android',
      secondaryText: 'Read Strict setup guide',
      secondaryHref: '/android-setup',
      note: 'Device-owner lock on Android. Windows Strict installer coming soon.',
    },
  ];

  const summaryEl = document.getElementById('level-summary');
  const ctaEl = document.getElementById('level-cta');
  const secondaryEl = document.getElementById('level-cta-secondary');
  const noteEl = document.getElementById('level-cta-note');
  const stops = [...section.querySelectorAll('[data-level-stop]')];
  const cols = [...section.querySelectorAll('[data-level-col]')];

  function select(index) {
    const clamped = Math.max(0, Math.min(levels.length - 1, Number(index) || 0));
    const current = levels[clamped];
    section.dataset.level = current.id;
    if (summaryEl) summaryEl.textContent = current.summary;
    if (ctaEl) {
      ctaEl.textContent = current.ctaText;
      ctaEl.href = current.ctaHref;
    }
    if (secondaryEl) {
      if (current.secondaryText && current.secondaryHref) {
        secondaryEl.textContent = current.secondaryText;
        secondaryEl.href = current.secondaryHref;
        secondaryEl.hidden = false;
      } else {
        secondaryEl.hidden = true;
      }
    }
    if (noteEl) noteEl.textContent = current.note;
    stops.forEach((btn, i) => {
      const active = i === clamped;
      btn.classList.toggle('is-active', active);
      btn.setAttribute('aria-pressed', active ? 'true' : 'false');
    });
    cols.forEach((el) => {
      el.classList.toggle('is-active', el.dataset.levelCol === current.id);
    });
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

  select(2);
})();
