"""
UI test ortamını hazırlar: Index.cshtml'den statik test sayfası (index.html) üretir, güncel JS dosyalarını kopyalar
ve XSS testi için zararlı veri içeren varyantı (xss.html) oluşturur.
Kullanım (bu klasörde):  python prepare.py
"""
import io, os, shutil, subprocess, sys

here = os.path.dirname(os.path.abspath(__file__))
root = os.path.abspath(os.path.join(here, '..', '..'))  # Locus proje klasörü

subprocess.check_call([sys.executable, os.path.join(here, 'build_harness.py'), root, here])
for js in ('locus.js', 'geo-search.js', 'listing-form.js'):
    shutil.copy(os.path.join(root, 'wwwroot', 'js', js), os.path.join(here, js))

# XSS varyantı: sunucudan gelen tüm metin alanlarına zararlı HTML konur
P = '<img src=x onerror="window.__xss=(window.__xss||0)+1">'
E = P.replace("'", "\\'")
s = io.open(os.path.join(here, 'stubs.js'), encoding='utf-8').read()
s = s.replace("for (let i = 4; i <= 21; i++) props.push(prop(i, {}));",
              "props.push(prop(4, { title: 'XSS " + E + "', description: '" + E + "<script>window.__xss=99<\\/script>', landlordName: '" + E +
              "', neighborhood: '" + E + "', matchReasons: ['" + E + "'] }));\n  for (let i = 5; i <= 21; i++) props.push(prop(i, {}));")
s = s.replace("understood: ['d:Kadıköy', '2+1', 'Eşyalı', 'w:metroya'],", "understood: ['d:Kadıköy', '2+1', 'Eşyalı', 'w:" + E + "'],")
s = s.replace("landlordComment: 'İyi ev sahibi'", "landlordComment: '" + E + "'").replace("reviewer: 'Ece Ş.'", "reviewer: '" + E + "'")
assert s.count('__xss') >= 5, 'stubs.js beklenen biçimde değil'
io.open(os.path.join(here, 'stubs-xss.js'), 'w', encoding='utf-8').write(s)
html = io.open(os.path.join(here, 'index.html'), encoding='utf-8').read()
io.open(os.path.join(here, 'xss.html'), 'w', encoding='utf-8').write(html.replace('<script src="stubs.js"></script>', '<script src="stubs-xss.js"></script>'))
print('UI test sayfaları hazır.')
