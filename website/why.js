for (const why of document.querySelectorAll('details.why')) {
  const summary = why.querySelector('summary');
  let preview = false;
  summary.addEventListener('pointerenter', event => {
    if (event.pointerType === 'mouse' && !why.open) {
      preview = true;
      why.open = true;
    }
  });
  why.addEventListener('pointerleave', () => {
    if (preview && !why.contains(document.activeElement)) why.open = false;
    preview = false;
  });
  summary.addEventListener('click', event => {
    if (preview && why.open) event.preventDefault(); // A click pins the preview open.
    preview = false;
  });
}

document.addEventListener('keydown', event => {
  if (event.key !== 'Escape') return;
  for (const why of document.querySelectorAll('details.why[open]')) {
    if (why.contains(document.activeElement)) why.querySelector('summary').focus();
    why.open = false;
  }
});
