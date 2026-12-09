// Advances the Google Play closed-testing button: Step 1 (Google Group) -> Step 2 (Web opt-in) -> Step 3 (Play Store).
(() => {
  const btn = document.getElementById('play-test-btn');
  if (!btn) return;
  const status = document.getElementById('play-test-status');
  const key = 'kt_play_test_step';
  const steps = {
    2: { url: btn.dataset.optinUrl, label: 'Step 2: Opt in as a tester on Google Play' },
    3: { url: btn.dataset.storeUrl, label: 'Step 3: Install from Google Play' },
  };

  function setStep(step) {
    const next = steps[step];
    if (!next || !next.url) return;
    btn.href = next.url;
    btn.textContent = next.label;
    btn.dataset.step = String(step);
    if (status) status.hidden = false;
  }

  try {
    const saved = Number(localStorage.getItem(key));
    if (saved === 2 || saved === 3) setStep(saved);
  } catch {}

  btn.addEventListener('click', () => {
    const current = Number(btn.dataset.step) || 1;
    if (current >= 3) return;
    const next = current + 1;
    try { localStorage.setItem(key, String(next)); } catch {}
    // Swap on the next tick so this click still opens the current step's URL.
    setTimeout(() => setStep(next), 0);
  });
})();
