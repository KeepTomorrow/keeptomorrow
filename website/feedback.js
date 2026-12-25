// Floating Feedback button and native <dialog> for anonymous feedback or feature requests.
(() => {
  if (!('HTMLDialogElement' in window)) return;
  const i18n = window.KT_I18N;
  const t = (key, fallback) => (i18n ? i18n.t(key) : fallback);

  const fab = document.createElement('button');
  fab.type = 'button';
  fab.className = 'feedback-fab';
  fab.textContent = t('feedbackFab', 'Feedback');
  fab.setAttribute('aria-haspopup', 'dialog');

  const dialog = document.createElement('dialog');
  dialog.className = 'feedback-dialog';
  dialog.setAttribute('aria-labelledby', 'feedback-title');

  const form = document.createElement('form');
  form.className = 'feedback-form';
  form.noValidate = true;

  const head = document.createElement('div');
  head.className = 'feedback-head';
  const title = document.createElement('h2');
  title.id = 'feedback-title';
  title.textContent = t('feedbackTitle', 'Send feedback');
  const closeBtn = document.createElement('button');
  closeBtn.type = 'button';
  closeBtn.className = 'feedback-close';
  closeBtn.setAttribute('aria-label', t('feedbackClose', 'Close feedback dialog'));
  closeBtn.textContent = '×';
  head.append(title, closeBtn);

  const intro = document.createElement('p');
  intro.className = 'small';
  intro.textContent = t('feedbackIntro', 'Share a request, report a bug, or tell us how KeepTomorrow could work better.');

  const kindLabel = document.createElement('label');
  kindLabel.htmlFor = 'feedback-kind';
  kindLabel.textContent = t('feedbackTopic', 'Topic');
  const kindSelect = document.createElement('select');
  kindSelect.id = 'feedback-kind';
  const options = [
    ['feedback', t('feedbackOptGeneral', 'General feedback')],
    ['feature', t('feedbackOptFeature', 'Feature request')],
    ['bug', t('feedbackOptBug', 'Bug report')],
    ['site', t('feedbackOptSite', 'Missing or wrongly blocked site')],
  ];
  for (const [val, label] of options) {
    const opt = document.createElement('option');
    opt.value = val;
    opt.textContent = label;
    kindSelect.appendChild(opt);
  }

  const msgLabel = document.createElement('label');
  msgLabel.htmlFor = 'feedback-message';
  msgLabel.textContent = t('feedbackMessage', 'Message');
  const textarea = document.createElement('textarea');
  textarea.id = 'feedback-message';
  textarea.rows = 4;
  textarea.maxLength = 1500;
  textarea.required = true;
  textarea.placeholder = t('feedbackMessagePlaceholder', 'Write your feedback or request...');

  const emailLabel = document.createElement('label');
  emailLabel.htmlFor = 'feedback-email';
  emailLabel.textContent = t('feedbackEmail', 'Email for a reply (optional)');
  const emailInput = document.createElement('input');
  emailInput.id = 'feedback-email';
  emailInput.type = 'email';
  emailInput.autocomplete = 'email';
  emailInput.placeholder = t('feedbackEmailPlaceholder', 'Leave blank to stay anonymous');

  // Honeypot field hidden off-screen for bots.
  const hp = document.createElement('input');
  hp.type = 'text';
  hp.className = 'hp-field';
  hp.name = 'website';
  hp.tabIndex = -1;
  hp.autocomplete = 'off';
  hp.setAttribute('aria-hidden', 'true');

  const status = document.createElement('p');
  status.className = 'feedback-status';
  status.setAttribute('aria-live', 'polite');

  const actions = document.createElement('div');
  actions.className = 'feedback-actions';
  const cancelBtn = document.createElement('button');
  cancelBtn.type = 'button';
  cancelBtn.className = 'button secondary';
  cancelBtn.textContent = t('feedbackCancel', 'Cancel');
  const submitBtn = document.createElement('button');
  submitBtn.type = 'submit';
  submitBtn.className = 'button';
  submitBtn.textContent = t('feedbackSend', 'Send');
  actions.append(cancelBtn, submitBtn);

  form.append(head, intro, kindLabel, kindSelect, msgLabel, textarea, emailLabel, emailInput, hp, status, actions);
  dialog.appendChild(form);
  document.body.append(fab, dialog);

  function openDialog() {
    status.textContent = '';
    status.className = 'feedback-status';
    submitBtn.disabled = false;
    dialog.showModal();
    textarea.focus();
  }

  function closeDialog() {
    dialog.close();
    fab.focus();
  }

  fab.addEventListener('click', openDialog);
  closeBtn.addEventListener('click', closeDialog);
  cancelBtn.addEventListener('click', closeDialog);
  dialog.addEventListener('click', (event) => {
    if (event.target === dialog) closeDialog();
  });

  form.addEventListener('submit', async (event) => {
    event.preventDefault();
    const message = textarea.value.trim();
    if (message.length < 5) {
      status.textContent = t('feedbackTooShort', 'Please write at least a short sentence.');
      status.className = 'feedback-status is-error';
      textarea.focus();
      return;
    }

    submitBtn.disabled = true;
    status.textContent = t('feedbackSending', 'Sending...');
    status.className = 'feedback-status';

    try {
      const res = await fetch('/api/feedback', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          kind: kindSelect.value,
          message,
          email: emailInput.value.trim(),
          page: window.location.pathname,
          website: hp.value,
        }),
      });
      if (!res.ok) {
        const err = await res.json().catch(() => ({}));
        throw new Error(err.error || t('feedbackError', 'Could not send right now. Try again later.'));
      }
      textarea.value = '';
      emailInput.value = '';
      status.textContent = t('feedbackSent', 'Thank you. Your message has been sent.');
      status.className = 'feedback-status is-ok';
      submitBtn.disabled = false;
      window.setTimeout(() => {
        if (dialog.open) closeDialog();
      }, 1400);
    } catch (error) {
      status.textContent = error instanceof Error ? error.message : t('feedbackError', 'Could not send right now. Try again later.');
      status.className = 'feedback-status is-error';
      submitBtn.disabled = false;
    }
  });
})();
