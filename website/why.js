let openWhy = null;
let pinned = false;
const whyViewport = window.visualViewport;

function positionWhy() {
  if (!openWhy) return;
  const trigger = openWhy.querySelector('summary').getBoundingClientRect();
  const panel = openWhy.querySelector('p');
  const margin = 12;
  const x = whyViewport?.offsetLeft ?? 0;
  const y = whyViewport?.offsetTop ?? 0;
  const width = whyViewport?.width ?? document.documentElement.clientWidth;
  const height = whyViewport?.height ?? window.innerHeight;
  openWhy.style.setProperty('--why-width', Math.max(0, width - 2 * margin) + 'px');
  const below = y + height - trigger.bottom - margin;
  const above = trigger.top - y - margin;
  const showAbove = panel.scrollHeight > below && above > below;
  const centered = trigger.left + (trigger.width - panel.offsetWidth) / 2;
  const left = x + Math.max(margin, Math.min(centered - x, width - margin - panel.offsetWidth));
  openWhy.style.setProperty('--why-left', (left - trigger.left) + 'px');
  openWhy.style.setProperty('--why-height', Math.max(0, showAbove ? above : below) + 'px');
  openWhy.classList.toggle('above', showAbove);
}

function closeWhy() {
  if (openWhy) openWhy.open = false;
  openWhy = null;
  pinned = false;
}

function showWhy(why, pin) {
  if (openWhy !== why) closeWhy();
  openWhy = why;
  pinned = pin;
  if (!why.open) {
    // Keep WebKit from expanding the page while measuring a newly opened panel.
    why.style.setProperty('--why-left', -why.getBoundingClientRect().left + 'px');
    why.open = true;
  }
  positionWhy();
}

for (const why of document.querySelectorAll('details.why')) {
  why.classList.add('positioned');
  const summary = why.querySelector('summary');
  summary.addEventListener('pointerenter', event => {
    if (event.pointerType === 'mouse' && openWhy !== why) showWhy(why, false);
  });
  why.addEventListener('pointerleave', () => {
    if (openWhy === why && !pinned && !why.contains(document.activeElement)) closeWhy();
  });
  summary.addEventListener('click', event => {
    event.preventDefault();
    if (openWhy === why && pinned) closeWhy();
    else showWhy(why, true);
  });
  why.addEventListener('focusout', event => {
    if (openWhy === why && !why.contains(event.relatedTarget)) closeWhy();
  });
}

document.addEventListener('pointerdown', event => {
  if (openWhy && !openWhy.contains(event.target)) closeWhy();
});
document.addEventListener('keydown', event => {
  if (event.key !== 'Escape' || !openWhy) return;
  if (openWhy.contains(document.activeElement)) openWhy.querySelector('summary').focus();
  closeWhy();
});
window.addEventListener('resize', positionWhy);
window.addEventListener('scroll', positionWhy, { passive: true });
whyViewport?.addEventListener('resize', positionWhy);
whyViewport?.addEventListener('scroll', positionWhy);
