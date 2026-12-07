import io, re, sys
root = sys.argv[1]; out = sys.argv[2]
s = io.open(root + '/Views/Property/Index.cshtml', encoding='utf-8-sig').read()
body = s[s.index('<div class="lc-app">'):s.index('@section Scripts')]
# Razor blokları → düz HTML
body = re.sub(r'@foreach \(var d in PropertyOptions.Districts\)\s*\{\s*<option value="@d">@d</option>\s*\}',
              '<option value="Kadıköy">Kadıköy</option><option value="Üsküdar">Üsküdar</option>', body)
body = re.sub(r'@if \(aiEnabled\)\s*\{\s*(<button[^>]*id="lc-recs-ai"[^>]*>.*?</button>)\s*\}', r'\1', body, flags=re.S)
body = re.sub(r'@if \(currentUser == null\)\s*\{\s*(<span>.*?</span>)\s*\}', r'\1', body, flags=re.S)
# Detaylı filtre panelindeki Razor döngülerini aç
DATA = {
 'rooms': [("1+0","Stüdyo (1+0)"),("1+1","1+1"),("2+0","2+0"),("2+1","2+1"),("3+1","3+1"),("4+","4+1 ve üzeri")],
 'ages': [("0","Sıfır bina"),("1-5","1-5 yaş"),("6-10","6-10 yaş"),("11-15","11-15 yaş"),("16+","16 yaş ve üzeri")],
 'floors': [("","Fark etmez"),("ground","Giriş / bahçe katı"),("notground","Giriş katı hariç"),("middle","Ara kat"),("top","En üst kat"),("high","3. kat ve üzeri")],
 'facades': [("North","Kuzey"),("East","Doğu"),("South","Güney"),("West","Batı")],
 'vibes': [("quiet","Sessiz & sakin"),("social","Sosyal & hareketli"),("balanced","Dengeli")],
 'features': [("Balcony","Balkon"),("Elevator","Asansör"),("Complex","Site"),("Fiber","Fiber"),("SeparateWc","WC"),("OpenKitchen","Açık mutfak"),("Vacant","Boş"),("Sublet","Erasmus"),("WithPhotos","Fotoğraflı")],
}
body = re.sub(r'@\{\s*var rooms = .*?\n\}\n', '', body, flags=re.S)
def expand_pairs(m):
    name, inner = m.group(1), m.group(2)
    out = ''
    for v, t in DATA[name]:
        x = inner.replace('@(char.ToLowerInvariant(v[0]) + v[1..])', (v[:1].lower() + v[1:])).replace('@v', v).replace('@t', t)
        out += x
    return out
body = re.sub(r'@foreach \(var \(v, t\) in (\w+)\)\s*\{(.*?)\}', expand_pairs, body, flags=re.S)
heat = ["Kombi (Doğalgaz)","Merkezi","Merkezi (Pay Ölçer)","Klima","Yerden Isıtma","Soba"]
body = re.sub(r'@foreach \(var h in PropertyOptions.HeatingTypes\)\s*\{(.*?)\}', lambda m: ''.join(m.group(1).replace('@(h == "Yerden Isıtma" ? "Yerden (alttan) ısıtma" : h)', h).replace('@h', h) for h in heat), body, flags=re.S)
body = re.sub(r'@foreach \(var e in PropertyOptions.EnergyRatings\)\s*\{(.*?)\}', lambda m: ''.join(m.group(1).replace('@e', e) for e in "ABCDEFG"), body, flags=re.S)
body = re.sub(r'asp-[a-z-]+="[^"]*"', '', body)
quiz = io.open(root + '/Views/Shared/_PersonaQuizFields.cshtml', encoding='utf-8-sig').read()
# Partial'ı basitleştirilmiş eşdeğeriyle değiştir (aynı alan adları ve id'ler)
partial = '''
<div class="lc-onb-step" id="lc-target-step">
  <select id="lc-quiz-target" name="TargetKey"><option value="itu-ayazaga">İTÜ</option><option value="isik-sile">Işık Şile</option><option value="custom">Başka</option></select>
  <div id="lc-target-search" hidden><input type="text" id="lc-target-query"><small id="lc-target-picked"></small></div>
  <input type="hidden" name="TargetName" id="lc-target-name-field"><input type="hidden" name="TargetLat" id="lc-target-lat-field"><input type="hidden" name="TargetLng" id="lc-target-lng-field">
</div>
<input type="radio" name="Lifestyle" value="Quiet" checked><input type="radio" name="Lifestyle" value="Social">
<input type="radio" name="Schedule" value="NightOwl" checked><input type="radio" name="Schedule" value="EarlyBird">
<input type="radio" name="TransportMode" value="Transit" checked><input type="radio" name="TransportMode" value="Car">
<input type="radio" name="LightSensitivity" value="High" checked><input type="radio" name="LightSensitivity" value="Medium">
'''
body = re.sub(r'<partial name="_PersonaQuizFields"[^>]*/>', partial, body)
assert '@' not in re.sub(r'[\w.+-]+@[\w.-]+', '', body).replace('@media',''), [l for l in body.splitlines() if '@' in l][:5]
css = io.open(root + '/wwwroot/css/locus.css', encoding='utf-8').read()
html = f'''<!DOCTYPE html><html lang="tr"><head><meta charset="utf-8"><style>{css}</style></head>
<body class="lc-fullbleed"><button id="lc-profile-btn"><span id="lc-profile-label"></span></button><main class="lc-main-full">{body}</main>
<script src="stubs.js"></script>
<script src="geo-search.js"></script>
<script src="config.js"></script>
<script src="locus.js"></script></body></html>'''
io.open(out + '/index.html', 'w', encoding='utf-8').write(html)
print('ok', len(html))
