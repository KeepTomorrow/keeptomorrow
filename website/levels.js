// Syncs the three restriction level buttons with the comparison table and download dock.
(() => {
  const section = document.getElementById('levels');
  if (!section) return;

  const i18n = window.KT_I18N;
  const t = (key, fallback) => (i18n ? i18n.t(key) : fallback);
  const href = (path) => (i18n ? i18n.href(path) : path);

  const levels = [
    {
      id: 'light',
      badge: t('levelLightBadge', 'Light'),
      heading: t('levelLightHeading', 'Filter only'),
      summary: t('levelLightSummary', 'A quick gambling filter you can turn off or uninstall anytime. No account removal or pairing, available via Google Play closed testing, direct APK and Windows.'),
      ctaText: t('levelLightCta', 'Join Google Play closed testing'),
      ctaHref: href('/get-android#play-testing'),
      secondaryText: t('levelLightSecondary', 'Or download Android APK directly'),
      secondaryHref: href('/get-android#on-your-phone'),
      note: t('levelLightNote', 'Quick local VPN setup via Google Play closed test, Android APK and Windows 10/11. Apple coming soon.'),
    },
    {
      id: 'standard',
      badge: t('levelStandardBadge', 'Standard'),
      heading: t('levelStandardHeading', 'PIN or 7-day wait'),
      summary: t('levelStandardSummary', 'Adds a 7-day wait or trusted-person PIN and optional email alerts while keeping quick setup and your Windows admin rights.'),
      ctaText: t('levelStandardCta', 'Join Google Play closed testing'),
      ctaHref: href('/get-android#play-testing'),
      secondaryText: t('levelStandardSecondary', 'Or download Android APK directly'),
      secondaryHref: href('/get-android#on-your-phone'),
      note: t('levelStandardNote', 'Quick setup with 7-day wait or PIN via Google Play closed test, Android APK and Windows 10/11. Apple coming soon.'),
    },
    {
      id: 'strict',
      badge: t('levelStrictBadge', 'Strict'),
      heading: t('levelStrictHeading', 'Full device lock'),
      summary: t('levelStrictSummary', 'Our full lock: Android device-owner mode or a Windows standard account so KeepTomorrow cannot be stopped or uninstalled on impulse.'),
      ctaText: t('levelStrictCta', 'Download Strict for Android'),
      ctaHref: href('/get-android'),
      secondaryText: t('levelStrictSecondary', 'Read Strict setup guide'),
      secondaryHref: href('/android-setup'),
      note: t('levelStrictNote', 'Device-owner lock on Android (APK) and Windows 10/11 installer.'),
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
