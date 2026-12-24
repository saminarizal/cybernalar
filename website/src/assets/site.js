{
  const root = document.documentElement;
  const en = root.lang === 'en';
  const btn = document.getElementById('theme');
  const order = ['auto', 'light', 'dark'];
  const label = en
    ? { auto: 'Theme: auto', light: 'Theme: light', dark: 'Theme: dark' }
    : { auto: 'Tema: otomatis', light: 'Tema: terang', dark: 'Tema: gelap' };
  const current = () => root.dataset.theme || 'auto';
  const paint = () => {
    const c = current();
    btn.dataset.mode = c;
    btn.setAttribute('aria-label', label[c]);
    btn.title = label[c];
  };
  btn.addEventListener('click', () => {
    const next = order[(order.indexOf(current()) + 1) % order.length];
    if (next === 'auto') delete root.dataset.theme; else root.dataset.theme = next;
    try { next === 'auto' ? localStorage.removeItem('cn-theme') : localStorage.setItem('cn-theme', next); } catch (e) { /* storage unavailable */ }
    paint();
  });
  paint();

  const menu = document.querySelector('.menu-btn');
  const nav = document.getElementById('nav');
  const top = document.querySelector('.top');
  const tools = top.querySelector('.tools');
  // Ringkas navigasi bila tautan tidak muat dalam satu baris di samping tombol aksi.
  const fit = () => {
    const wasOpen = nav.classList.contains('open');
    top.classList.remove('compact');
    const links = [...nav.children].filter((a) => a.offsetParent !== null);
    const oneRow = links.every((a) => a.offsetTop === links[0].offsetTop);
    const clear = nav.getBoundingClientRect().right <= tools.getBoundingClientRect().left - 8;
    if (!(oneRow && clear) || window.innerWidth <= 900) top.classList.add('compact');
    else if (wasOpen) { nav.classList.remove('open'); menu.setAttribute('aria-expanded', 'false'); }
  };
  fit();
  window.addEventListener('resize', fit);
  if (document.fonts) document.fonts.ready.then(fit);
  menu.addEventListener('click', () => {
    const open = nav.classList.toggle('open');
    menu.setAttribute('aria-expanded', String(open));
  });
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && nav.classList.contains('open')) {
      nav.classList.remove('open'); menu.setAttribute('aria-expanded', 'false'); menu.focus();
    }
  });

  for (const b of document.querySelectorAll('button[data-copy]')) {
    b.addEventListener('click', async () => {
      const text = b.closest('details').querySelector('pre').textContent;
      try { await navigator.clipboard.writeText(text); b.textContent = en ? 'Copied' : 'Tersalin'; }
      catch (e) { b.textContent = en ? 'Copy failed; select the text by hand' : 'Gagal menyalin; pilih teks secara manual'; }
    });
  }
}
