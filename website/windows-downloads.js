// The links are always in the page. Only a missing release takes one away.
for (const offer of document.querySelectorAll('[data-windows-download]')) {
  fetch(offer.querySelector('a').getAttribute('href'), { method: 'HEAD' })
    .then(response => {
      if (!response.ok) {
        offer.textContent = window.KT_I18N
          ? window.KT_I18N.t('windowsUnavailable')
          : 'This Windows download is unavailable right now.';
      }
    })
    .catch(() => {}); // Keep the link if the check cannot reach the server.
}
