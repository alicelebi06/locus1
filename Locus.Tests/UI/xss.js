// İstemci tarafı XSS testi: sunucudan gelen tüm metin alanlarına zararlı HTML konur; hiçbiri çalışmamalı.
const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch({ args: ['--no-sandbox'], ...(process.env.CHROME_PATH ? { executablePath: process.env.CHROME_PATH } : {}) });
  const page = await browser.newPage({ viewport: { width: 1400, height: 900 } });
  const errors = [];
  page.on('pageerror', e => errors.push('PAGEERROR ' + e.message));
  await page.goto(require('url').pathToFileURL(require('path').join(__dirname, 'xss.html')).href);
  await page.waitForTimeout(800);
  const check = async (where) => {
    const v = await page.evaluate(() => window.__xss);
    const injected = await page.$$eval('img[src="x"]', x => x.length);
    console.log(`${v === undefined && injected === 0 ? '✓' : '✗'} ${where}: çalışan kod=${v ?? 'yok'}, DOM'a eklenen <img src=x>=${injected}`);
    if (v !== undefined || injected) errors.push(where);
  };
  await check('ilan listesi, kartlar, anlaşılan çipler');
  const cardText = await page.textContent('.lc-card[data-id="4"]');
  console.log('  kart başlığı düz metin olarak görünüyor:', cardText.includes('<img src=x'));
  await page.click('.lc-card[data-id="4"] [data-open]'); await page.waitForTimeout(500);
  await check('ilan detayı (başlık, açıklama, mahalle, ev sahibi)');
  const tab = await page.$('[data-tab="reviews"], [data-dtab="reviews"], #lc-d-reviews-tab');
  if (tab) { await tab.click(); await page.waitForTimeout(400); }
  await page.evaluate(() => typeof window.LocusLoadReviews === 'function' && window.LocusLoadReviews(4));
  await page.waitForTimeout(300);
  await check('yorumlar ve ev sahibi görüşü');
  console.log(errors.length ? 'HATA: ' + errors.join(' | ') : 'Hata yok');
  await browser.close();
  process.exit(errors.length ? 1 : 0);
})();
