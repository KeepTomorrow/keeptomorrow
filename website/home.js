// The unlock timeline: today, the six days after it, and the day it opens.
const i18n = window.KT_I18N;
const dateLocale = i18n?.intl || 'en-GB';
const numLocale = i18n?.numIntl || 'en-US';
const t = (key, vars) => (i18n ? i18n.t(key, vars) : key);

const day = (offset) => {
  const date = new Date();
  date.setDate(date.getDate() + offset);
  return date;
};
const weekday = new Intl.DateTimeFormat(dateLocale, { weekday: 'short' });
const full = new Intl.DateTimeFormat(dateLocale, { weekday: 'long', day: 'numeric', month: 'long' });

document.querySelectorAll('.days li').forEach((li, i) => {
  li.textContent = weekday.format(day(i));
});
const whenEl = document.getElementById('when');
if (whenEl) {
  whenEl.textContent = i18n
    ? t('whenTemplate', { start: full.format(day(0)), end: full.format(day(7)) })
    : `Ask on ${full.format(day(0))} and you can unlock on ${full.format(day(7))}.`;
}

// Top bar trackers: estimated worldwide losses today (WHO / H2 Gambling Capital ~$536B/yr)
// plus live blocklist counts from /api/stats.
const LOSS_PER_SEC = 536_000_000_000 / (365 * 24 * 3600);
const intFmt = new Intl.NumberFormat(numLocale);
const shortDate = new Intl.DateTimeFormat(dateLocale, { day: 'numeric', month: 'short', year: 'numeric' });
const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;

const lossesEl = document.getElementById('stat-losses');
const blockedEl = document.getElementById('stat-blocked');
const updatedEl = document.getElementById('stat-updated');
const addedEl = document.getElementById('stat-added');

function setOdometer(el, text, label) {
  if (!el) return;
  if (label) el.setAttribute('aria-label', label);
  else el.removeAttribute('aria-label');

  if (reducedMotion) {
    el.textContent = text;
    return;
  }

  const chars = [...text];
  let odo = el.firstElementChild;
  const cells = odo && odo.classList.contains('odo') ? [...odo.children] : [];
  const sameShape =
    cells.length === chars.length &&
    chars.every((ch, i) => (ch >= '0' && ch <= '9') === cells[i].classList.contains('digit-slot'));

  if (!sameShape) {
    odo = document.createElement('span');
    odo.className = 'odo';
    odo.setAttribute('aria-hidden', 'true');
    chars.forEach((ch) => {
      if (ch >= '0' && ch <= '9') {
        const slot = document.createElement('span');
        slot.className = 'digit-slot';
        const reel = document.createElement('span');
        reel.className = `digit-reel d${ch}`;
        for (let d = 0; d <= 9; d++) {
          const n = document.createElement('span');
          n.textContent = String(d);
          reel.appendChild(n);
        }
        slot.appendChild(reel);
        odo.appendChild(slot);
      } else {
        const sep = document.createElement('span');
        sep.textContent = ch;
        odo.appendChild(sep);
      }
    });
    el.replaceChildren(odo);
    if (!label) el.setAttribute('aria-label', text);
    return;
  }

  chars.forEach((ch, i) => {
    if (ch >= '0' && ch <= '9') {
      cells[i].firstElementChild.className = `digit-reel d${ch}`;
    } else {
      cells[i].textContent = ch;
    }
  });
  if (!label) el.setAttribute('aria-label', text);
}

function lossesToday(offsetSec = 0) {
  const now = new Date();
  const sec =
    now.getUTCHours() * 3600 +
    now.getUTCMinutes() * 60 +
    now.getUTCSeconds() +
    now.getUTCMilliseconds() / 1000 +
    offsetSec;
  return Math.max(0, Math.round(sec * LOSS_PER_SEC));
}

function renderLosses(offsetSec = 0) {
  const amount = lossesToday(offsetSec);
  const formatted = `$${intFmt.format(amount)}`;
  const aria = i18n ? t('lossesAria', { amount: formatted }) : `${formatted} estimated lost to gambling worldwide today`;
  setOdometer(lossesEl, formatted, aria);
}

function formatUpdated(iso) {
  const then = Date.parse(iso);
  if (Number.isNaN(then)) return null;
  const hours = Math.floor((Date.now() - then) / 3_600_000);
  if (hours < 1) return i18n ? t('updatedJustNow') : 'Just now';
  if (hours < 24) return i18n ? t('updatedToday') : 'Today';
  const days = Math.floor(hours / 24);
  if (days === 1) return i18n ? t('updatedYesterday') : 'Yesterday';
  if (days < 7) return i18n ? i18n.plural('updatedDaysAgo', days) : `${days} days ago`;
  return shortDate.format(new Date(then));
}

// Start one step behind and settle right away so the bar has a quiet first roll.
let firstLoad = true;
renderLosses(-1);
requestAnimationFrame(() => requestAnimationFrame(() => renderLosses(0)));

setInterval(() => {
  if (!document.hidden) renderLosses(0);
}, reducedMotion ? 5000 : 1000);

document.addEventListener('visibilitychange', () => {
  if (!document.hidden) renderLosses(0);
});

async function refreshStats() {
  try {
    const response = await fetch('/api/stats');
    if (!response.ok) return;
    const data = await response.json();

    if (typeof data.blocked === 'number' && data.blocked > 0) {
      if (firstLoad && !reducedMotion) {
        setOdometer(blockedEl, intFmt.format(Math.max(0, data.blocked - 12)));
        requestAnimationFrame(() => requestAnimationFrame(() => setOdometer(blockedEl, intFmt.format(data.blocked))));
      } else {
        setOdometer(blockedEl, intFmt.format(data.blocked));
      }
    }

    if (typeof data.updatedAt === 'string' && updatedEl) {
      const label = formatUpdated(data.updatedAt);
      if (label) updatedEl.textContent = label;
    }

    if (addedEl) {
      if (typeof data.added === 'number' && data.added > 0) {
        addedEl.hidden = false;
        const count = intFmt.format(data.added);
        const label = i18n ? t('addedLabel', { count }) : `${count} addresses added in the last 7 days`;
        if (firstLoad && !reducedMotion) {
          const start = Math.max(0, data.added - Math.min(data.added, 5));
          setOdometer(addedEl, `+${intFmt.format(start)}`, label);
          requestAnimationFrame(() => requestAnimationFrame(() => setOdometer(addedEl, `+${intFmt.format(data.added)}`, label)));
        } else {
          setOdometer(addedEl, `+${intFmt.format(data.added)}`, label);
        }
      } else {
        addedEl.hidden = true;
      }
    }

    firstLoad = false;
  } catch {
    // Keep the static fallback values when offline or served without the Worker.
  }
}

refreshStats();
setInterval(() => {
  if (!document.hidden) refreshStats();
}, 5 * 60 * 1000);
