// Running cost breakdown (EUR) and live anonymous-by-default supporter list.
// Uses SVG attribute widths (no inline styles) to stay compliant with strict CSP (default-src 'self').
const COSTS = [
  { key: 'apple', annualEur: 92, oneTimeEur: 0, recurring: true },
  { key: 'cert', annualEur: 49, oneTimeEur: 0, recurring: true },
  { key: 'play', annualEur: 0, oneTimeEur: 23, recurring: false },
  { key: 'domain', annualEur: 15, oneTimeEur: 0, recurring: true },
  { key: 'hosting', annualEur: 0, oneTimeEur: 0, recurring: true },
];

const FIRST_YEAR_TOTAL_EUR = COSTS.reduce((s, c) => s + c.annualEur + c.oneTimeEur, 0);
const MONTHLY_RECURRING_EUR = COSTS.reduce((s, c) => s + c.annualEur / 12, 0);

const totalEl = document.getElementById('cost-total');
const subtitleEl = document.getElementById('cost-subtitle');
const tabs = document.querySelectorAll('.cost-tab');

function formatEur(amount, decimals = 2) {
  return `€${amount.toFixed(decimals)}`;
}

function renderCosts(view) {
  const isMonthly = view === 'monthly';
  const values = COSTS.map((item) => ({
    key: item.key,
    amount: isMonthly ? item.annualEur / 12 : item.annualEur + item.oneTimeEur,
    item,
  }));
  const sum = values.reduce((acc, v) => acc + v.amount, 0) || 1;

  if (totalEl) {
    totalEl.textContent = isMonthly ? `${formatEur(MONTHLY_RECURRING_EUR)} / mo` : `€${FIRST_YEAR_TOTAL_EUR}`;
  }
  if (subtitleEl) {
    subtitleEl.textContent = isMonthly
      ? `Recurring costs averaged per month (€${Math.round(MONTHLY_RECURRING_EUR * 12)}/yr; excludes €23 one-time Google Play fee)`
      : `First-year total (recurring ${formatEur(MONTHLY_RECURRING_EUR)}/mo + €23 one-time setup)`;
  }

  let cursor = 0;
  for (const entry of values) {
    const rect = document.querySelector(`[data-seg="${entry.key}"]`);
    const width = Math.round((entry.amount / sum) * 1000);
    if (rect) {
      rect.setAttribute('x', String(cursor));
      rect.setAttribute('width', String(width));
    }
    cursor += width;

    const valEl = document.querySelector(`[data-item="${entry.key}"]`);
    if (valEl) {
      if (entry.key === 'hosting') {
        valEl.textContent = '€0 / mo (free tiers)';
      } else if (isMonthly) {
        valEl.textContent = entry.item.recurring ? `${formatEur(entry.amount)} / mo` : 'One-time (€23)';
      } else {
        valEl.textContent = entry.item.recurring ? `€${entry.item.annualEur} / yr` : `€${entry.item.oneTimeEur} one-time`;
      }
    }
  }

  tabs.forEach((btn) => {
    btn.setAttribute('aria-pressed', String(btn.dataset.view === view));
  });
}

tabs.forEach((btn) => {
  btn.addEventListener('click', () => renderCosts(btn.dataset.view));
});

renderCosts('total');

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
    return new Intl.DateTimeFormat('en', { month: 'short', year: 'numeric' }).format(new Date(unixSeconds * 1000));
  } catch {
    return '';
  }
}

async function loadSupporters() {
  const listEl = document.getElementById('supporter-list');
  const labelEl = document.getElementById('coverage-label');
  const pctEl = document.getElementById('coverage-pct');
  const fillEl = document.getElementById('coverage-fill');

  try {
    const res = await fetch('/api/supporters');
    if (!res.ok) throw new Error('status');
    const data = await res.json();

    const raisedEur = (data.total_cents || 0) / 100;
    const pct = Math.min(100, Math.round((raisedEur / FIRST_YEAR_TOTAL_EUR) * 100));
    if (labelEl) {
      labelEl.textContent = `Contributions received so far: ${formatEur(raisedEur)} of €${FIRST_YEAR_TOTAL_EUR} first-year costs`;
    }
    if (pctEl) pctEl.textContent = `${pct}%`;
    if (fillEl) fillEl.setAttribute('width', String(Math.round((pct / 100) * 1000)));

    if (!listEl) return;
    listEl.textContent = '';
    const items = Array.isArray(data.supporters) ? data.supporters : [];
    if (items.length === 0) {
      const li = document.createElement('li');
      li.className = 'supporter-empty';
      li.textContent = 'No contributions recorded yet. You can be the first supporter.';
      listEl.appendChild(li);
      return;
    }

    for (const s of items) {
      const li = document.createElement('li');
      const nameSpan = document.createElement('span');
      nameSpan.className = 'supporter-name';
      nameSpan.textContent = s.name || 'Anonymous';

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
      li.textContent = 'Supporter list is temporarily unavailable.';
      listEl.appendChild(li);
    }
  }
}

loadSupporters();
