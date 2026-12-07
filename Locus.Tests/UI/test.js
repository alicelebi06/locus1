const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch({ args: ['--no-sandbox'], ...(process.env.CHROME_PATH ? { executablePath: process.env.CHROME_PATH } : {}) });
  const page = await browser.newPage({ viewport: { width: 1400, height: 900 } });
  const errors = [];
  page.on('pageerror', e => errors.push('PAGEERROR ' + e.message));
  page.on('console', m => { if (m.type() === 'error') errors.push('CONSOLE ' + m.text()); });
  await page.goto(require('url').pathToFileURL(require('path').join(__dirname, 'index.html')).href);
  await page.waitForTimeout(600);
  const step = async (name, fn) => { try { await fn(); console.log('✓', name); } catch (e) { errors.push(name + ': ' + e.message); console.log('✗', name, e.message); } };

  await step('liste ve kartlar', async () => {
    const n = await page.$$eval('.lc-card', x => x.length); if (n !== 21) throw new Error('kart ' + n);
    const vibe = await page.textContent('.lc-card-vibe'); if (!vibe.includes('Moda')) throw new Error(vibe);
    const tag = await page.textContent('.lc-photo-count-tag'); if (!tag.includes('3')) throw new Error(tag);
  });
  await step('anlaşılan çipler', async () => {
    const t = await page.textContent('#lc-understood'); if (!t.includes('Kadıköy') || !t.includes('metroya')) throw new Error(t);
  });
  await step('öneri kutusu', async () => {
    if (await page.$eval('#lc-recs', e => e.hidden)) throw new Error('gizli');
    const n = await page.$$eval('.lc-rec', x => x.length); if (n !== 2) throw new Error('öneri ' + n);
  });
  await step('serbest arama parametreleri', async () => {
    await page.fill('#lc-q', 'kadıköy 2+1'); await page.selectOption('#lc-district', 'Kadıköy'); await page.waitForTimeout(700);
    const last = (await page.evaluate(() => window.__calls.filter(c => c.includes('FilterProperties')).pop()));
    if (!last.includes('q=kad') || !last.includes('district=Kad')) throw new Error(last);
  });
  await step('çip kaldırma', async () => {
    await page.click('.lc-uchip[data-district]'); await page.waitForTimeout(100);
    const v = await page.$eval('#lc-district', e => e.value); if (v !== '') throw new Error('ilçe ' + v);
  });
  await step('yapay zekâ önerisi', async () => {
    await page.click('#lc-recs-toggle'); await page.click('#lc-recs-ai'); await page.waitForTimeout(300);
    const t = await page.textContent('#lc-recs-src'); if (!t.includes('Gemini')) throw new Error(t);
  });
  await step('harita hedef arama', async () => {
    await page.fill('#lc-map-target', 'kadıköy isk'); await page.waitForTimeout(600);
    await page.click('.lc-geo-item'); await page.waitForTimeout(300);
    const last = (await page.evaluate(() => window.__calls.filter(c => c.includes('FilterProperties')).pop()));
    if (!last.includes('target=custom') || !last.includes('targetLat=40.99')) throw new Error(last);
    const lbl = await page.textContent('#lc-profile-label'); if (!lbl.includes('Kadıköy')) throw new Error(lbl);
  });
  await step('detay + galeri', async () => {
    await page.click('.lc-card[data-id="1"] [data-open]'); await page.waitForTimeout(400);
    const n = await page.$$eval('.lc-gallery-thumbs button', x => x.length); if (n !== 3) throw new Error('thumb ' + n);
    await page.click('[data-groom="Banyo"]'); const lbl = await page.textContent('.lc-gallery-label'); if (!lbl.includes('Banyo')) throw new Error(lbl);
    const spec = await page.textContent('#lc-d-spec'); if (!spec.includes('Ayrı Tuvalet') || !spec.includes('Moda')) throw new Error('spec');
  });
  await step('güneş simülatörü', async () => {
    const needs = await page.$$eval('.lc-need', x => x.length); if (needs !== 6) throw new Error('needs ' + needs);
    const seasons = await page.textContent('#lc-sun-seasons'); if (!seasons.includes('Kış')) throw new Error(seasons);
    await page.click('[data-season="winter"]'); await page.$eval('#lc-sun-time', e => { e.value = 12; e.dispatchEvent(new Event('input')); });
    const info = await page.textContent('#lc-sun-info'); if (!info.includes('Yükseklik')) throw new Error(info);
    await page.$eval('#lc-sun-obst', e => { e.value = 15; e.dispatchEvent(new Event('input')); });
    const o = await page.textContent('#lc-sun-obst-val'); if (!o.includes('15 kat')) throw new Error(o);
    await page.click('#lc-sun-play'); await page.waitForTimeout(400); await page.click('#lc-sun-play');
    const tl = await page.$eval('#lc-sun-timeline', e => e.style.background); if (!tl.includes('gradient')) throw new Error('timeline');
    console.log('   güney cephe 2. kat, karşı bina 15 kat, kış:', (await page.textContent('#lc-sun-seasons')).replace(/\s+/g, ' '));
  });
  await step('toplu taşıma', async () => {
    await page.waitForTimeout(400);
    const n = await page.$$eval('.lc-transit-item', x => x.length); if (n !== 1) throw new Error('rota ' + n);
    await page.click('.lc-transit-item'); await page.waitForTimeout(100);
    const legs = await page.$$eval('.lc-transit-legs li', x => x.length); if (legs !== 3) throw new Error('legs ' + legs);
    const st = await page.textContent('#lc-transit-local'); if (!st.includes('15.000')) throw new Error(st);
    const src = await page.textContent('.lc-transit-srcchip'); if (!src.includes('İETT')) throw new Error(src);
  });
  await step('yorum: boş yorum + ev sahibi görüşü', async () => {
    const rv = await page.textContent('#lc-d-reviews'); if (!rv.includes('İyi ev sahibi')) throw new Error(rv);
    for (const name of ['Rating', 'HeatingRating', 'LandlordRating', 'CleanlinessRating']) await page.click(`.lc-stars[data-name="${name}"] [data-v="4"]`);
    await page.fill('#lc-review-landlord', 'Ok');   // 2 karakter: artık kabul edilmeli
    await page.click('#lc-review-form button[type=submit]'); await page.waitForTimeout(300);
    const msg = await page.textContent('#lc-review-msg'); if (msg) throw new Error('mesaj: ' + msg);
    if (!(await page.evaluate(() => window.__calls.some(c => c.includes('AddReview'))))) throw new Error('gönderilmedi');
  });
  await page.screenshot({ path: require('path').join(__dirname, 'detail.png'), fullPage: false });
  await step('detayı kapat, analiz modalı', async () => {
    await page.keyboard.press('Escape'); await page.click('#lc-profile-btn'); await page.waitForTimeout(200);
    const v = await page.$eval('#lc-quiz-target', e => e.value); if (v !== 'custom') throw new Error('hedef ' + v);
    await page.click('#lc-onb-save'); await page.waitForTimeout(300);
  });
  console.log(errors.length ? 'HATALAR:\n' + errors.join('\n') : 'Hata yok');
  await browser.close();
})();
