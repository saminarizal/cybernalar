{
  const root = document.documentElement;
  const btn = document.getElementById('theme');
  const order = ['auto', 'light', 'dark'];
  const label = { auto: 'Tema: otomatis', light: 'Tema: terang', dark: 'Tema: gelap' };
  const current = () => root.dataset.theme || 'auto';
  const paint = () => { btn.textContent = label[current()]; };
  btn.addEventListener('click', () => {
    const next = order[(order.indexOf(current()) + 1) % order.length];
    if (next === 'auto') delete root.dataset.theme; else root.dataset.theme = next;
    try { next === 'auto' ? localStorage.removeItem('cn-theme') : localStorage.setItem('cn-theme', next); } catch (e) { /* penyimpanan tidak tersedia */ }
    paint();
  });
  paint();

  const menu = document.querySelector('.menu-btn');
  const nav = document.getElementById('nav');
  menu.addEventListener('click', () => {
    const open = nav.classList.toggle('open');
    menu.setAttribute('aria-expanded', String(open));
  });

  for (const b of document.querySelectorAll('button[data-copy]')) {
    b.addEventListener('click', async () => {
      const text = b.closest('details').querySelector('pre').textContent;
      try { await navigator.clipboard.writeText(text); b.textContent = 'Tersalin'; }
      catch (e) { b.textContent = 'Gagal menyalin; pilih teks secara manual'; }
    });
  }
}
