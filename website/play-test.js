// Advances the Google Play closed-testing button from Step 1 (Google Group) to Step 2 (Play opt-in).
(() => {
  const btn = document.getElementById('play-test-btn');
  if (!btn) return;
  const status = document.getElementById('play-test-status');
  const key = 'kt_play_group_opened';
  const playUrl = btn.dataset.playUrl;

  function showStep2() {
    btn.href = playUrl;
    btn.textContent = 'Step 2: Opt in & install on Google Play';
    btn.dataset.step = '2';
    if (status) status.hidden = false;
  }

  try {
    if (localStorage.getItem(key) === '1') showStep2();
  } catch {}

  btn.addEventListener('click', () => {
    if (btn.dataset.step === '2') return;
    try { localStorage.setItem(key, '1'); } catch {}
    // Swap on the next tick so this click still opens the Google Group URL.
    setTimeout(showStep2, 0);
  });
})();
