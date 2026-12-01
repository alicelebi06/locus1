/* ============================================================
   Locus — Keşfet sayfası
   Modüller: Ulaşım Matrisi (toplu taşıma / yürüme / şahsi araç) ·
             Gerçek Yaşam Maliyeti · AI Dedektörü · Vibe Match Uyum Skoru ·
             Gün Işığı Simülatörü · Kiracı Yorumları · Favoriler
   ============================================================ */
(function () {
    'use strict';

    const cfg = window.LOCUS;
    const $ = (sel, root = document) => root.querySelector(sel);
    const $$ = (sel, root = document) => Array.from(root.querySelectorAll(sel));

    const tl = n => new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 0 }).format(n) + ' ₺';
    const fold = s => String(s ?? '').toLocaleLowerCase('tr-TR')
        .replace(/ı/g, 'i').replace(/ş/g, 's').replace(/ğ/g, 'g').replace(/ü/g, 'u').replace(/ö/g, 'o').replace(/ç/g, 'c').trim();
    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const debounce = (fn, ms) => { let t; return (...a) => { clearTimeout(t); t = setTimeout(() => fn(...a), ms); }; };
    const store = {
        get(k) { try { return JSON.parse(localStorage.getItem(k)); } catch { return null; } },
        set(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch { /* yok say */ } }
    };

    const FACADES = { North: { tr: 'Kuzey', az: 0 }, East: { tr: 'Doğu', az: 90 }, South: { tr: 'Güney', az: 180 }, West: { tr: 'Batı', az: 270 } };
    const LIFESTYLE_TR = { Quiet: 'Sessiz', Social: 'Sosyal', Shelter: 'Sadece barınma' };
    const MODE_TR = { Transit: 'Toplu taşıma', Walk: 'Yürüme', Car: 'Şahsi araç' };
    const MODE_ICON = { Transit: '🚇', Walk: '🚶', Car: '🚗' };
    const GMAPS_MODE = { Transit: 'transit', Walk: 'walking', Car: 'driving' };
    const SCHEDULE_TR = { NightOwl: 'Gece kuşu', EarlyBird: 'Erkenci' };
    const DEFAULT_PROFILE = { target: cfg.campuses[0].key, mode: 'Transit', lifestyle: 'Quiet', schedule: 'EarlyBird', light: 'Medium' };
    const signedIn = !!cfg.user;
    const isOwn = p => !!cfg.user && p.landlordId === cfg.user.id;

    // Ajax POST'lar için anti-forgery başlığı
    const postJson = (url, body) => fetch(url, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': cfg.antiforgery, 'X-Requested-With': 'XMLHttpRequest' },
        body: body === undefined ? undefined : JSON.stringify(body)
    });
    const PH_EMOJI = ['🏡', '🏢', '🌇', '🌊', '🌳', '🏙️'];
    const PH_BG = ['#ffe4e8', '#e0f2fe', '#fef3c7', '#dcfce7', '#ede9fe', '#ffedd5'];

    // ---------------------------------------------------------- state
    const state = {
        // Giriş yapmış kiracıda anket sunucudan (Users.QuizAnswersJson), misafirde tarayıcıdan gelir.
        profile: Object.assign({}, DEFAULT_PROFILE, cfg.serverProfile || store.get('locus.profile') || {}),
        filters: { q: '', district: '', maxPrice: 100000, maxCommute: 120, sort: 'match' },
        recs: null,
        properties: [],
        markers: new Map(),
        ai: new Map(),
        transitFare: 35,
        fuel: { pricePerLiter: 52, litersPer100Km: 7.5, days: 22 },
        current: null,
        searchCtl: null
    };
    // Eski sürümden kalan "Transit" yaşam tarzı yeni ankette "Sadece barınma"ya karşılık gelir.
    if (state.profile.lifestyle === 'Transit') state.profile.lifestyle = 'Shelter';
    const hasProfile = !!(cfg.serverProfile || store.get('locus.profile'));
    // Hedef: kampüs listesinden biri ya da haritada isimle aranan özel bir yer (target = 'custom').
    const campus = () => (state.profile.target === 'custom' && state.profile.targetLat != null)
        ? { key: 'custom', name: state.profile.targetName || 'Seçtiğin hedef', lat: +state.profile.targetLat, lng: +state.profile.targetLng }
        : (cfg.campuses.find(c => c.key === state.profile.target) || cfg.campuses[0]);
    const targetParams = () => {
        const c = campus();
        return c.key === 'custom'
            ? { target: 'custom', targetName: c.name, targetLat: c.lat, targetLng: c.lng }
            : { target: c.key };
    };

    // ---------------------------------------------------------- harita
    const map = L.map('lc-map', { zoomControl: false }).setView([campus().lat, campus().lng], 12);
    L.control.zoom({ position: 'topright' }).addTo(map);
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
        maxZoom: 19, className: 'lc-tiles',
        attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>'
    }).addTo(map);

    // Kapsayıcı boyutu değiştiğinde (panel, mobil yön, pencere) piksel kaymasını önle.
    const invalidate = debounce(() => map.invalidateSize({ pan: false }), 60);
    if ('ResizeObserver' in window) new ResizeObserver(invalidate).observe($('.lc-map-wrap'));
    window.addEventListener('resize', invalidate);
    window.addEventListener('orientationchange', invalidate);

    let targetMarker = null, reachCircle = null;
    function drawTarget() {
        const c = campus();
        if (targetMarker) targetMarker.remove();
        targetMarker = L.marker([c.lat, c.lng], {
            icon: L.divIcon({ className: '', html: `<div class="lc-target-marker">${c.key === 'custom' ? '📍' : '🎓'}</div>`, iconSize: [0, 0] }),
            zIndexOffset: 1000
        }).bindTooltip(esc(c.name), { direction: 'top', offset: [0, -24] }).addTo(map);
        drawReach();
    }

    // Tersine arama: "hedefe X dakika" sınırının kabaca erişim alanı.
    function drawReach() {
        const c = campus(), min = state.filters.maxCommute;
        if (reachCircle) { reachCircle.remove(); reachCircle = null; }
        if (min >= 120) return;
        const mode = state.profile.mode;
        const km = mode === 'Walk' ? (min / 60) * 4.8 / 1.3
            : mode === 'Car' ? Math.max(0, (min - 5) / 60) * 26 / 1.3
            : Math.max(0, (min - 8) / 60) * 22 / 1.3;
        reachCircle = L.circle([c.lat, c.lng], {
            radius: km * 1000, color: '#2563eb', weight: 1.5, dashArray: '6 6', fillColor: '#2563eb', fillOpacity: 0.05, interactive: false
        }).addTo(map);
    }

    // ---------------------------------------------------------- profil
    function updateProfileLabel() {
        const p = state.profile, label = $('#lc-profile-label');
        if (label) label.textContent = `${campus().name.split(' ').slice(0, 3).join(' ')} · ${MODE_TR[p.mode]} · ${LIFESTYLE_TR[p.lifestyle]} · ${SCHEDULE_TR[p.schedule]}`;
        $('#lc-target-name').textContent = '→ ' + campus().name;
    }

    // Anket modalı: _PersonaQuizFields partial'ındaki radio/select alanları (UserProfile adlarıyla).
    const onbForm = $('#lc-onb-form');
    const FIELD = {
        target: 'TargetKey', mode: 'TransportMode', lifestyle: 'Lifestyle', schedule: 'Schedule', light: 'LightSensitivity',
        targetName: 'TargetName', targetLat: 'TargetLat', targetLng: 'TargetLng'
    };

    function openOnboarding() {
        Object.entries(FIELD).forEach(([key, name]) => {
            const el = onbForm.elements[name];
            if (el) el.value = state.profile[key] ?? '';
        });
        const q = $('#lc-target-query'), picked = $('#lc-target-picked');
        if (q) q.value = state.profile.target === 'custom' ? (state.profile.targetName || '') : '';
        if (picked && state.profile.target === 'custom') picked.textContent = 'Seçilen: ' + (state.profile.targetName || '');
        onbForm.elements.TargetKey?.dispatchEvent(new Event('change'));
        openModal('#lc-onboarding');
    }

    // Analizi hesaba kaydet (giriş yapılmışsa) — Users.QuizAnswersJson
    async function saveProfileToServer(next) {
        if (!signedIn) return false;
        try {
            const res = await postJson(cfg.saveQuizUrl, {
                TargetKey: next.target, TransportMode: next.mode, Lifestyle: next.lifestyle, Schedule: next.schedule, LightSensitivity: next.light,
                TargetName: next.target === 'custom' ? next.targetName : null,
                TargetLat: next.target === 'custom' ? +next.targetLat : null,
                TargetLng: next.target === 'custom' ? +next.targetLng : null
            });
            return res.ok;
        } catch { return false; }
    }

    function applyProfile(next, message) {
        state.profile = next;
        store.set('locus.profile', state.profile);
        state.ai.clear();
        updateProfileLabel();
        drawTarget();
        map.flyTo([campus().lat, campus().lng], 12, { duration: 0.8 });
        search({ highlightRecs: true });
        saveProfileToServer(next).then(ok => toast(ok ? message : (signedIn ? 'Analiz bu cihazda kaydedildi.' : message)));
    }

    onbForm.addEventListener('submit', () => {
        const next = {};
        Object.entries(FIELD).forEach(([key, name]) => next[key] = onbForm.elements[name]?.value || DEFAULT_PROFILE[key] || null);
        if (next.target === 'custom' && !next.targetLat) {
            toast('Hedef için listeden bir yer seç ya da kampüslerden birini işaretle.');
            return;
        }
        closeModal('#lc-onboarding');
        applyProfile(next, 'Karakter analizin kaydedildi, öneriler güncellendi.');
    });

    // Harita üzerindeki hedef arama: okul, iş yeri, semt… ismini yazıp seç → hedef olur.
    window.LocusGeo?.attach($('#lc-map-target'), {
        onSelect(place) {
            applyProfile(Object.assign({}, state.profile, {
                target: 'custom', targetName: place.name, targetLat: place.lat, targetLng: place.lng
            }), `Hedef: ${place.name}`);
            $('#lc-map-target').blur();
        }
    });

    $('#lc-profile-btn')?.addEventListener('click', openOnboarding);

    // ---------------------------------------------------------- filtreler
    function syncFilterLabels() {
        const f = state.filters;
        $('#lc-max-price-val').textContent = f.maxPrice >= 100000 ? 'Limitsiz' : tl(f.maxPrice);
        $('#lc-max-commute-val').textContent = f.maxCommute >= 120 ? 'Limitsiz' : f.maxCommute + ' dk';
    }

    const searchDebounced = debounce(search, 250);
    const textSearchDebounced = debounce(search, 450);
    $('#lc-q').addEventListener('input', e => { state.filters.q = e.target.value; textSearchDebounced(); });
    $('#lc-q').addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); state.filters.q = e.target.value; search(); } });
    $('#lc-district').addEventListener('change', e => { state.filters.district = e.target.value; search(); });
    // "Anlaşılanlar" çipine tıklayınca o parça aramadan çıkarılır (ilçe çipi ilçe seçimini temizler).
    $('#lc-understood').addEventListener('keydown', e => { if (e.key === 'Enter' && e.target.closest('[data-chip]')) e.target.click(); });
    $('#lc-understood').addEventListener('click', e => {
        const chip = e.target.closest('[data-chip]'); if (!chip) return;
        if (chip.dataset.district) { state.filters.district = ''; $('#lc-district').value = ''; }
        const key = chip.dataset.word || chip.dataset.district;
        if (key) {
            // Yazılan metinden bu parçayı çıkar (Türkçe karakter farkını yok sayarak)
            state.filters.q = state.filters.q.split(/\s+/).filter(w => fold(w) !== fold(key)).join(' ').trim();
            $('#lc-q').value = state.filters.q;
        }
        search();
    });
    $('#lc-max-price').addEventListener('input', e => { state.filters.maxPrice = +e.target.value; syncFilterLabels(); searchDebounced(); });
    $('#lc-max-commute').addEventListener('input', e => { state.filters.maxCommute = +e.target.value; syncFilterLabels(); drawReach(); searchDebounced(); });
    $('#lc-sort').addEventListener('change', e => { state.filters.sort = e.target.value; search(); });

    // ---------------------------------------------------------- Ajax arama
    function searchParams() {
        const f = state.filters, p = state.profile;
        const params = new URLSearchParams(Object.assign(targetParams(), { mode: p.mode, lifestyle: p.lifestyle, schedule: p.schedule, light: p.light, sort: f.sort }));
        if (f.q.trim()) params.set('q', f.q.trim());
        if (f.district) params.set('district', f.district);
        if (f.maxPrice < 100000) params.set('maxPrice', f.maxPrice);
        if (f.maxCommute < 120) params.set('maxCommute', f.maxCommute);
        // Detaylı filtre paneli (oda, ısıtma, m², kat …); paneldeki maks. kira kaydırıcının önüne geçer
        for (const [k, v] of state.detail) {
            if (k === 'maxPrice') params.set('maxPrice', v); else params.append(k, v);
        }
        return params;
    }

    // ---------------------------------------------------------- Detaylı filtre paneli
    const filterForm = $('#lc-filter-form');
    state.detail = [];   // [ [ad, değer], … ]

    function readFilterForm() {
        const out = [];
        for (const el of filterForm.elements) {
            if (!el.name) continue;
            if (el.type === 'checkbox') { if (el.checked) out.push([el.name, el.value]); }
            else if (el.value !== '') out.push([el.name, el.value]);
        }
        return out;
    }
    function filterCount(list) {
        return new Set(list.map(([k]) => k)).size;   // aynı gruptaki çoklu seçim tek ölçüt sayılır
    }
    function syncFilterBadge() {
        const n = filterCount(state.detail), badge = $('#lc-filter-count');
        badge.hidden = n === 0; badge.textContent = n;
        $('#lc-filter-open').classList.toggle('active', n > 0);
    }
    $('#lc-filter-open').addEventListener('click', () => {
        // Panel her açılışta en üstten ve son uygulanan seçimlerle başlar
        filterForm.reset();
        for (const [k, v] of state.detail) {
            for (const el of filterForm.querySelectorAll(`[name="${k}"]`)) {
                if (el.type === 'checkbox') { if (el.value === v) el.checked = true; } else el.value = v;
            }
        }
        openModal('#lc-filter-modal');
        filterForm.scrollTop = 0;
        $('#lc-filter-modal .lc-modal-dialog').scrollTop = 0;
    });
    filterForm.addEventListener('submit', () => {
        state.detail = readFilterForm();
        syncFilterBadge();
        closeModal('#lc-filter-modal');
        search();
    });
    $('#lc-filter-clear').addEventListener('click', () => {
        filterForm.reset();
        state.detail = [];
        syncFilterBadge();
        closeModal('#lc-filter-modal');
        search();
    });

    async function search(opts = {}) {
        const params = searchParams();

        state.searchCtl?.abort();
        state.searchCtl = new AbortController();
        try {
            const res = await fetch(`${cfg.searchUrl}?${params}`, { signal: state.searchCtl.signal, headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            const data = await res.json().catch(() => ({}));
            if (!res.ok) throw new Error(data.error || 'İlanlar yüklenemedi. Lütfen tekrar deneyin.');
            state.properties = data.properties;
            state.transitFare = data.transitFare;
            state.fuel = data.fuel || state.fuel;
            renderUnderstood(data.understood || []);
            renderRecs(data.recommendations, opts.highlightRecs);
            renderList();
            renderMarkers();
        } catch (err) {
            if (err.name === 'AbortError') return;
            $('#lc-list').innerHTML = `<div class="lc-empty">${esc(err.message || 'İlanlar yüklenemedi. Lütfen tekrar deneyin.')}</div>`;
        }
    }

    // Arama kutusundan anlaşılanlar: "Kadıköy · 2+1 · Eşyalı · En fazla 30.000 ₺" (d: ilçe, w: serbest kelime)
    function renderUnderstood(chips) {
        const box = $('#lc-understood');
        if (!chips.length) { box.innerHTML = ''; return; }
        box.innerHTML = '<span class="lc-muted">Anlaşılan:</span> ' + chips.map(c => {
            const district = c.startsWith('d:') ? c.slice(2) : '';
            const word = c.startsWith('w:') ? c.slice(2) : '';
            const label = district ? 'İlçe: ' + district : word ? `"${word}"` : c;
            const removable = district || word;
            return `<span class="lc-uchip" ${removable ? `data-chip="1" role="button" tabindex="0" title="Aramadan çıkar"` : ''}
                ${district ? `data-district="${esc(district)}"` : ''} ${word ? `data-word="${esc(word)}"` : ''}>${esc(label)}${removable ? ' ✕' : ''}</span>`;
        }).join('');
    }

    // ---------------------------------------------------------- Sana özel öneriler
    // Öneriler her açılışta kapalı başlar; başlığa ya da "Göster"e basınca açılır.
    let recsCollapsed = true;
    function renderRecs(r, highlight) {
        const box = $('#lc-recs');
        state.recs = r;
        if (!r || !r.picks?.length) { box.hidden = true; return; }
        box.hidden = false;
        box.classList.toggle('collapsed', recsCollapsed);
        $('#lc-recs-toggle').textContent = recsCollapsed ? 'Göster' : 'Gizle';
        $('#lc-recs-n').textContent = `(${r.picks.length})`;
        $('#lc-recs-toggle').setAttribute('aria-expanded', String(!recsCollapsed));
        $('#lc-recs-summary').textContent = r.summary;
        $('#lc-recs-src').textContent = r.source === 'gemini'
            ? 'Kaynak: Google Gemini (ücretsiz katman) · yalnızca ilan verileri ve semt haritası kullanıldı'
            : 'Kaynak: Locus öneri motoru · karakter analizin + İstanbul semt karakter haritası';
        $('#lc-recs-list').innerHTML = r.picks.map((pk, i) => {
            const p = state.properties.find(x => x.propertyId === pk.propertyId);
            return `<article class="lc-rec" data-rec="${pk.propertyId}" tabindex="0" role="button">
                <div class="lc-rec-media">${p ? mediaHtml(p) : ''}<span class="lc-rec-rank">${i + 1}</span></div>
                <div class="lc-rec-body">
                    <b>${esc(pk.title)}</b>
                    <small class="lc-rec-head">${esc(pk.headline)}${p ? ` · ${tl(p.rentPrice)}` : ''}</small>
                    <ul>${pk.reasons.map(x => `<li>${esc(x)}</li>`).join('')}</ul>
                    ${pk.caution ? `<div class="lc-rec-caution">${esc(pk.caution)}</div>` : ''}
                </div>
            </article>`;
        }).join('');
        if (highlight) {
            // Analiz kaydedilince kutu açılmaz, yalnızca dikkat çekmek için kısa bir vurgu yapılır.
            box.classList.remove('flash'); void box.offsetWidth; box.classList.add('flash');
            if (!recsCollapsed) box.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
        }
    }

    function toggleRecs() {
        recsCollapsed = !recsCollapsed;
        renderRecs(state.recs);
    }
    $('#lc-recs-toggle').addEventListener('click', e => { e.stopPropagation(); toggleRecs(); });
    $('#lc-recs-head').addEventListener('click', e => { if (!e.target.closest('button')) toggleRecs(); });
    $('#lc-recs-list').addEventListener('click', e => {
        const el = e.target.closest('[data-rec]');
        if (el) openDetail(state.properties.find(p => p.propertyId === +el.dataset.rec));
    });
    $('#lc-recs-list').addEventListener('keydown', e => {
        const el = e.target.closest('[data-rec]');
        if (el && e.key === 'Enter') openDetail(state.properties.find(p => p.propertyId === +el.dataset.rec));
    });
    $('#lc-recs-ai')?.addEventListener('click', async e => {
        const btn = e.currentTarget, label = btn.textContent;
        btn.disabled = true; btn.textContent = '⏳ Yapay zekâ düşünüyor…';
        try {
            const res = await fetch(`${cfg.recommendUrl}?${searchParams()}`, { headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            if (!res.ok) throw new Error(res.status);
            const r = await res.json();
            renderRecs(r, true);
            if (r.source !== 'gemini') toast('Yapay zekâ şu an yanıt vermedi; Locus öneri motorunun sonucu gösteriliyor.');
        } catch { toast('Öneriler alınamadı.'); }
        finally { btn.disabled = false; btn.textContent = label; }
    });

    // ---------------------------------------------------------- liste
    function matchColor(score) { return score >= 85 ? '#0f9d58' : score >= 70 ? '#f59e0b' : '#ef4444'; }

    function mediaHtml(p) {
        const i = p.propertyId % PH_EMOJI.length;
        const cover = p.imageUrl || p.photos?.[0]?.url;
        return `<div class="lc-ph" style="background:${PH_BG[i]}">${PH_EMOJI[i]}</div>` +
            (cover ? `<img src="${esc(cover)}" alt="" loading="lazy" onerror="this.remove()">` : '') +
            (p.photos?.length ? `<span class="lc-photo-count-tag">${p.photos.length} fotoğraf</span>` : '');
    }

    function aiBoxHtml(r) {
        const items = r.analysis.split('\n').map(l => l.replace(/^\s*[-*•]\s*/, '').trim()).filter(Boolean)
            .map(l => `<li>${esc(l).replace(/\*\*(.+?)\*\*/g, '<b>$1</b>')}</li>`).join('');
        const src = 'Kural tabanlı analiz · ilan verilerinden üretildi';
        return `<ul>${items}</ul><div class="lc-ai-src">${src}</div>`;
    }

    function renderList() {
        const list = $('#lc-list');
        $('#lc-count').textContent = state.properties.length;
        if (!state.properties.length) {
            list.innerHTML = '<div class="lc-empty">Bu kriterlere uyan ev bulunamadı.<br>Arama metnini kısaltmayı ya da filtreleri gevşetmeyi dene.</div>';
            return;
        }

        list.innerHTML = state.properties.map(p => `
            <article class="lc-card" data-id="${p.propertyId}" tabindex="0">
                <div class="lc-card-media">
                    ${mediaHtml(p)}
                    <span class="lc-match" title="${esc(p.matchReasons.join(' · ') || 'Vibe Match uyum skoru')}">
                        <i class="lc-ring" style="background:conic-gradient(${matchColor(p.matchScore)} ${p.matchScore * 3.6}deg,#eee 0)"></i>%${p.matchScore} uyum
                    </span>
                    <span class="lc-commute-tag">${MODE_ICON[state.profile.mode]} ${Math.round(p.commuteMinutes)} dk</span>
                    <button type="button" class="lc-fav ${p.isFavorite ? 'on' : ''}" data-fav="${p.propertyId}" aria-pressed="${p.isFavorite}" aria-label="Favorilere ekle">${p.isFavorite ? '♥' : '♡'}</button>
                </div>
                <div class="lc-card-body">
                    <h3 class="lc-card-title">${esc(p.title)}</h3>
                    <div class="lc-card-meta">${esc([p.neighborhood, p.district].filter(Boolean).join(', '))} · ${esc(p.roomCount)} · ${p.netSquareMeters} m² net · ${esc(p.floorLabel)}</div>
                    ${p.vibeArea ? `<div class="lc-card-vibe ${vibeClass(p.vibeCategory)}">${esc(p.vibeArea)} · ${esc(p.vibeCategory)}</div>` : ''}
                    <div class="lc-badges">${cardBadges(p)}</div>
                    <div class="lc-card-price"><b>${tl(p.rentPrice)}</b><span>kira · gerçek maliyet ${tl(p.totalMonthlyCost)}/ay</span>
                        ${p.landlordRating ? `<span class="lc-rating-mini" title="Ev sahibi puanı">★ ${p.landlordRating.toFixed(1)} (${p.landlordReviewCount})</span>` : ''}</div>
                    <div class="lc-card-actions">
                        ${isOwn(p)
                            ? `<a class="lc-btn lc-btn-primary" href="${cfg.editUrl}/${p.propertyId}">İlanı düzenle</a>`
                            : `<button type="button" class="lc-btn lc-btn-ai" data-ai="${p.propertyId}">AI Analiz</button>`}
                        <button type="button" class="lc-btn" data-open="${p.propertyId}">Detay & Maliyet</button>
                    </div>
                    <div class="lc-ai-slot">${state.ai.has(p.propertyId) ? `<div class="lc-ai-box">${aiBoxHtml(state.ai.get(p.propertyId))}</div>` : ''}</div>
                </div>
            </article>`).join('');

        if (cfg.focusId) {
            const id = cfg.focusId; cfg.focusId = 0;
            const p = state.properties.find(x => x.propertyId === id);
            if (p) openDetail(p);
        }
    }

    const vibeClass = c => c === 'Sessiz & sakin' ? 'quiet' : c === 'Sosyal & hareketli' ? 'social' : 'balanced';

    // Kart üzerindeki kısa özellik rozetleri (Sahibinden parametrelerinden)
    function cardBadges(p) {
        const b = [];
        if (p.hasFiberInternet) b.push(['ok', 'Fiber']);
        if (p.isFurnished) b.push(['', 'Eşyalı']);
        if (p.hasBalcony) b.push(['', 'Balkon']);
        if (p.floorNumber >= 3 && !p.hasElevator) b.push(['warn', 'Asansörsüz ' + p.floorNumber + '. kat']);
        if (state.profile.mode === 'Car') b.push(p.parkingType === 'Yok' ? ['warn', 'Otopark yok'] : ['ok', p.parkingType]);
        if (p.isSubletAllowed) b.push(['', 'Erasmus devri']);
        return b.slice(0, 4).map(([cls, t]) => `<span class="lc-badge ${cls}">${esc(t)}</span>`).join('');
    }

    const favPending = new Set();   // çift tıklamada ikinci istek gönderilmez
    async function toggleFavorite(id, btn) {
        if (favPending.has(id)) return;
        if (!cfg.user) { toast('Favorilere eklemek için giriş yap.'); setTimeout(() => location.href = `${cfg.loginUrl}?returnUrl=${encodeURIComponent(location.pathname)}`, 900); return; }
        favPending.add(id);
        try {
            const res = await postJson(`${cfg.favoriteUrl}?id=${id}`);
            if (!res.ok) throw new Error(res.status);
            const { isFavorite } = await res.json();
            const p = state.properties.find(x => x.propertyId === id);
            if (p) p.isFavorite = isFavorite;
            $$(`[data-fav="${id}"]`).forEach(b => { b.classList.toggle('on', isFavorite); b.textContent = isFavorite ? '♥' : '♡'; b.setAttribute('aria-pressed', isFavorite); });
            toast(isFavorite ? 'Favorilere eklendi.' : 'Favorilerden çıkarıldı.');
        } catch { toast('Favori güncellenemedi.'); }
        finally { favPending.delete(id); }
    }

    $('#lc-list').addEventListener('click', e => {
        if (e.target.closest('a[href]')) return;   // "İlanı düzenle" bağlantısı kendi sayfasına gider
        const favBtn = e.target.closest('[data-fav]');
        if (favBtn) { toggleFavorite(+favBtn.dataset.fav, favBtn); return; }
        const aiBtn = e.target.closest('[data-ai]');
        if (aiBtn) { runAi(+aiBtn.dataset.ai, aiBtn, aiBtn.closest('.lc-card').querySelector('.lc-ai-slot')); return; }
        const card = e.target.closest('.lc-card');
        if (card && !e.target.closest('.lc-ai-box')) openDetail(state.properties.find(p => p.propertyId === +card.dataset.id));
    });
    $('#lc-list').addEventListener('keydown', e => {
        const card = e.target.closest('.lc-card');
        if (card && e.key === 'Enter' && e.target === card) openDetail(state.properties.find(p => p.propertyId === +card.dataset.id));
    });
    $('#lc-list').addEventListener('mouseover', e => highlight(+e.target.closest('.lc-card')?.dataset.id || 0));
    $('#lc-list').addEventListener('mouseleave', () => highlight(0));

    // ---------------------------------------------------------- markerlar
    function renderMarkers() {
        state.markers.forEach(m => m.remove());
        state.markers.clear();
        const bounds = L.latLngBounds([[campus().lat, campus().lng]]);

        state.properties.forEach(p => {
            const short = p.rentPrice >= 1000 ? Math.round(p.rentPrice / 1000) + 'B ₺' : tl(p.rentPrice);
            const m = L.marker([p.latitude, p.longitude], {
                icon: L.divIcon({ className: '', html: `<span class="lc-price-marker" data-mid="${p.propertyId}">${short}</span>`, iconSize: [0, 0] })
            }).addTo(map);
            m.bindPopup(`<b>${esc(p.title)}</b><br>%${p.matchScore} uyum · ${Math.round(p.commuteMinutes)} dk<br>
                <button type="button" class="lc-btn lc-btn-primary" style="margin-top:8px" data-popup-open="${p.propertyId}">Detayları gör</button>`);
            m.on('mouseover', () => highlight(p.propertyId, true));
            m.on('mouseout', () => highlight(0));
            state.markers.set(p.propertyId, m);
            bounds.extend([p.latitude, p.longitude]);
        });

        if (state.properties.length) map.fitBounds(bounds, { paddingTopLeft: [40, 40], paddingBottomRight: [40, 40 + sheetCover()], maxZoom: 14 });
    }

    document.addEventListener('click', e => {
        const b = e.target.closest('[data-popup-open]');
        if (b) { map.closePopup(); openDetail(state.properties.find(p => p.propertyId === +b.dataset.popupOpen)); }
    });

    function highlight(id, scrollCard) {
        $$('.lc-price-marker.hot').forEach(el => el.classList.remove('hot'));
        $$('.lc-card.hover').forEach(el => el.classList.remove('hover'));
        if (!id) return;
        $(`.lc-price-marker[data-mid="${id}"]`)?.classList.add('hot');
        state.markers.get(id)?.setZIndexOffset(900);
        const card = $(`.lc-card[data-id="${id}"]`);
        card?.classList.add('hover');
        if (scrollCard) card?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
    }

    // ---------------------------------------------------------- AI analiz (Ajax)
    async function runAi(id, btn, slot) {
        if (state.ai.has(id)) { slot.innerHTML = `<div class="lc-ai-box">${aiBoxHtml(state.ai.get(id))}</div>`; return; }
        const label = btn.innerHTML;
        btn.disabled = true; btn.innerHTML = '⏳ Analiz ediliyor…';
        slot.innerHTML = '<div class="lc-ai-box lc-muted">İlan analiz ediliyor…</div>';
        try {
            const res = await fetch(`${cfg.aiUrl}?id=${id}`, { headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            if (!res.ok) throw new Error(res.status);
            const data = await res.json();
            state.ai.set(id, data);
            slot.innerHTML = `<div class="lc-ai-box">${aiBoxHtml(data)}</div>`;
        } catch {
            slot.innerHTML = '<div class="lc-ai-box">Analiz şu an alınamadı. Lütfen tekrar deneyin.</div>';
        } finally {
            btn.disabled = false; btn.innerHTML = label;
        }
    }

    // ---------------------------------------------------------- modal yardımcıları
    function openModal(sel) { $(sel).classList.add('open'); document.body.style.overflow = 'hidden'; }
    function closeModal(sel) {
        $(sel).classList.remove('open'); document.body.style.overflow = '';
        if (sel === '#lc-detail') stopSunPlay();
    }
    $$('.lc-modal').forEach(m => m.addEventListener('click', e => { if (e.target.closest('[data-close]')) closeModal('#' + m.id); }));
    document.addEventListener('keydown', e => { if (e.key === 'Escape') $$('.lc-modal.open').forEach(m => closeModal('#' + m.id)); });

    function toast(msg) {
        const t = document.createElement('div');
        t.className = 'lc-toast'; t.textContent = msg;
        document.body.appendChild(t);
        setTimeout(() => t.remove(), 3200);
    }

    // ---------------------------------------------------------- detay modal
    let miniMap = null, miniLayer = null, costChart = null, routeCtl = null;

    const yesNo = v => v ? 'Var' : 'Yok';
    const evet = v => v ? 'Evet' : 'Hayır';

    function openDetail(p) {
        if (!p) return;
        state.current = p;
        $('#lc-detail-title').textContent = p.title;
        // İlan sahibi kendi ilanını açtıysa düzenleme kısayolu
        const own = isOwn(p);
        $('#lc-d-own').hidden = !own;
        $('#lc-d-edit').hidden = !own;
        if (own) $('#lc-d-edit').href = `${cfg.editUrl}/${p.propertyId}`;
        $('#lc-d-listing-no').textContent = p.listingNumber ? 'İlan No: ' + p.listingNumber : '';

        renderGallery(p);
        $('#lc-d-vibe-area').innerHTML = p.vibeArea
            ? `<span class="lc-card-vibe ${vibeClass(p.vibeCategory)}">${esc(p.vibeArea)} (${esc(p.district)}) · ${esc(p.vibeCategory)}</span>
               <small class="lc-muted">Sessizlik ${p.quietScore}/10 · Sosyal ${p.socialScore}/10 · Ulaşım ${p.transitScore}/10 — Locus semt haritası</small>` : '';

        const ll = $('#lc-d-landlord');
        ll.href = cfg.landlordUrl + p.landlordId;
        ll.innerHTML = `<span class="lc-avatar">${esc((p.landlordName || '?').trim().charAt(0).toLocaleUpperCase('tr-TR'))}</span><span><small>İlan sahibi</small><b>${esc(p.landlordName || 'İlan sahibi')}</b></span>` +
            (p.landlordRating ? `<span class="lc-rating-mini">★ ${p.landlordRating.toFixed(1)} / 5.0 · ${p.landlordReviewCount} yorum</span>` : '<span class="lc-rating-mini">Henüz yorum yok</span>') +
            '<span class="lc-chev">Profil →</span>';

        $('#lc-d-desc').textContent = p.description;
        $('#lc-d-stats').innerHTML = [
            ['Kira', tl(p.rentPrice)], ['Aidat', tl(p.dues)], ['Depozito', tl(p.deposit)],
            ['Oda', esc(p.roomCount)], ['Brüt / Net', `${p.grossSquareMeters} / ${p.netSquareMeters} m²`], ['Uyum', '%' + p.matchScore]
        ].map(([k, v]) => `<div class="lc-stat"><span>${k}</span><b>${v}</b></div>`).join('');
        $('#lc-d-badges').innerHTML = cardBadges(p);
        $('#lc-d-why').innerHTML = p.matchReasons.length
            ? `<b>Neden %${p.matchScore}?</b> ${p.matchReasons.map(r => `<span>${esc(r)}</span>`).join('')}` : '';
        $('#lc-d-vibe').innerHTML = [['Sessizlik', p.quietScore], ['Sosyal yaşam', p.socialScore], ['Ulaşım', p.transitScore]]
            .map(([k, v]) => `<div class="lc-vibe-bar"><span>${k}</span><div><i style="width:${v * 10}%"></i></div><b>${v}</b></div>`).join('');

        // Sahibinden tarzı ilan bilgileri tablosu
        $('#lc-d-spec').innerHTML = [
            ['İlan No', p.listingNumber], ['İlan Tarihi', new Date(p.createdAt).toLocaleDateString('tr-TR')],
            ['İlçe', p.district || '—'], ['Mahalle', p.neighborhood || '—'],
            ['m² (Brüt)', p.grossSquareMeters], ['m² (Net)', p.netSquareMeters], ['Oda Sayısı', p.roomCount],
            ['Bina Yaşı', p.buildingAge], ['Bulunduğu Kat', p.floorLabel], ['Kat Sayısı', p.totalFloors],
            ['Isıtma', p.heatingType], ['Banyo Sayısı', p.bathroomCount], ['Ayrı Tuvalet (WC)', p.toiletCount], ['Mutfak', p.kitchenType + ' Mutfak'],
            ['Balkon', yesNo(p.hasBalcony)], ['Asansör', yesNo(p.hasElevator)], ['Otopark', p.parkingType],
            ['Eşyalı', evet(p.isFurnished)], ['Fiber Altyapı', yesNo(p.hasFiberInternet)], ['Kullanım Durumu', p.usageStatus],
            ['Site İçerisinde', evet(p.isInComplex)], ['Site Adı', p.complexName || '—'], ['Enerji Sınıfı', p.energyRating || '—'],
            ['Tapu Durumu', p.deedStatus || '—'], ['Geçici Devir / Erasmus', p.isSubletAllowed ? 'İzin var' : 'İzin yok'],
            ['Cephe', FACADES[p.facade]?.tr || 'Güney']
        ].map(([k, v]) => `<div><dt>${k}</dt><dd>${esc(v)}</dd></div>`).join('');

        const cached = state.ai.get(p.propertyId);
        $('#lc-d-ai').innerHTML = cached ? `<div class="lc-ai-box">${aiBoxHtml(cached)}</div>` : 'Fiber, ısıtma, bina yaşı, kat/asansör ve balkon verilerini açıklamayla harmanlayıp risk & fırsat rozetleri üret.';
        $('#lc-d-ai-src').textContent = '';

        openModal('#lc-detail');
        renderCommute(p);
        initTransit(p);
        renderCost(p);
        loadReviews(p);
        initSun(p);
    }

    // ----- Fotoğraf galerisi (oda etiketine göre süzülebilir)
    const gallery = { photos: [], index: 0, room: '' };
    function renderGallery(p) {
        const wrap = $('#lc-d-gallery-wrap');
        gallery.photos = p.photos || [];
        gallery.index = 0; gallery.room = '';
        wrap.hidden = gallery.photos.length === 0;
        drawGallery();
    }
    function drawGallery() {
        const list = gallery.room ? gallery.photos.filter(x => x.roomType === gallery.room) : gallery.photos;
        if (!list.length) { $('#lc-d-gallery').innerHTML = ''; return; }
        gallery.index = Math.min(gallery.index, list.length - 1);
        const cur = list[gallery.index];
        const rooms = {};
        gallery.photos.forEach(x => rooms[x.roomType] = (rooms[x.roomType] || 0) + 1);
        $('#lc-d-gallery').innerHTML = `
            <div class="lc-gallery-main">
                <a href="${esc(cur.url)}" target="_blank" rel="noopener" title="Tam boyut aç"><img src="${esc(cur.url)}" alt="${esc(cur.roomType)}" /></a>
                <span class="lc-gallery-label">${esc(cur.roomType)}${cur.caption ? ' · ' + esc(cur.caption) : ''}</span>
                <span class="lc-gallery-pos">${gallery.index + 1} / ${list.length}</span>
                ${list.length > 1 ? '<button type="button" class="lc-gallery-nav prev" data-gnav="-1" aria-label="Önceki">‹</button><button type="button" class="lc-gallery-nav next" data-gnav="1" aria-label="Sonraki">›</button>' : ''}
            </div>
            <div class="lc-gallery-rooms">
                <button type="button" class="lc-chip ${gallery.room ? '' : 'active'}" data-groom="">Tümü (${gallery.photos.length})</button>
                ${Object.entries(rooms).map(([r, n]) => `<button type="button" class="lc-chip ${gallery.room === r ? 'active' : ''}" data-groom="${esc(r)}">${esc(r)} (${n})</button>`).join('')}
            </div>
            <div class="lc-gallery-thumbs">${list.map((x, i) => `<button type="button" class="${i === gallery.index ? 'on' : ''}" data-gi="${i}"><img src="${esc(x.url)}" alt="${esc(x.roomType)}" loading="lazy" /></button>`).join('')}</div>`;
    }
    $('#lc-d-gallery').addEventListener('click', e => {
        const nav = e.target.closest('[data-gnav]'), th = e.target.closest('[data-gi]'), room = e.target.closest('[data-groom]');
        const list = gallery.room ? gallery.photos.filter(x => x.roomType === gallery.room) : gallery.photos;
        if (nav) gallery.index = (gallery.index + +nav.dataset.gnav + list.length) % list.length;
        else if (th) gallery.index = +th.dataset.gi;
        else if (room) { gallery.room = room.dataset.groom; gallery.index = 0; }
        else return;
        drawGallery();
    });

    // ----- Önceki kiracı yorumları
    const starStr = n => '★'.repeat(Math.round(n)) + '☆'.repeat(5 - Math.round(n));

    function reviewHtml(r) {
        return `<article class="lc-review">
            <header><b>${esc(r.reviewer)}</b><span class="lc-stars-ro" title="${r.weighted} / 5">${starStr(r.rating)}</span>
                <small>${new Date(r.createdAt).toLocaleDateString('tr-TR', { month: 'long', year: 'numeric' })}</small></header>
            ${r.comment ? `<p>${esc(r.comment)}</p>` : ''}
            ${r.landlordComment ? `<blockquote class="lc-landlord-note"><b>Ev sahibi hakkında</b>${esc(r.landlordComment)}</blockquote>` : ''}
            <footer>Isınma ${r.heatingRating}/5 · Ev sahibi ${r.landlordRating}/5 · Temizlik ${r.cleanlinessRating}/5
                ${r.isMine ? `<button type="button" class="lc-link-btn lc-danger-link" data-delete-review="${r.reviewId}">Yorumumu sil</button>` : ''}</footer>
        </article>`;
    }

    async function loadReviews(p) {
        const box = $('#lc-d-reviews'), form = $('#lc-review-form');
        box.innerHTML = '<div class="lc-muted">Yükleniyor…</div>';
        form.hidden = true; $('#lc-review-login').hidden = true; $('#lc-d-review-sum').textContent = '';
        try {
            const res = await fetch(`${cfg.reviewsUrl}?id=${p.propertyId}`, { headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            if (!res.ok) throw new Error(res.status);
            const data = await res.json();
            if (state.current !== p) return;
            $('#lc-d-review-sum').textContent = data.summary.count ? `★ ${data.summary.weighted.toFixed(1)} / 5.0 · ${data.summary.count} yorum` : '';
            box.innerHTML = data.reviews.length ? data.reviews.map(reviewHtml).join('')
                : '<div class="lc-muted">Bu ev için henüz yorum yok. Ev sahibinin diğer ilanlarındaki yorumlar için profiline göz at.</div>';
            form.hidden = !data.canReview;
            $('#lc-review-login').hidden = data.signedIn;
            if (data.isOwner) box.insertAdjacentHTML('beforeend', '<div class="lc-muted" style="margin-top:8px">Bu senin ilanın; kendi ilanına yorum yapamazsın.</div>');
            resetStars();
        } catch {
            box.innerHTML = '<div class="lc-muted">Yorumlar yüklenemedi.</div>';
        }
    }

    // Kiracı kendi yorumunu silebilir (Ajax + JSON)
    $('#lc-d-reviews').addEventListener('click', async e => {
        const btn = e.target.closest('[data-delete-review]');
        if (!btn || !state.current) return;
        if (!confirm('Bu yorumu silmek istediğine emin misin?')) return;
        btn.disabled = true;
        try {
            const res = await postJson(`${cfg.deleteReviewUrl}?id=${btn.dataset.deleteReview}`);
            const data = await res.json().catch(() => ({}));
            if (!res.ok) { toast(data.error || 'Yorum silinemedi.'); btn.disabled = false; return; }
            toast('Yorumun silindi.');
            loadReviews(state.current);
        } catch { toast('Bağlantı hatası: yorum silinemedi.'); btn.disabled = false; }
    });

    // Yıldız seçiciler
    $$('.lc-stars').forEach(el => {
        el.innerHTML = [1, 2, 3, 4, 5].map(i => `<button type="button" data-v="${i}" aria-label="${i} yıldız">★</button>`).join('');
        el.addEventListener('click', e => {
            const b = e.target.closest('[data-v]'); if (!b) return;
            el.dataset.value = b.dataset.v;
            $$('button', el).forEach(x => x.classList.toggle('on', +x.dataset.v <= +b.dataset.v));
        });
    });
    function resetStars() {
        $$('.lc-stars').forEach(el => { el.dataset.value = ''; $$('button', el).forEach(x => x.classList.remove('on')); });
        $('#lc-review-form').elements.Comment.value = '';
        $('#lc-review-form').elements.LandlordComment.value = '';
        $('#lc-review-msg').textContent = '';
    }

    $('#lc-review-form').addEventListener('submit', async e => {
        e.preventDefault();
        const p = state.current; if (!p) return;
        const landlordComment = e.target.elements.LandlordComment.value.trim();
        const body = { PropertyId: p.propertyId, Comment: e.target.elements.Comment.value.trim() || null, LandlordComment: landlordComment || null };
        for (const el of $$('.lc-stars')) {
            if (!el.dataset.value) { $('#lc-review-msg').textContent = 'Lütfen tüm kategorileri puanla.'; return; }
            body[el.dataset.name] = +el.dataset.value;
        }
        const submit = e.target.querySelector('[type=submit]');
        if (submit.disabled) return;
        submit.disabled = true;
        try {
            const res = await postJson(cfg.addReviewUrl, body);
            const data = await res.json().catch(() => ({}));
            if (!res.ok) { $('#lc-review-msg').textContent = data.error || 'Yorum kaydedilemedi.'; return; }
            toast('Yorumun kaydedildi, teşekkürler.');
            loadReviews(p);
        } catch { $('#lc-review-msg').textContent = 'Yorum kaydedilemedi.'; }
        finally { submit.disabled = false; }
    });

    $('#lc-d-ai-btn').addEventListener('click', e => {
        if (state.current) runAi(state.current.propertyId, e.currentTarget, $('#lc-d-ai')).then(() => {
            // Kart içindeki slotu da senkron tut.
            const slot = $(`.lc-card[data-id="${state.current.propertyId}"] .lc-ai-slot`);
            const r = state.ai.get(state.current.propertyId);
            if (slot && r) slot.innerHTML = `<div class="lc-ai-box">${aiBoxHtml(r)}</div>`;
        });
    });

    // ----- Modül 1: Ulaşım Süresi Matrisi (canlı rota; servis yanıt vermezse tahmini süre)
    // Sunucudaki LocusScoring ile aynı katsayılar.
    const modeMinutes = (km, p) => ({
        Walk: Math.round(km / 4.8 * 60),
        Transit: Math.round(8 + km / 22 * 60 * (1.3 - p.transitScore * 0.04)),
        Car: Math.round(5 + (p.parkingType === 'Yok' ? 6 : 0) + km / 26 * 60)
    });
    const fuelCost = km => Math.round(km * 2 * state.fuel.days * state.fuel.litersPer100Km / 100 * state.fuel.pricePerLiter);

    function commuteStats(km, p) {
        const m = modeMinutes(km, p), mode = state.profile.mode;
        $('#lc-d-commute').innerHTML = [['Walk', 'Yürüme'], ['Transit', 'Toplu taşıma'], ['Car', 'Şahsi araç']]
            .map(([k, label]) => `<div class="lc-stat ${k === mode ? 'lc-stat-active' : ''}"><span>${label}</span><b>${m[k]} dk</b></div>`).join('');
        const parking = p.parkingType === 'Yok'
            ? '🅿️ Evde otopark <b>yok</b> — sokak parkı/İSPARK aboneliği maliyete eklenir, park yeri arama +6 dk.'
            : `🅿️ ${esc(p.parkingType)} mevcut.`;
        $('#lc-d-parking').innerHTML = `${parking} Araçla aylık yakıt tahmini: <b>${tl(fuelCost(km))}</b> (${km.toFixed(1)} km × 2 × ${state.fuel.days} gün)`;
        return m[mode];
    }

    function haversineKm(a, b) {
        const R = 6371, r = x => x * Math.PI / 180;
        const dLat = r(b[0] - a[0]), dLng = r(b[1] - a[1]);
        const h = Math.sin(dLat / 2) ** 2 + Math.cos(r(a[0])) * Math.cos(r(b[0])) * Math.sin(dLng / 2) ** 2;
        return R * 2 * Math.atan2(Math.sqrt(h), Math.sqrt(1 - h));
    }

    async function renderCommute(p) {
        const c = campus(), from = [p.latitude, p.longitude], to = [c.lat, c.lng], mode = state.profile.mode;
        commuteStats(haversineKm(from, to) * 1.3, p);
        $('#lc-d-route-src').textContent = 'tahmini';
        $('#lc-d-gmaps').href = `https://www.google.com/maps/dir/?api=1&origin=${from[0]},${from[1]}&destination=${to[0]},${to[1]}&travelmode=${GMAPS_MODE[mode]}`;

        if (!miniMap) {
            miniMap = L.map('lc-d-map', { zoomControl: false });
            L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', { className: 'lc-tiles', maxZoom: 19, attribution: '&copy; OpenStreetMap' }).addTo(miniMap);
            miniLayer = L.layerGroup().addTo(miniMap);
        }
        miniLayer.clearLayers();
        L.circleMarker(from, { radius: 7, color: '#18181b', fillColor: '#18181b', fillOpacity: 1 }).addTo(miniLayer);
        L.circleMarker(to, { radius: 8, color: '#fff', weight: 3, fillColor: '#ff385c', fillOpacity: 1 }).addTo(miniLayer);
        const line = L.polyline([from, to], { color: '#a1a1aa', dashArray: '4 6', weight: 2 }).addTo(miniLayer);
        // Modal açılırken kapsayıcı 0 boyutlu olabilir — yeniden ölç.
        requestAnimationFrame(() => { miniMap.invalidateSize(); miniMap.fitBounds(line.getBounds(), { padding: [20, 20] }); });

        routeCtl?.abort();
        routeCtl = new AbortController();
        try {
            // Şahsi araçta araç profili, diğerlerinde yaya ağı (toplu taşıma için yaklaşık hat).
            const profile = mode === 'Car' ? 'routed-car' : 'routed-foot';
            const url = `https://routing.openstreetmap.de/${profile}/route/v1/driving/${from[1]},${from[0]};${to[1]},${to[0]}?overview=simplified&geometries=geojson`;
            const res = await fetch(url, { signal: routeCtl.signal });
            const data = await res.json();
            const route = data.routes?.[0];
            if (!route || state.current !== p) return;
            const km = route.distance / 1000;
            commuteStats(km, p);
            if (mode === 'Car') renderCost(p, km);
            $('#lc-d-route-src').textContent = `canlı rota · ${km.toFixed(1)} km`;
            line.remove();
            const geo = L.geoJSON(route.geometry, { style: { color: mode === 'Car' ? '#7c3aed' : '#2563eb', weight: 4, opacity: .85 } }).addTo(miniLayer);
            miniMap.fitBounds(geo.getBounds(), { padding: [20, 20] });
        } catch { /* çevrimdışı / limit: tahmini değer kalır */ }
    }

    // ----- Modül 1b: Toplu Taşıma Alternatifleri (Transitous · sunucu üzerinden, önbellekli)
    const TRANSIT_ICON = {
        BUS: '🚌', COACH: '🚌', TROLLEYBUS: '🚎', SUBWAY: '🚇', METRO: '🚇', SUBURBAN: '🚆', RAIL: '🚆', REGIONAL_RAIL: '🚆',
        REGIONAL_FAST_RAIL: '🚆', LONG_DISTANCE: '🚆', HIGHSPEED_RAIL: '🚄', NIGHT_RAIL: '🚆', TRAM: '🚊', FERRY: '⛴️',
        FUNICULAR: '🚞', AERIAL_LIFT: '🚡', AREAL_LIFT: '🚡', CABLE_CAR: '🚡'
    };
    const transitState = { when: 'now', ctl: null, data: null, selected: -1, layer: null };
    const hm = iso => new Date(iso).toLocaleTimeString('tr-TR', { hour: '2-digit', minute: '2-digit', timeZone: 'Europe/Istanbul' });
    const durStr = m => m < 60 ? `${m} dakika` : `${Math.floor(m / 60)} saat${m % 60 ? ` ${m % 60} dakika` : ''}`;

    // Google encoded polyline çözücü (MOTIS precision 6/7 kullanır)
    function decodePolyline(str, precision = 6) {
        const f = 10 ** precision, pts = [];
        let i = 0, lat = 0, lng = 0;
        while (i < str.length) {
            for (const k of [0, 1]) {
                let shift = 0, result = 0, b;
                do { b = str.charCodeAt(i++) - 63; result |= (b & 0x1f) << shift; shift += 5; } while (b >= 0x20);
                const d = (result & 1) ? ~(result >> 1) : (result >> 1);
                if (k === 0) lat += d; else lng += d;
            }
            pts.push([lat / f, lng / f]);
        }
        return pts;
    }

    function legChip(l) {
        if (!l.isTransit) return `<span class="lc-tchip lc-tchip-walk" title="Yürüme${l.distanceMeters ? ` · ${l.distanceMeters} m` : ''}">🚶 ${l.minutes}</span>`;
        const bg = l.color || '#f5b301', fg = l.textColor || (l.color ? '#fff' : '#18181b');
        return `<span class="lc-tchip" style="background:${bg};color:${fg}" title="${esc(l.agency || '')}">${TRANSIT_ICON[l.mode] || '🚍'} ${esc(l.line || l.mode)}</span>`;
    }

    function legRow(l) {
        if (!l.isTransit) {
            return `<li class="lc-tleg-walk"><span class="lc-tleg-time">${hm(l.start)}</span>
                <span>${l.minutes} dk yürü${l.distanceMeters ? ` (${l.distanceMeters} m)` : ''} → <b>${esc(l.to)}</b></span></li>`;
        }
        return `<li><span class="lc-tleg-time">${hm(l.start)}</span>
            <span>${legChip(l)} <b>${esc(l.from)}</b> durağından${l.headsign ? ` <i>${esc(l.headsign)}</i> yönüne` : ''} bin,
            ${l.stops + 1} durak sonra <b>${esc(l.to)}</b> durağında in <small class="lc-muted">(${hm(l.end)} · ${l.minutes} dk)</small></span></li>`;
    }

    function itineraryHtml(it, i) {
        const firstTransit = it.legs.find(l => l.isTransit);
        const chain = it.legs.filter(l => l.isTransit || l.minutes > 0).map(legChip).join('<span class="lc-tsep">▸</span>');
        const open = i === transitState.selected;
        return `<div class="lc-transit-item ${open ? 'open' : ''}" data-i="${i}" role="button" tabindex="0" aria-expanded="${open}">
            <div class="lc-transit-top"><div class="lc-transit-chain">${chain}</div><b class="lc-transit-dur">${durStr(it.minutes)}</b></div>
            <div class="lc-transit-mid"><span>${hm(it.start)} - ${hm(it.end)}</span><b>≈ ${tl(it.estimatedFare)}</b></div>
            <div class="lc-transit-sub">Saat ${firstTransit ? `${hm(firstTransit.start)}, ${esc(firstTransit.from)} kalkışlı` : hm(it.start)}
                · ${it.transfers ? `${it.transfers} aktarma` : 'aktarmasız'} <span class="lc-transit-srcchip">${esc(it.source || '')}</span></div>
            ${open ? `<ol class="lc-transit-legs">${it.legs.filter(l => l.isTransit || l.minutes > 0).map(legRow).join('')}</ol>` : ''}
        </div>`;
    }

    function renderTransitList() {
        const box = $('#lc-d-transit'), data = transitState.data;
        if (!data) return;
        if (!data.itineraries.length) {
            box.innerHTML = `<div class="lc-muted">Bu saat için toplu taşıma rotası bulunamadı. Diğer zaman seçeneğini dene ya da yukarıdaki Google Maps bağlantısını kullan.</div>`;
            $('#lc-d-transit-src').textContent = '';
            return;
        }
        box.innerHTML = data.itineraries.map(itineraryHtml).join('');
        $('#lc-d-transit-src').textContent = `en hızlı ${durStr(Math.min(...data.itineraries.map(x => x.minutes)))}`;
    }

    // Yerel İETT/İBB veri durumunu atıf satırında göster (indiriliyor, yükleniyor, eski tarife …)
    function renderTransitStatus(local) {
        const el = $('#lc-transit-local');
        if (!el) return;
        if (!local) { el.textContent = ''; return; }
        el.textContent = local.state === 'ready'
            ? `İETT otobüs + metro + vapur verisi: ${local.stops.toLocaleString('tr-TR')} durak, ${local.routes.toLocaleString('tr-TR')} hat${local.stale ? ' · ' + local.message : ''}`
            : local.message;
    }

    function drawItinerary(it) {
        if (!miniMap) return;
        if (!transitState.layer) transitState.layer = L.layerGroup().addTo(miniMap);
        transitState.layer.clearLayers();
        if (!it) return;
        const all = [];
        for (const l of it.legs) {
            if (!l.polyline && !l.points?.length) continue;
            const pts = l.points?.length ? l.points : decodePolyline(l.polyline, l.precision);
            all.push(...pts);
            L.polyline(pts, l.isTransit
                ? { color: l.color || '#f5b301', weight: 5, opacity: .9 }
                : { color: '#52525b', weight: 3, dashArray: '2 6', opacity: .9 }).addTo(transitState.layer);
            if (l.isTransit && pts.length) L.circleMarker(pts[0], { radius: 5, color: '#18181b', weight: 2, fillColor: '#fff', fillOpacity: 1 })
                .bindTooltip(`${esc(l.line || '')} · ${esc(l.from)}`).addTo(transitState.layer);
        }
        if (all.length) miniMap.fitBounds(L.latLngBounds(all), { padding: [20, 20] });
    }

    async function loadTransit(p) {
        const box = $('#lc-d-transit');
        transitState.ctl?.abort();
        transitState.ctl = new AbortController();
        transitState.data = null; transitState.selected = -1;
        drawItinerary(null);
        $('#lc-d-transit-src').textContent = '';
        box.innerHTML = '<div class="lc-muted">Rotalar aranıyor…</div>';
        try {
            const params = new URLSearchParams(Object.assign({ id: p.propertyId, when: transitState.when }, targetParams()));
            const res = await fetch(`${cfg.transitUrl}?${params}`, { signal: transitState.ctl.signal, headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            const data = await res.json().catch(() => ({}));
            if (state.current !== p) return;
            renderTransitStatus(data.local);
            if (!res.ok) { box.innerHTML = `<div class="lc-muted">${esc(data.error || 'Toplu taşıma rotaları yüklenemedi.')}</div>`; return; }
            transitState.data = data;
            renderTransitList();
        } catch (e) {
            if (e.name !== 'AbortError' && state.current === p) box.innerHTML = '<div class="lc-muted">Bağlantı hatası: rotalar yüklenemedi.</div>';
        }
    }

    // Toplu taşıma kullanmayan profillerde servis gereksiz yere çağrılmasın: istek üzerine yükle.
    function initTransit(p) {
        if (state.profile.mode === 'Transit') { loadTransit(p); return; }
        transitState.ctl?.abort();
        transitState.data = null; transitState.selected = -1;
        drawItinerary(null);
        $('#lc-d-transit-src').textContent = '';
        $('#lc-d-transit').innerHTML = '<button type="button" class="lc-btn lc-btn-sm" data-transit-load>Toplu taşıma seçeneklerini göster</button>';
    }

    $('#lc-d-transit-when').addEventListener('click', e => {
        const b = e.target.closest('[data-when]');
        if (!b || !state.current || b.dataset.when === transitState.when) return;
        transitState.when = b.dataset.when;
        $$('[data-when]', e.currentTarget).forEach(x => x.classList.toggle('active', x === b));
        loadTransit(state.current);
    });

    function toggleItinerary(el) {
        const i = +el.dataset.i;
        transitState.selected = transitState.selected === i ? -1 : i;
        renderTransitList();
        drawItinerary(transitState.data?.itineraries[transitState.selected]);
    }
    $('#lc-d-transit').addEventListener('click', e => {
        if (e.target.closest('[data-transit-load]') && state.current) { loadTransit(state.current); return; }
        const item = e.target.closest('.lc-transit-item');
        if (item) toggleItinerary(item);
    });
    $('#lc-d-transit').addEventListener('keydown', e => {
        const item = e.target.closest('.lc-transit-item');
        if (item && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); toggleItinerary(item); }
    });

    // ----- Modül 2: Gerçek Yaşam Maliyeti (Chart.js)
    // liveKm verilirse (canlı araç rotası) yakıt gerçek mesafeden yeniden hesaplanır.
    function renderCost(p, liveKm) {
        const mode = state.profile.mode;
        const items = [
            { label: 'Çıplak kira', value: p.rentPrice, color: '#ff385c' },
            { label: 'Aidat', value: p.dues, color: '#f59e0b' },
            { label: 'Tahmini fatura', value: p.estimatedUtilities, color: '#2563eb' }
        ];
        if (mode === 'Car') {
            items.push({ label: `Yakıt / benzin (${state.fuel.litersPer100Km} L/100 km × ${tl(state.fuel.pricePerLiter)})`, value: liveKm ? fuelCost(liveKm) : p.monthlyFuelCost, color: '#7c3aed' });
            items.push({ label: p.parkingType === 'Yok' ? 'Otopark (evde yok → İSPARK)' : `Otopark (${p.parkingType}, dahil)`, value: p.monthlyParkingCost, color: '#64748b' });
        } else {
            items.push({ label: mode === 'Walk' ? 'Yol masrafı (yürüme)' : `Yol masrafı (44 biniş × ${tl(state.transitFare)})`, value: p.monthlyTransportCost, color: '#10b981' });
        }
        const total = items.reduce((s, i) => s + i.value, 0);
        $('#lc-cost-total').textContent = tl(total);
        $('#lc-cost-list').innerHTML = items.map(i =>
            `<div><span><i class="lc-dot" style="background:${i.color}"></i>${esc(i.label)}</span><b>${tl(i.value)}</b></div>`).join('') +
            `<div class="lc-total-row"><span>Toplam</span><span>${tl(total)}</span></div>`;

        if (typeof Chart === 'undefined') return;
        const data = { labels: items.map(i => i.label), datasets: [{ data: items.map(i => i.value), backgroundColor: items.map(i => i.color), borderWidth: 2, borderColor: '#fff', hoverOffset: 8 }] };
        if (costChart) { costChart.data = data; costChart.update(); return; }
        costChart = new Chart($('#lc-cost-chart'), {
            type: 'doughnut', data,
            options: {
                cutout: '70%', maintainAspectRatio: false, animation: { animateRotate: true, duration: 500 },
                plugins: {
                    legend: { display: false },
                    tooltip: { callbacks: { label: ctx => ` ${ctx.label}: ${tl(ctx.parsed)} (%${Math.round(ctx.parsed / ctx.dataset.data.reduce((a, b) => a + b, 0) * 100)})` } }
                }
            }
        });
    }

    // ----- Modül 5: Gün Işığı & Cephe Simülatörü (gerçek güneş konumu + karşı bina gölgesi + ihtiyaç analizi)
    const R_ = Math.PI / 180;
    const FACADE_AZ = { North: 0, East: 90, South: 180, West: 270 };
    // hour: simülasyon saati. Kaydırıcının 5 dakikalık adımından bağımsız tutulur; aksi hâlde oynatma sırasında
    // her karedeki küçük artış kaydırıcıda aynı adıma yuvarlanır ve saat hiç ilerlemez.
    const sun = { season: 'today', playing: false, raf: 0, obstFloors: 5, stats: null, hour: 12 };

    function seasonDate(season) {
        const y = new Date().getFullYear();
        return season === 'winter' ? new Date(y, 11, 21) : season === 'spring' ? new Date(y, 2, 20)
            : season === 'summer' ? new Date(y, 5, 21) : new Date();
    }

    /** NOAA güneş konumu: tarih + İstanbul saati (UTC+3) + enlem/boylam → yükseklik ve azimut (kuzeyden saat yönü). */
    function solarPosition(date, hour, lat, lng) {
        const utcMin = (hour - 3) * 60;
        const jd = Date.UTC(date.getFullYear(), date.getMonth(), date.getDate()) / 864e5 + 2440587.5 + utcMin / 1440;
        const T = (jd - 2451545) / 36525;
        const L0 = ((280.46646 + T * (36000.76983 + T * 0.0003032)) % 360 + 360) % 360;
        const M = 357.52911 + T * (35999.05029 - 0.0001537 * T);
        const e = 0.016708634 - T * (0.000042037 + 0.0000001267 * T);
        const C = Math.sin(M * R_) * (1.914602 - T * (0.004817 + 0.000014 * T)) + Math.sin(2 * M * R_) * (0.019993 - 0.000101 * T) + Math.sin(3 * M * R_) * 0.000289;
        const omega = 125.04 - 1934.136 * T;
        const lambda = L0 + C - 0.00569 - 0.00478 * Math.sin(omega * R_);
        const eps = 23 + (26 + (21.448 - T * (46.815 + T * (0.00059 - T * 0.001813))) / 60) / 60 + 0.00256 * Math.cos(omega * R_);
        const decl = Math.asin(Math.sin(eps * R_) * Math.sin(lambda * R_)) / R_;
        const y = Math.tan(eps / 2 * R_) ** 2;
        const eot = 4 / R_ * (y * Math.sin(2 * L0 * R_) - 2 * e * Math.sin(M * R_) + 4 * e * y * Math.sin(M * R_) * Math.cos(2 * L0 * R_)
            - 0.5 * y * y * Math.sin(4 * L0 * R_) - 1.25 * e * e * Math.sin(2 * M * R_));
        const tst = ((utcMin + eot + 4 * lng) % 1440 + 1440) % 1440;
        const ha = tst / 4 - 180;
        const cosZ = Math.sin(lat * R_) * Math.sin(decl * R_) + Math.cos(lat * R_) * Math.cos(decl * R_) * Math.cos(ha * R_);
        let alt = 90 - Math.acos(Math.max(-1, Math.min(1, cosZ))) / R_;
        if (alt > -1) alt += 1.02 / Math.tan((alt + 10.3 / (alt + 5.11)) * R_) / 60;   // atmosferik kırılma
        const az = Math.atan2(Math.sin(ha * R_), Math.cos(ha * R_) * Math.sin(lat * R_) - Math.tan(decl * R_) * Math.cos(lat * R_)) / R_ + 180;
        return { alt, az: (az + 360) % 360 };
    }

    // Karşı binanın oluşturduğu ufuk açısı: pencereden sokak boyunca bakış açısına göre (yan tarafta mesafe uzar).
    function geometry(p) {
        const dense = p.transitScore >= 8 || p.socialScore >= 8;
        const street = dense ? 12 : 18;                         // m, karşı binaya uzaklık
        const windowH = Math.max(0, p.floorNumber) * 3 + 1.5;   // pencere ortası yüksekliği (m)
        const neighborH = sun.obstFloors * 3;
        return { street, windowH, neighborH, facadeAz: FACADE_AZ[p.facade] ?? 180 };
    }
    function obstructionAlt(g, relAz) {
        const h = g.neighborH - g.windowH;
        if (h <= 0) return 0;
        const dist = g.street / Math.max(0.15, Math.cos(relAz * R_));
        return Math.atan2(h, dist) / R_;
    }
    // Pencereye düşen doğrudan güneş oranı (0–1) ve durum
    function sunOnWindow(p, pos, g) {
        const rel = ((pos.az - g.facadeAz + 540) % 360) - 180;   // -180..180, 0 = tam karşıdan
        if (pos.alt <= 0) return { f: 0, state: 'night', rel };
        if (Math.abs(rel) >= 88) return { f: 0, state: 'behind', rel };
        if (pos.alt <= obstructionAlt(g, rel)) return { f: 0, state: 'blocked', rel };
        return { f: Math.max(0, Math.cos(pos.alt * R_) * Math.cos(rel * R_)), state: 'direct', rel };
    }

    function dayStats(p, date, g) {
        let direct = 0, first = null, last = null, morning = 0, afternoon = 0, daylight = 0, earliestDirect = null;
        const segs = [];
        for (let h = 5; h < 21; h += 1 / 12) {
            const pos = solarPosition(date, h, p.latitude, p.longitude);
            const s = sunOnWindow(p, pos, g);
            if (pos.alt > 0) daylight += 1 / 12;
            if (s.state === 'direct' && s.f > 0.05) {
                direct += 1 / 12;
                if (first == null) first = h;
                last = h;
                if (h < 12) morning += 1 / 12;
                if (h >= 14) afternoon += 1 / 12;
                if (earliestDirect == null) earliestDirect = h;
            }
            segs.push(s.state === 'direct' && s.f > 0.05 ? 'direct' : pos.alt > 0 ? (s.state === 'blocked' ? 'blocked' : 'day') : 'night');
        }
        return { direct, first, last, morning, afternoon, daylight, segs };
    }

    const hhmm = h => `${String(Math.floor(h)).padStart(2, '0')}:${String(Math.round((h % 1) * 60) % 60).padStart(2, '0')}`;

    function initSun(p) {
        stopSunPlay();
        const dense = p.transitScore >= 8 || p.socialScore >= 8;
        // Varsayılan karşı bina: yoğun semtte en az 5 kat, sakin semtte binanın kendi yüksekliği (en fazla 4)
        sun.obstFloors = dense ? Math.max(p.totalFloors || 4, 5) : Math.min(Math.max(p.totalFloors || 2, 2), 4);
        $('#lc-sun-obst').value = sun.obstFloors;
        const now = new Date().getHours() + new Date().getMinutes() / 60;
        sun.hour = Math.min(21, Math.max(5, now));
        $('#lc-sun-time').value = sun.hour;
        $('#lc-d-facade').textContent = `${FACADES[p.facade]?.tr || 'Güney'} cephe · ${p.floorLabel}`;
        updateSunAnalysis();
        drawSun();
    }

    function updateSunAnalysis() {
        const p = state.current; if (!p) return;
        const g = geometry(p);
        const date = seasonDate(sun.season);
        sun.stats = dayStats(p, date, g);
        const W = dayStats(p, seasonDate('winter'), g), S = dayStats(p, seasonDate('spring'), g), Y = dayStats(p, seasonDate('summer'), g);

        $('#lc-sun-obst-val').textContent = sun.obstFloors === 0 ? 'Açık manzara'
            : `${sun.obstFloors} kat (≈${sun.obstFloors * 3} m) · ${Math.round(obstructionAlt(g, 0))}° gölge açısı`;

        // Günlük çizelge (05–21)
        const colors = { direct: '#fbbf24', day: '#e5e7eb', blocked: '#94a3b8', night: '#334155' };
        const n = sun.stats.segs.length;
        $('#lc-sun-timeline').style.background = 'linear-gradient(90deg,' + sun.stats.segs
            .map((s, i) => `${colors[s]} ${(i / n * 100).toFixed(2)}% ${((i + 1) / n * 100).toFixed(2)}%`).join(',') + ')';

        const row = (label, st) => `<div><span>${label}</span><b>${st.direct.toFixed(1)} sa</b>
            <small>${st.first != null ? `${hhmm(st.first)}–${hhmm(st.last)}` : 'direkt güneş yok'}</small></div>`;
        $('#lc-sun-seasons').innerHTML = `<b>Pencereye direkt güneş</b>${row('Kış (21 Ara)', W)}${row('Bahar (20 Mar)', S)}${row('Yaz (21 Haz)', Y)}`;

        // İhtiyaçlara göre değerlendirme
        const prof = state.profile, facade = p.facade;
        const needs = [];
        const add = (icon, title, level, text, mine) => needs.push({ icon, title, level, text, mine });
        add('🔥', 'Kışın güneşle ısınma', W.direct >= 3 ? 'ok' : W.direct >= 1 ? 'warn' : 'bad',
            W.direct >= 3 ? `Kışın günde ~${W.direct.toFixed(1)} saat direkt güneş: oda ısınır, nem ve küf riski düşük.`
                : W.direct >= 1 ? `Kışın yalnızca ~${W.direct.toFixed(1)} saat güneş: ısınmaya katkısı sınırlı.`
                    : 'Kışın pencereye neredeyse hiç direkt güneş girmiyor: daha soğuk ve nemli olabilir, ısınma faturası artar.',
            prof.light === 'High');
        add('🌱', 'Bitki yetiştirme', S.direct >= 4 ? 'ok' : S.direct >= 2 ? 'warn' : 'bad',
            S.direct >= 4 ? `Baharda ~${S.direct.toFixed(1)} saat güneş: güneş seven bitkiler (fesleğen, sukulent) için uygun.`
                : S.direct >= 2 ? 'Orta ışık: gölge seven bitkiler (paşa kılıcı, sarmaşık) daha iyi olur.'
                    : 'Az ışık: yalnızca gölgeye dayanıklı bitkiler yaşar.', false);
        const glare = Y.afternoon >= 2 && facade === 'West';
        add('📚', 'Ders çalışma masası', facade === 'North' ? 'ok' : glare ? 'warn' : 'ok',
            facade === 'North' ? 'Kuzey ışığı gün boyu yumuşak ve eşit: ekranda parlama yapmaz, çalışmak için ideal.'
                : glare ? 'Öğleden sonra güneşi masaya ve ekrana direkt vurur: masayı pencereye dik yerleştir, tül perde kullan.'
                    : facade === 'East' ? 'Güneş sabah gelir, öğleden sonra ışık yumuşar: öğleden sonra çalışmak rahat.'
                        : 'Öğle saatlerinde güçlü ışık var; masayı pencereye dik koymak parlamayı azaltır.',
            prof.schedule === 'NightOwl' || prof.lifestyle === 'Quiet');
        const earlySummer = Y.first != null && Y.first < 8 && (facade === 'East' || facade === 'South');
        add('😴', 'Sabah uykusu', earlySummer ? (prof.schedule === 'NightOwl' ? 'bad' : 'warn') : 'ok',
            earlySummer ? `Yazın güneş ${hhmm(Y.first)} gibi odaya giriyor: geç uyuyorsan karartma perde şart.`
                : 'Sabah erken saatlerde odaya direkt güneş girmiyor; uyku düzenini bozmaz.',
            prof.schedule === 'NightOwl');
        add('🌡️', 'Yaz sıcağı', Y.afternoon >= 3 ? 'bad' : Y.afternoon >= 1.5 ? 'warn' : 'ok',
            Y.afternoon >= 3 ? `Yazın öğleden sonra ~${Y.afternoon.toFixed(1)} saat güneş: oda çok ısınır, klima / güneşlik gerekebilir.`
                : Y.afternoon >= 1.5 ? 'Yazın öğleden sonra bir süre güneş alır; perdeyle idare edilir.'
                    : 'Yazın öğleden sonraki sıcak güneşi almaz; serin kalır.', prof.light === 'High');
        add('👕', 'Çamaşır kurutma', p.hasBalcony && S.direct >= 3 ? 'ok' : p.hasBalcony ? 'warn' : 'bad',
            p.hasBalcony ? (S.direct >= 3 ? 'Balkon güneş alıyor: çamaşır hızlı kurur.' : 'Balkon var ama güneş süresi kısa; kurutma yavaş olabilir.')
                : 'Balkon yok: çamaşırlar içeride kurutulur, nem artabilir.', false);

        const verdict = { ok: 'Uygun', warn: 'Dikkat', bad: 'Uygun değil' };
        $('#lc-sun-needs').innerHTML = '<b>İhtiyacına göre</b>' + needs
            .sort((a, b) => (b.mine ? 1 : 0) - (a.mine ? 1 : 0))
            .map(x => `<div class="lc-need ${x.level} ${x.mine ? 'mine' : ''}"><span>${x.icon}</span><div><b>${x.title}</b> <span class="lc-need-verdict">${verdict[x.level]}</span>${x.mine ? ' <small class="lc-need-tag">senin için önemli</small>' : ''}<p>${esc(x.text)}</p></div></div>`)
            .join('');
    }

    function drawSun() {
        const p = state.current; if (!p) return;
        const hour = sun.hour;
        const facade = FACADES[p.facade] ? p.facade : 'South';
        const g = geometry(p);
        const date = seasonDate(sun.season);
        const pos = solarPosition(date, hour, p.latitude, p.longitude);
        const s = sunOnWindow(p, pos, g);
        const canvas = $('#lc-sun-canvas'), ctx = canvas.getContext('2d');
        const W = canvas.width, H = canvas.height, cx = W / 2, cy = H / 2;

        // Oda ölçüsü: net m²'den (en-boy ~1.3), ekran ölçeği px/m
        const area = Math.max(12, Math.min(60, p.netSquareMeters / Math.max(1, (parseInt(p.roomCount) || 1) + 0.6)));
        const depthM = Math.sqrt(area / 1.3), widthM = depthM * 1.3;
        const scale = Math.min(300 / widthM, 220 / depthM);
        const horiz = facade === 'North' || facade === 'South';
        const rw = (horiz ? widthM : depthM) * scale, rh = (horiz ? depthM : widthM) * scale;
        const rx = cx - rw / 2, ry = cy - rh / 2, Rr = 205;

        $('#lc-sun-time-val').textContent = hhmm(hour);
        ctx.clearRect(0, 0, W, H);

        // Gökyüzü tonu
        const day = Math.max(0, Math.min(1, pos.alt / 40));
        ctx.fillStyle = pos.alt > 0 ? `rgba(255, ${220 + day * 25}, ${170 + day * 70}, ${0.15 + day * 0.25})` : 'rgba(30, 41, 59, .18)';
        ctx.fillRect(0, 0, W, H);

        // Pusula
        ctx.strokeStyle = '#e4e4e7'; ctx.setLineDash([3, 6]); ctx.lineWidth = 1;
        ctx.beginPath(); ctx.arc(cx, cy, Rr, 0, Math.PI * 2); ctx.stroke(); ctx.setLineDash([]);
        ctx.fillStyle = '#a1a1aa'; ctx.font = '600 13px Inter, sans-serif'; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
        [['K', 0], ['D', 90], ['G', 180], ['B', 270]].forEach(([t, a]) =>
            ctx.fillText(t, cx + Math.sin(a * R_) * (Rr + 18), cy - Math.cos(a * R_) * (Rr + 18)));

        // Günlük güneş yörüngesi
        ctx.strokeStyle = 'rgba(245, 158, 11, .45)'; ctx.lineWidth = 2; ctx.beginPath();
        let started = false;
        for (let h = 4; h <= 21; h += 0.2) {
            const q = solarPosition(date, h, p.latitude, p.longitude); if (q.alt <= 0) { started = false; continue; }
            const k = Rr - q.alt * 2;
            const x = cx + Math.sin(q.az * R_) * k, y = cy - Math.cos(q.az * R_) * k;
            started ? ctx.lineTo(x, y) : ctx.moveTo(x, y); started = true;
        }
        ctx.stroke();

        // Karşı bina (pencerenin karşısında, sokak genişliği kadar uzakta)
        const out = { North: [0, -1], South: [0, 1], East: [1, 0], West: [-1, 0] }[facade];
        const wallMid = { North: [cx, ry], South: [cx, ry + rh], East: [rx + rw, cy], West: [rx, cy] }[facade];
        if (sun.obstFloors > 0) {
            const dist = Math.min(150, g.street * scale * 0.6 + 30), thick = 18 + Math.min(40, sun.obstFloors * 3), len = (horiz ? rw : rh) * 1.6;
            const bx = wallMid[0] + out[0] * dist, by = wallMid[1] + out[1] * dist;
            ctx.fillStyle = g.neighborH > g.windowH ? 'rgba(100,116,139,.35)' : 'rgba(148,163,184,.18)';
            if (horiz) ctx.fillRect(bx - len / 2, by - (out[1] < 0 ? thick : 0), len, thick);
            else ctx.fillRect(bx - (out[0] < 0 ? thick : 0), by - len / 2, thick, len);
            ctx.fillStyle = '#64748b'; ctx.font = '500 11px Inter, sans-serif';
            const lx = Math.max(55, Math.min(W - 55, bx + out[0] * (thick + 30))), ly = Math.max(14, Math.min(H - 14, by + out[1] * (thick / 2 + 14)));
            ctx.fillText(`Karşı bina ${sun.obstFloors} kat`, lx, ly);
        }

        // Oda
        ctx.fillStyle = '#ffffff'; ctx.strokeStyle = '#18181b'; ctx.lineWidth = 6;
        ctx.fillRect(rx, ry, rw, rh); ctx.strokeRect(rx, ry, rw, rh);

        // Pencere (1.4 m genişlik)
        const ww = Math.min((horiz ? rw : rh) * 0.6, 1.4 * scale * 1.4);
        const win = {
            North: [[cx - ww / 2, ry], [cx + ww / 2, ry]],
            South: [[cx - ww / 2, ry + rh], [cx + ww / 2, ry + rh]],
            East: [[rx + rw, cy - ww / 2], [rx + rw, cy + ww / 2]],
            West: [[rx, cy - ww / 2], [rx, cy + ww / 2]]
        }[facade];

        // Zemine düşen ışık lekesi: denizlik 0.9 m, pencere üstü 2.2 m → güneş yüksekliğine göre yakın/uzak sınır
        if (s.state === 'direct') {
            const d = [-Math.sin(pos.az * R_), Math.cos(pos.az * R_)];   // ışığın yatay ilerleme yönü (kanvas)
            const tanA = Math.tan(Math.max(pos.alt, 2) * R_);
            const near = Math.min(900, 0.9 / tanA * scale), far = Math.min(900, 2.2 / tanA * scale);
            ctx.save();
            ctx.beginPath(); ctx.rect(rx + 3, ry + 3, rw - 6, rh - 6); ctx.clip();
            const a = 0.3 + 0.55 * s.f;
            const grad = ctx.createLinearGradient(win[0][0] + d[0] * near, win[0][1] + d[1] * near, win[0][0] + d[0] * far, win[0][1] + d[1] * far);
            grad.addColorStop(0, `rgba(253, 186, 45, ${a})`); grad.addColorStop(1, `rgba(253, 224, 71, ${a * 0.45})`);
            ctx.fillStyle = grad;
            ctx.beginPath();
            ctx.moveTo(win[0][0] + d[0] * near, win[0][1] + d[1] * near); ctx.lineTo(win[1][0] + d[0] * near, win[1][1] + d[1] * near);
            ctx.lineTo(win[1][0] + d[0] * far, win[1][1] + d[1] * far); ctx.lineTo(win[0][0] + d[0] * far, win[0][1] + d[1] * far);
            ctx.closePath(); ctx.fill();
            ctx.restore();

            ctx.strokeStyle = 'rgba(245, 158, 11, .5)'; ctx.lineWidth = 1.5;
            for (let i = 0; i <= 4; i++) {
                const t = i / 4, x = win[0][0] + (win[1][0] - win[0][0]) * t, y = win[0][1] + (win[1][1] - win[0][1]) * t;
                ctx.beginPath(); ctx.moveTo(x - d[0] * 50, y - d[1] * 50); ctx.lineTo(x + d[0] * 20, y + d[1] * 20); ctx.stroke();
            }
        }

        ctx.strokeStyle = '#7dd3fc'; ctx.lineWidth = 8; ctx.lineCap = 'round';
        ctx.beginPath(); ctx.moveTo(...win[0]); ctx.lineTo(...win[1]); ctx.stroke(); ctx.lineCap = 'butt';

        ctx.fillStyle = '#71717a'; ctx.font = '500 12px Inter, sans-serif';
        ctx.fillText(`Oda ≈ ${widthM.toFixed(1)} × ${depthM.toFixed(1)} m`, cx, cy - 8);
        ctx.fillText(`Pencere: ${FACADES[facade].tr} · ${p.floorLabel}`, cx, cy + 10);

        // Güneş
        if (pos.alt > 0) {
            const k = Rr - pos.alt * 2;
            const sx = cx + Math.sin(pos.az * R_) * k, sy = cy - Math.cos(pos.az * R_) * k;
            const glow = ctx.createRadialGradient(sx, sy, 4, sx, sy, 34);
            glow.addColorStop(0, 'rgba(251, 191, 36, .9)'); glow.addColorStop(1, 'rgba(251, 191, 36, 0)');
            ctx.fillStyle = glow; ctx.beginPath(); ctx.arc(sx, sy, 34, 0, Math.PI * 2); ctx.fill();
            ctx.fillStyle = s.state === 'blocked' ? '#94a3b8' : '#f59e0b'; ctx.beginPath(); ctx.arc(sx, sy, 13, 0, Math.PI * 2); ctx.fill();
        } else {
            ctx.fillStyle = '#475569'; ctx.fillText('Güneş ufkun altında', cx, ry - 30);
        }

        // Çizelge üzerindeki şimdiki saat işareti
        $('#lc-sun-now').style.left = `${(hour - 5) / 16 * 100}%`;

        const stateTxt = {
            direct: `<b>Pencereye direkt güneş</b> (%${Math.round(s.f * 100)} şiddet)`,
            blocked: '<b>Karşı binanın gölgesinde</b>',
            behind: '<b>Güneş cephenin arkasında</b> · dolaylı ışık',
            night: '<b>Güneş batmış</b>'
        }[s.state];
        const st = sun.stats;
        $('#lc-sun-info').innerHTML = `
            <span>${stateTxt}</span>
            <span>Yükseklik <b>${Math.max(0, Math.round(pos.alt))}°</b> · Azimut <b>${Math.round(pos.az)}°</b></span>
            <span>Bu gün <b>${st ? st.direct.toFixed(1) : '–'} sa</b> direkt güneş${st && st.first != null ? ` (${hhmm(st.first)}–${hhmm(st.last)})` : ''}</span>`;
    }

    function stopSunPlay() {
        sun.playing = false;
        cancelAnimationFrame(sun.raf);
        const b = $('#lc-sun-play');
        if (b) { b.textContent = 'Günü oynat'; b.setAttribute('aria-pressed', 'false'); }
    }
    $('#lc-sun-play').addEventListener('click', e => {
        if (sun.playing) { stopSunPlay(); return; }
        sun.playing = true;
        e.currentTarget.textContent = 'Durdur'; e.currentTarget.setAttribute('aria-pressed', 'true');
        const slider = $('#lc-sun-time');
        if (sun.hour >= 20.9) sun.hour = 5;
        let last = performance.now();
        const step = t => {
            if (!sun.playing) return;
            const dt = Math.min(0.1, (t - last) / 1000); last = t;
            sun.hour = Math.min(21, sun.hour + dt * 1.5);   // saniyede 1,5 saat (05:00 → 21:00 yaklaşık 11 sn)
            slider.value = sun.hour;                        // kaydırıcı yalnızca gösterge
            drawSun();
            if (sun.hour >= 21) { stopSunPlay(); return; }
            sun.raf = requestAnimationFrame(step);
        };
        sun.raf = requestAnimationFrame(step);
    });
    $('#lc-sun-season').addEventListener('click', e => {
        const b = e.target.closest('[data-season]'); if (!b) return;
        sun.season = b.dataset.season;
        $$('[data-season]', e.currentTarget).forEach(x => x.classList.toggle('active', x === b));
        updateSunAnalysis(); drawSun();
    });
    $('#lc-sun-obst').addEventListener('input', e => { sun.obstFloors = +e.target.value; updateSunAnalysis(); drawSun(); });
    $('#lc-sun-time').addEventListener('input', e => { if (sun.playing) stopSunPlay(); sun.hour = +e.target.value; drawSun(); });

    // ---------------------------------------------------------- mobil bottom-sheet
    const sheetMQ = window.matchMedia('(max-width: 900px)');
    const panel = $('#lc-panel'), app = $('.lc-app');
    const SNAPS = [0.2, 0.45, 0.88];   // uygulama yüksekliğine oranla
    let snap = 1;

    // Panelin haritanın altını ne kadar kapattığı (masaüstünde 0).
    function sheetCover() { return sheetMQ.matches ? panel.getBoundingClientRect().height : 0; }

    function setSheet(px, animate = true) {
        panel.classList.toggle('dragging', !animate);
        panel.style.height = px + 'px';
        app.style.setProperty('--lc-sheet-px', px + 'px');
    }
    function snapTo(i) { snap = i; setSheet(Math.round(app.clientHeight * SNAPS[i])); }
    function applySheetMode() {
        if (sheetMQ.matches) snapTo(snap);
        else { panel.style.height = ''; app.style.removeProperty('--lc-sheet-px'); }
        invalidate();
    }

    const handle = $('#lc-sheet-handle');
    let drag = null;
    handle.addEventListener('pointerdown', e => {
        if (!sheetMQ.matches) return;
        drag = { y: e.clientY, h: panel.getBoundingClientRect().height, moved: false };
        handle.setPointerCapture(e.pointerId);
    });
    handle.addEventListener('pointermove', e => {
        if (!drag) return;
        const dy = drag.y - e.clientY;
        if (Math.abs(dy) > 4) drag.moved = true;
        const max = app.clientHeight * SNAPS[SNAPS.length - 1], min = app.clientHeight * SNAPS[0];
        setSheet(Math.max(min, Math.min(max, drag.h + dy)), false);
    });
    handle.addEventListener('pointerup', () => {
        if (!drag) return;
        if (!drag.moved) snapTo((snap + 1) % SNAPS.length);   // dokunma: bir sonraki seviye
        else {
            const ratio = panel.getBoundingClientRect().height / app.clientHeight;
            snapTo(SNAPS.reduce((best, v, i) => Math.abs(v - ratio) < Math.abs(SNAPS[best] - ratio) ? i : best, 0));
        }
        drag = null;
    });
    handle.addEventListener('keydown', e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); snapTo((snap + 1) % SNAPS.length); } });
    sheetMQ.addEventListener('change', applySheetMode);
    window.addEventListener('resize', debounce(() => sheetMQ.matches && snapTo(snap), 100));

    // ---------------------------------------------------------- başlat
    applySheetMode();
    syncFilterLabels();
    updateProfileLabel();
    drawTarget();
    search();
    if (!hasProfile || cfg.forceOnboarding) openOnboarding();
})();
