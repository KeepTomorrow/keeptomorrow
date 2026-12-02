// The unlock timeline: today, the six days after it, and the day it opens.
const day = (offset) => {
  const date = new Date();
  date.setDate(date.getDate() + offset);
  return date;
};
const weekday = new Intl.DateTimeFormat('en-GB', { weekday: 'short' });
const full = new Intl.DateTimeFormat('en-GB', { weekday: 'long', day: 'numeric', month: 'long' });

document.querySelectorAll('.days li').forEach((li, i) => {
  li.textContent = weekday.format(day(i));
});
document.getElementById('when').textContent =
  `Ask on ${full.format(day(0))} and it opens on ${full.format(day(7))}.`;
