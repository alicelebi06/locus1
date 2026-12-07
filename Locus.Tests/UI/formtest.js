const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch({ args: ['--no-sandbox'], ...(process.env.CHROME_PATH ? { executablePath: process.env.CHROME_PATH } : {}) });
  const page = await browser.newPage();
  const errors = [];
  page.on('pageerror', e => errors.push(e.message));
  await page.goto(require('url').pathToFileURL(require('path').join(__dirname, 'form.html')).href); await page.waitForTimeout(300);
  await page.setInputFiles('#lc-photo-picker', ['a.png', 'b.png', 'c.png'].map(f => require('path').join(__dirname, f)));
  await page.waitForTimeout(1500);
  const tiles = await page.$$eval('.lc-photo-tile', x => x.length);
  console.log('karo sayısı (1 mevcut + 3 yeni):', tiles);
  // 3. karo (b.png) → Banyo, 4. karo (c.png) → Tuvalet (WC) ve kapak; mevcut fotoğrafı sil
  await page.selectOption('.lc-photo-tile[data-i="2"] select', 'Banyo');
  await page.selectOption('.lc-photo-tile[data-i="3"] select', 'Tuvalet (WC)');
  await page.fill('.lc-photo-tile[data-i="3"] input', 'Ayrı WC');
  await page.click('.lc-photo-tile[data-i="3"] [data-act="cover"]');
  await page.click('.lc-photo-tile[data-i="0"] [data-act="remove"]');
  console.log('özet:', await page.textContent('#lc-photo-summary'));
  await page.click('#go');
  const fields = await page.$$eval('#lc-photo-fields input', x => x.map(i => `${i.name}=${i.value}`));
  console.log('gizli alanlar:', fields.join(' | '));
  const files = await page.$eval('#lc-photo-files', i => [...i.files].map(f => `${f.name} ${f.type} ${Math.round(f.size / 1024)}KB`));
  console.log('gönderilecek dosyalar:', files.join(' | '));
  const dims = await page.evaluate(async () => { const f = document.querySelector('#lc-photo-files').files[0]; const b = await createImageBitmap(f); return b.width + 'x' + b.height; });
  console.log('ilk dosya boyutu (2400x1800 → ≤1600):', dims);
  console.log(errors.length ? 'HATALAR: ' + errors.join('; ') : 'Hata yok');
  await browser.close();
})();
