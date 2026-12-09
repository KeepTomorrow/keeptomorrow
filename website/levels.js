// Syncs the three restriction level buttons with the comparison table and download dock.
(() => {
  const section = document.getElementById('levels');
  if (!section) return;

  const levels = [
    {
      id: 'light',
      badge: 'Light',
      heading: 'Filter only',
      summary: 'A quick gambling filter you can turn off or uninstall anytime. No account removal or pairing, available via Google Play closed testing, direct APK and Windows.',
      ctaText: 'Join Google Play closed testing',
      ctaHref: '/get-android#play-testing',
      secondaryText: 'Or download Android APK directly',
      secondaryHref: '/get-android#on-your-phone',
      note: 'Quick local VPN setup via Google Play closed test, Android APK and Windows 10/11. Apple coming soon.',
    },
    {
      id: 'standard',
      badge: 'Standard',
      heading: 'PIN or 7-day wait',
      summary: 'Adds a 7-day wait or trusted-person PIN and optional email alerts while keeping quick setup and your Windows admin rights.',
      ctaText: 'Join Google Play closed testing',
      ctaHref: '/get-android#play-testing',
      secondaryText: 'Or download Android APK directly',
      secondaryHref: '/get-android#on-your-phone',
      note: 'Quick setup with 7-day wait or PIN via Google Play closed test, Android APK and Windows 10/11. Apple coming soon.',
    },
    {
      id: 'strict',
      badge: 'Strict',
      heading: 'Full device lock',
      summary: 'Our full lock: Android device-owner mode or a Windows standard account so KeepTomorrow cannot be stopped or uninstalled on impulse.',
      ctaText: 'Download Strict for Android',
      ctaHref: '/get-android',
      secondaryText: 'Read Strict setup guide',
      secondaryHref: '/android-setup',
      note: 'Device-owner lock on Android (APK) and Windows 10/11 installer.',
    },
  ];

  const summaryEl = document.getElementById('level-summary');
  const badgeEl = document.getElementById('level-badge');
  const headingEl = document.getElementById('level-cta-heading');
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
    if (badgeEl) badgeEl.textContent = current.badge;
    if (headingEl) headingEl.textContent = current.heading;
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
