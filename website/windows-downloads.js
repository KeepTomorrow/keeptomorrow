for (const offer of document.querySelectorAll('template[data-windows-download]')) {
  fetch(offer.content.querySelector('a').getAttribute('href'), { method: 'HEAD' })
    .then(response => {
      if (response.ok && response.headers.get('Content-Type') === 'application/octet-stream') {
        const fallback = offer.parentElement;
        if (fallback.hasAttribute('data-windows-fallback')) fallback.replaceChildren(offer.content);
        else offer.replaceWith(offer.content);
      }
    })
    .catch(() => {}); // Leave the link hidden if the check cannot reach the server.
}
