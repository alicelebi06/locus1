// Tüm UI testlerini sırayla çalıştırır ve ui-results.txt dosyasına yazar.
// Kullanım:  python prepare.py  &&  npm install playwright  &&  npx playwright install chromium  &&  node run-ui-tests.js
const { spawnSync } = require('child_process');
const fs = require('fs'), path = require('path');
const tests = ['test.js', 'test2.js', 'test3.js', 'scrolltest.js', 'formtest.js', 'xss.js'];
let out = `Locus UI testleri — ${new Date().toISOString()}\n`, failed = 0;
for (const t of tests) {
  const r = spawnSync(process.execPath, [path.join(__dirname, t)], { cwd: __dirname, encoding: 'utf8', timeout: 180000 });
  const text = (r.stdout || '') + (r.stderr || '');
  const ok = r.status === 0 && /Hata yok|son ilana inilebiliyor: true/.test(text) && !/✗|HATA|son ilana inilebiliyor: false/.test(text);
  if (!ok) failed++;
  out += `\n=== ${t}: ${ok ? 'GEÇTİ' : 'KALDI'}\n${text.trim()}\n`;
  console.log(`${ok ? '✓' : '✗'} ${t}`);
}
out += `\nSonuç: ${tests.length - failed}/${tests.length} betik başarılı\n`;
fs.writeFileSync(path.join(__dirname, 'ui-results.txt'), out, 'utf8');
console.log(`Sonuç: ${tests.length - failed}/${tests.length} · ayrıntı: ui-results.txt`);
process.exit(failed ? 1 : 0);
