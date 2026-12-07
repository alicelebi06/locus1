const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch({ args: ['--no-sandbox'], ...(process.env.CHROME_PATH ? { executablePath: process.env.CHROME_PATH } : {}) });
  const page = await browser.newPage({ viewport: { width: 1400, height: 900 } });
  const errors = []; page.on('pageerror', e => errors.push(e.message));
  await page.goto(require('url').pathToFileURL(require('path').join(__dirname, 'index.html')).href); await page.waitForTimeout(600);
  // 1) Kendi ilanında düzenle düğmesi (kart + detay), başkasının ilanında yok
  const ownCard = await page.$eval('.lc-card[data-id="2"]', e => e.querySelector('a.lc-btn')?.getAttribute('href'));
  const otherCard = await page.$eval('.lc-card[data-id="1"]', e => !!e.querySelector('a.lc-btn'));
  console.log('kendi kartında düzenle:', ownCard, '| başkasının kartında:', otherCard);
  await page.click('.lc-card[data-id="2"] [data-open]'); await page.waitForTimeout(300);
  console.log('detayda düzenle görünür:', await page.$eval('#lc-d-edit', e => !e.hidden && e.getAttribute('href')), '| etiket:', await page.$eval('#lc-d-own', e => !e.hidden));
  // 2) Günü oynat: saat ilerliyor mu?
  const before = await page.textContent('#lc-sun-time-val');
  await page.click('#lc-sun-play'); await page.waitForTimeout(1500);
  const mid = await page.textContent('#lc-sun-time-val');
  await page.waitForTimeout(1500);
  const after = await page.textContent('#lc-sun-time-val');
  console.log('günü oynat:', before, '→', mid, '→', after, '| düğme:', await page.textContent('#lc-sun-play'));
  await page.click('#lc-sun-play');
  const stopped = await page.textContent('#lc-sun-time-val'); await page.waitForTimeout(600);
  console.log('durdurunca sabit:', stopped === await page.textContent('#lc-sun-time-val'));
  await page.keyboard.press('Escape');
  await page.click('.lc-card[data-id="1"] [data-open]'); await page.waitForTimeout(300);
  console.log('başkasının ilanında düzenle gizli:', await page.$eval('#lc-d-edit', e => e.hidden));
  console.log('anlaşılan:', (await page.textContent('#lc-understood')).replace(/\s+/g, ' '));
  console.log('ihtiyaç etiketi:', await page.textContent('.lc-need-verdict'));
  await page.screenshot({ path: 'own.png' });
  console.log(errors.length ? 'HATALAR: ' + errors.join('; ') : 'Hata yok');
  await browser.close();
})();
