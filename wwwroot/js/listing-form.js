/* ============================================================
   Locus — İlan ver / düzenle formu
   · Harita: tıkla / sürükle / adres ara → adres, ilçe ve mahalle otomatik
   · Fotoğraflar: çoklu seçim, sürükle-bırak, tarayıcıda sıkıştırma (≤1600 px JPEG),
     oda etiketi (Salon, Yatak Odası, Banyo, Tuvalet …), açıklama, kapak, sıralama, silme
   Form normal (çok parçalı) POST ile gönderilir; sunucu doğrulaması aynen çalışır.
   ============================================================ */
(function () {
    'use strict';

    const cfg = window.LOCUS_LISTING;
    const $ = (s, r = document) => r.querySelector(s);
    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const fold = s => String(s ?? '').toLocaleLowerCase('tr-TR')
        .replace(/ı/g, 'i').replace(/ş/g, 's').replace(/ğ/g, 'g').replace(/ü/g, 'u').replace(/ö/g, 'o').replace(/ç/g, 'c').trim();

    // ---------------------------------------------------------- harita
    const lat = $('#Latitude'), lng = $('#Longitude'), address = $('#Address');
    const district = $('#District'), neighborhood = $('#Neighborhood');
    const start = lat.value && +lat.value ? [+lat.value, +lng.value] : [41.0422, 29.0083];
    const map = L.map('lc-pick-map').setView(start, lat.value && +lat.value ? 16 : 11);
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
        className: 'lc-tiles', maxZoom: 19,
        attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>'
    }).addTo(map);
    new ResizeObserver(() => map.invalidateSize()).observe($('#lc-pick-map'));

    // Adres önceden doluysa (düzenleme / hatalı gönderim) haritadan otomatik doldurma yapılmaz.
    let marker = null, userTyped = !!address.value;
    address.addEventListener('input', () => userTyped = !!address.value);

    function matchDistrict(...values) {
        for (const v of values) {
            const f = fold(v);
            if (!f) continue;
            const d = cfg.districts.find(x => fold(x) === f || f.startsWith(fold(x) + ' ') || f.endsWith(' ' + fold(x)));
            if (d) return d;
            if (f === 'eyup') return 'Eyüpsultan';
        }
        return null;
    }

    async function setPoint(ll, opts = {}) {
        lat.value = ll.lat.toFixed(6); lng.value = ll.lng.toFixed(6);
        $('#lc-coords').textContent = `Seçilen konum: ${lat.value}, ${lng.value}`;
        if (!marker) {
            marker = L.marker(ll, { draggable: true }).addTo(map);
            marker.on('dragend', () => setPoint(marker.getLatLng()));
        } else marker.setLatLng(ll);
        if (opts.fly) map.flyTo(ll, 17, { duration: 0.6 });
        if (opts.district && !district.value) district.value = opts.district;
        if (opts.skipReverse) return;
        try {
            const res = await fetch(`https://nominatim.openstreetmap.org/reverse?format=jsonv2&accept-language=tr&addressdetails=1&lat=${ll.lat}&lon=${ll.lng}`);
            const data = await res.json();
            const a = data.address || {};
            const d = matchDistrict(a.town, a.city_district, a.county, a.municipality, a.district, a.suburb);
            if (d) district.value = d;
            const mah = a.suburb || a.quarter || a.neighbourhood || a.village;
            if (mah && !neighborhood.value) neighborhood.value = mah.replace(/ Mahallesi$/i, '');
            if (data.display_name && !userTyped) address.value = data.display_name.split(',').slice(0, 4).join(',');
            district.dispatchEvent(new Event('change'));
        } catch { /* adres elle girilebilir */ }
    }

    map.on('click', e => setPoint(e.latlng));
    if (lat.value && +lat.value) setPoint(L.latLng(start[0], start[1]), { skipReverse: true });

    window.LocusGeo?.attach($('#lc-addr-search'), {
        onSelect(p) { setPoint(L.latLng(p.lat, p.lng), { fly: true, district: p.district }); }
    });

    // Net m²'ye göre fatura önizlemesi (sunucudaki LocusScoring.EstimateUtilities ile aynı kural)
    const m2 = $('#NetSquareMeters');
    const util = v => v <= 0 ? 1500 : v <= 40 ? 1000 : v <= 70 ? 1500 : v <= 100 ? 1900 : 2400;
    const updateUtil = () => $('#lc-util-preview').textContent = new Intl.NumberFormat('tr-TR').format(util(+m2.value || 0)) + ' ₺';
    m2.addEventListener('input', updateUtil); updateUtil();

    // Site adı yalnızca "Site içerisinde" işaretliyse görünür
    const inComplex = $('#IsInComplex'), complexField = $('#lc-complex-field');
    const syncComplex = () => complexField.hidden = !inComplex.checked;
    inComplex.addEventListener('change', syncComplex); syncComplex();

    // ---------------------------------------------------------- fotoğraflar
    const grid = $('#lc-photo-grid'), picker = $('#lc-photo-picker'), drop = $('#lc-photo-drop');
    const deleted = new Set(cfg.deleted || []);
    const existing = (cfg.existing || []).map(p => ({ kind: 'e', id: p.id, url: p.url, room: p.room, caption: p.caption || '' }));
    const added = [];   // { kind:'n', file, url, room, caption }
    let cover = null;
    {
        const ec = (cfg.existing || []).find(p => p.isCover);
        if (ec) cover = existing.find(x => x.id === ec.id) || null;
    }

    const visible = () => [...existing.filter(x => !deleted.has(x.id)), ...added];
    const total = () => visible().length;

    function roomOptions(selected) {
        return cfg.roomTypes.map(r => `<option ${r === selected ? 'selected' : ''}>${esc(r)}</option>`).join('');
    }

    function render() {
        const items = visible();
        if (!cover || !items.includes(cover)) cover = items[0] || null;
        $('#lc-photo-count').textContent = items.length ? `${items.length} / ${cfg.maxPhotos}` : '';
        grid.innerHTML = items.map((p, i) => `
            <figure class="lc-photo-tile ${p === cover ? 'cover' : ''}" data-i="${i}">
                <img src="${esc(p.url)}" alt="" loading="lazy" />
                ${p === cover ? '<span class="lc-photo-badge">Kapak</span>' : ''}
                <div class="lc-photo-tools">
                    <button type="button" data-act="cover" title="Kapak fotoğrafı yap">⭐</button>
                    <button type="button" data-act="left" title="Sola taşı" ${i === 0 ? 'disabled' : ''}>◀</button>
                    <button type="button" data-act="right" title="Sağa taşı" ${i === items.length - 1 ? 'disabled' : ''}>▶</button>
                    <button type="button" data-act="remove" title="Kaldır" class="danger">✕</button>
                </div>
                <figcaption>
                    <select data-field="room" aria-label="Oda">${roomOptions(p.room)}</select>
                    <input data-field="caption" maxlength="100" placeholder="Açıklama (isteğe bağlı)" value="${esc(p.caption)}" />
                </figcaption>
            </figure>`).join('');

        // Oda özeti: "Salon 2 · Yatak Odası 1 · Tuvalet (WC) 1"
        const counts = {};
        items.forEach(p => counts[p.room] = (counts[p.room] || 0) + 1);
        $('#lc-photo-summary').innerHTML = Object.entries(counts).map(([r, n]) => `<span class="lc-badge">${esc(r)} · ${n}</span>`).join('');
        drop.classList.toggle('full', items.length >= cfg.maxPhotos);
    }

    function itemAt(i) { return visible()[i]; }

    grid.addEventListener('change', e => {
        const tile = e.target.closest('[data-i]'); if (!tile) return;
        const p = itemAt(+tile.dataset.i);
        if (e.target.dataset.field === 'room') p.room = e.target.value;
        if (e.target.dataset.field === 'caption') p.caption = e.target.value;
        if (e.target.dataset.field === 'room') render();
    });
    grid.addEventListener('input', e => {
        if (e.target.dataset.field !== 'caption') return;
        const p = itemAt(+e.target.closest('[data-i]').dataset.i);
        p.caption = e.target.value;
    });
    grid.addEventListener('click', e => {
        const btn = e.target.closest('[data-act]'); if (!btn) return;
        const p = itemAt(+btn.closest('[data-i]').dataset.i);
        const act = btn.dataset.act;
        if (act === 'cover') cover = p;
        if (act === 'remove') {
            if (p.kind === 'e') deleted.add(p.id);
            else { added.splice(added.indexOf(p), 1); URL.revokeObjectURL(p.url); }
        }
        if (act === 'left' || act === 'right') {
            // Sıralama kendi grubunda (mevcutlar önce, yeniler sonra kaydedilir)
            const list = p.kind === 'e' ? existing : added;
            const idx = list.indexOf(p), to = idx + (act === 'left' ? -1 : 1);
            if (to >= 0 && to < list.length) { list.splice(idx, 1); list.splice(to, 0, p); }
        }
        render();
    });

    async function compress(file) {
        // Küçük JPEG'leri olduğu gibi bırak
        if (file.type === 'image/jpeg' && file.size < 500 * 1024) return file;
        try {
            const bmp = await createImageBitmap(file, { imageOrientation: 'from-image' });
            const scale = Math.min(1, 1600 / Math.max(bmp.width, bmp.height));
            const canvas = document.createElement('canvas');
            canvas.width = Math.round(bmp.width * scale); canvas.height = Math.round(bmp.height * scale);
            canvas.getContext('2d').drawImage(bmp, 0, 0, canvas.width, canvas.height);
            const blob = await new Promise(r => canvas.toBlob(r, 'image/jpeg', 0.82));
            if (!blob) return file;
            return new File([blob], file.name.replace(/\.[^.]+$/, '') + '.jpg', { type: 'image/jpeg' });
        } catch { return file; }
    }

    async function addFiles(files) {
        const list = [...files].filter(f => /^image\/(jpeg|png|webp)$/.test(f.type));
        const room = () => total() === 0 ? 'Salon' : 'Diğer';
        for (const f of list) {
            if (total() >= cfg.maxPhotos) { alert(`En fazla ${cfg.maxPhotos} fotoğraf eklenebilir.`); break; }
            const file = await compress(f);
            added.push({ kind: 'n', file, url: URL.createObjectURL(file), room: room(), caption: '' });
            render();
        }
    }

    picker.addEventListener('change', () => { addFiles(picker.files); picker.value = ''; });
    ['dragenter', 'dragover'].forEach(ev => drop.addEventListener(ev, e => { e.preventDefault(); drop.classList.add('over'); }));
    ['dragleave', 'drop'].forEach(ev => drop.addEventListener(ev, e => { e.preventDefault(); drop.classList.remove('over'); }));
    drop.addEventListener('drop', e => addFiles(e.dataTransfer.files));

    // Gönderimden hemen önce: dosyalar gizli file input'a, etiketler gizli alanlara yazılır (sıra korunur).
    $('#lc-listing-form').addEventListener('submit', e => {
        // Doğrulama geçtiyse (gönderim iptal edilmediyse) düğmeyi kilitle: çift tıklamada ilan iki kez oluşmasın.
        setTimeout(() => {
            if (e.defaultPrevented) return;
            e.target.querySelectorAll('[type=submit]').forEach(b => { b.disabled = true; b.textContent = 'Kaydediliyor…'; });
        }, 0);
        const fields = $('#lc-photo-fields');
        fields.innerHTML = '';
        const hidden = (name, value) => {
            const el = document.createElement('input');
            el.type = 'hidden'; el.name = name; el.value = value ?? '';
            fields.appendChild(el);
        };
        existing.filter(x => !deleted.has(x.id)).forEach(x => {
            hidden('ExistingPhotoIds', x.id); hidden('ExistingPhotoRooms', x.room); hidden('ExistingPhotoCaptions', x.caption);
        });
        deleted.forEach(id => hidden('DeletePhotoIds', id));
        added.forEach(x => { hidden('NewPhotoRooms', x.room); hidden('NewPhotoCaptions', x.caption); });
        if (cover) hidden('CoverKey', cover.kind === 'e' ? `e:${cover.id}` : `n:${added.indexOf(cover)}`);

        try {
            const dt = new DataTransfer();
            added.forEach(x => dt.items.add(x.file));
            $('#lc-photo-files').files = dt.files;
        } catch { /* çok eski tarayıcı: fotoğrafsız kaydedilir */ }
    });

    render();
})();
