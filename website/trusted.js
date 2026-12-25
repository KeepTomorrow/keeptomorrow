// Confirm and stop pages for the trusted person. Mail scanners open email links by themselves,
// so the token from the link is only sent when the person presses the button.
const form = document.querySelector('form[data-endpoint]');
const error = form.querySelector('.error');
const button = form.querySelector('button');
const token = new URLSearchParams(location.search).get('token');
const locale = (document.documentElement.lang || 'en').toLowerCase().split('-')[0];

// Preserve ?token=... when a trusted person switches page language.
if (location.search) {
  for (const link of document.querySelectorAll('.lang-switch a, .footer-langs a')) {
    link.search = location.search;
  }
}

function show(id) {
  form.hidden = true;
  const result = document.getElementById(id);
  result.hidden = false;
  result.focus();
}

function fail(message) {
  error.textContent = message;
  error.hidden = false;
  button.disabled = false;
  button.focus(); // disabling it dropped the focus
  error.scrollIntoView({ block: 'nearest' }); // on a phone it can land below the screen
}

async function send(event) {
  event.preventDefault();
  button.disabled = true;
  error.hidden = true;
  const t = (key, fallback) => (window.KT_I18N ? window.KT_I18N.t(key) : fallback);
  let response;
  try {
    const payload = form.dataset.endpoint === '/api/trusted/confirm' ? { token, locale } : { token };
    response = await fetch(form.dataset.endpoint, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload),
    });
  } catch {
    return fail(t('trustedOffline', 'Couldn’t reach KeepTomorrow. Check your connection and try again.'));
  }
  if (response.ok) return show('done');
  if (response.status === 400) return show('broken');
  if ([404, 409, 410].includes(response.status)) return show('used');
  if (response.status === 429) return fail(t('trustedRateLimit', 'Too many tries. Please wait a minute and try again.'));
  fail(t('trustedServerError', 'Something went wrong on our side. Please try again in a few minutes.'));
}

if (token) {
  form.hidden = false;
  form.addEventListener('submit', send);
} else {
  show('broken');
}
