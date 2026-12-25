// Monthly running cost breakdown (EUR) and live anonymous-by-default supporter list.
// Uses SVG attribute widths (no inline styles) to stay compliant with strict CSP (default-src 'self').
const MONTHLY_COSTS = [
  { key: 'dev', eur: 220 },
  { key: 'infra', eur: 30 },
  { key: 'licenses', eur: 20 },
  { key: 'hosting', eur: 15 },
];

const MONTHLY_TOTAL_EUR = MONTHLY_COSTS.reduce((sum, item) => sum + item.eur, 0);

function formatEur(amount, decimals = 2) {
  return `€${amount.toFixed(decimals)}`;
}

function renderCostBar() {
  let cursor = 0;
  for (let i = 0; i < MONTHLY_COSTS.length; i++) {
    const item = MONTHLY_COSTS[i];
    const rect = document.querySelector(`[data-seg="${item.key}"]`);
    const width = i === MONTHLY_COSTS.length - 1
      ? Math.max(0, 1000 - cursor)
      : Math.round((item.eur / MONTHLY_TOTAL_EUR) * 1000);
    if (rect) {
      rect.setAttribute('x', String(cursor));
      rect.setAttribute('width', String(width));
    }
    cursor += width;
  }
}

renderCostBar();

function formatMoney(cents, currency) {
  const amount = (cents / 100).toFixed(cents % 100 === 0 ? 0 : 2);
  const code = (currency || 'eur').toUpperCase();
  if (code === 'EUR') return `€${amount}`;
  if (code === 'USD') return `$${amount}`;
  if (code === 'GBP') return `£${amount}`;
  return `${amount} ${code}`;
}

function formatDate(unixSeconds) {
  try {
    const loc = window.KT_I18N?.intl || 'en';
    return new Intl.DateTimeFormat(loc, { month: 'short', year: 'numeric' }).format(new Date(unixSeconds * 1000));
  } catch {
    return '';
  }
}

async function loadSupporters() {
  const i18n = window.KT_I18N;
  const t = (key, vars, fallback) => (i18n ? i18n.t(key, vars) : fallback);
  const listEl = document.getElementById('supporter-list');
  const labelEl = document.getElementById('coverage-label');
  const pctEl = document.getElementById('coverage-pct');
  const fillEl = document.getElementById('coverage-fill');

  try {
    const res = await fetch('/api/supporters');
    if (!res.ok) throw new Error('status');
    const data = await res.json();

    const raisedEur = (data.total_cents || 0) / 100;
    const pct = Math.min(100, Math.round((raisedEur / MONTHLY_TOTAL_EUR) * 100));
    if (labelEl) {
      labelEl.textContent = t(
        'supportCoverage',
        { raised: formatEur(raisedEur), target: MONTHLY_TOTAL_EUR },
        `Contributions received so far: ${formatEur(raisedEur)} (monthly target: €${MONTHLY_TOTAL_EUR}/mo)`
      );
    }
    if (pctEl) pctEl.textContent = `${pct}%`;
    if (fillEl) fillEl.setAttribute('width', String(Math.round((pct / 100) * 1000)));

    if (!listEl) return;
    listEl.textContent = '';
    const items = Array.isArray(data.supporters) ? data.supporters : [];
    if (items.length === 0) {
      const li = document.createElement('li');
      li.className = 'supporter-empty';
      li.textContent = t('supportEmpty', null, 'No contributions recorded yet. You can be the first supporter.');
      listEl.appendChild(li);
      return;
    }

    for (const s of items) {
      const li = document.createElement('li');
      const nameSpan = document.createElement('span');
      nameSpan.className = 'supporter-name';
      nameSpan.textContent = s.name || t('supportAnonymous', null, 'Anonymous');

      const metaSpan = document.createElement('span');
      metaSpan.className = 'supporter-meta';
      const dateStr = formatDate(s.created_at);
      metaSpan.textContent = dateStr
        ? `${formatMoney(s.amount_cents, s.currency)} · ${dateStr}`
        : formatMoney(s.amount_cents, s.currency);

      li.appendChild(nameSpan);
      li.appendChild(metaSpan);
      listEl.appendChild(li);
    }
  } catch {
    if (listEl) {
      listEl.textContent = '';
      const li = document.createElement('li');
      li.className = 'supporter-empty';
      li.textContent = t('supportUnavailable', null, 'Supporter list is temporarily unavailable.');
      listEl.appendChild(li);
    }
  }
}

loadSupporters();
