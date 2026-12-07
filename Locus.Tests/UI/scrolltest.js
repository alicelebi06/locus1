const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch({ args: ['--no-sandbox'], ...(process.env.CHROME_PATH ? { executablePath: process.env.CHROME_PATH } : {}) });
  for (const [w, h, label] of [[1600, 860, 'masaüstü'], [390, 800, 'mobil']]) {
    const page = await browser.newPage({ viewport: { width: w, height: h } });
    await page.addStyleTag({ content: '' }).catch(() => {});
    await page.goto(require('url').pathToFileURL(require('path').join(__dirname, 'index.html')).href);
    // Gerçek layout'taki tam ekran yüksekliğini taklit et
    await page.addStyleTag({ content: 'html,body{height:100%;margin:0;overflow:hidden} .lc-main-full{height:calc(100vh - 64px)}' });
    await page.waitForTimeout(600);
    const sc = w < 900 ? '#lc-panel' : '#lc-scroll';
    const box = await page.$eval(sc, e => ({ sh: e.scrollHeight, ch: e.clientHeight }));
    const r = await page.$eval(sc, e => e.getBoundingClientRect().toJSON());
    await page.mouse.move(r.x + r.width / 2, r.y + Math.min(r.height / 2, 100));
    await page.mouse.wheel(0, 1500); await page.waitForTimeout(400);
    const top = await page.$eval(sc, e => e.scrollTop);
    const lastVisible = await page.$eval(sc, e => { e.scrollTop = e.scrollHeight; const last = [...e.querySelectorAll('.lc-card')].pop().getBoundingClientRect(); const c = e.getBoundingClientRect(); return last.bottom <= c.bottom + 1; });
    console.log(`${label}: içerik ${box.sh}px / görünür ${box.ch}px, tekerlekle kaydırma → scrollTop ${top}, son ilana inilebiliyor: ${lastVisible}`);
    await page.screenshot({ path: `scroll-${label}.png` });
    await page.close();
  }
  await browser.close();
})();
