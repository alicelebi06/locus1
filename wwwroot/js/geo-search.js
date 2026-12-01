/* ============================================================
   Locus — Yer arama (yazarken öneri)
   Kullanım: LocusGeo.attach(inputEl, { onSelect(place) { ... } })
   place = { name, detail, lat, lng, kind, district }
   Sunucudaki /Geo/Search uç noktasını kullanır (Photon / OpenStreetMap, ücretsiz).
   ============================================================ */
(function () {
    'use strict';

    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const url = (window.LOCUS_GEO_URL || '/Geo/Search');

    function attach(input, opts = {}) {
        if (!input || input.dataset.geoAttached) return;
        input.dataset.geoAttached = '1';
        input.setAttribute('autocomplete', 'off');
        input.setAttribute('role', 'combobox');
        input.setAttribute('aria-autocomplete', 'list');

        const box = document.createElement('div');
        box.className = 'lc-geo-pop';
        box.setAttribute('role', 'listbox');
        box.hidden = true;
        (input.parentElement || document.body).classList.add('lc-geo-host');
        input.insertAdjacentElement('afterend', box);

        let items = [], active = -1, timer = null, ctl = null, lastQ = '';

        function render(state) {
            if (state === 'loading') { box.innerHTML = '<div class="lc-geo-msg">Aranıyor…</div>'; box.hidden = false; return; }
            if (state === 'error') { box.innerHTML = '<div class="lc-geo-msg">Yer arama şu an çalışmıyor.</div>'; box.hidden = false; return; }
            if (!items.length) { box.innerHTML = '<div class="lc-geo-msg">Sonuç yok. Farklı yazmayı dene (ör. "Kadıköy iskele").</div>'; box.hidden = false; return; }
            box.innerHTML = items.map((p, i) => `
                <div class="lc-geo-item ${i === active ? 'on' : ''}" role="option" data-i="${i}" aria-selected="${i === active}">
                    <span class="lc-geo-kind">${esc(p.kind)}</span>
                    <span><b>${esc(p.name)}</b>${p.detail ? `<small>${esc(p.detail)}</small>` : ''}</span>
                </div>`).join('');
            box.hidden = false;
        }

        async function query(q) {
            ctl?.abort();
            ctl = new AbortController();
            render('loading');
            try {
                const res = await fetch(`${url}?q=${encodeURIComponent(q)}`, { signal: ctl.signal, headers: { 'X-Requested-With': 'XMLHttpRequest' } });
                const data = await res.json().catch(() => ({}));
                if (!res.ok) { render('error'); return; }
                items = data.places || []; active = items.length ? 0 : -1;
                render();
            } catch (e) { if (e.name !== 'AbortError') render('error'); }
        }

        function choose(i) {
            const p = items[i]; if (!p) return;
            box.hidden = true;
            input.value = p.name;
            lastQ = p.name;
            opts.onSelect?.(p);
        }

        input.addEventListener('input', () => {
            const q = input.value.trim();
            clearTimeout(timer);
            if (q.length < 3 || q === lastQ) { box.hidden = true; return; }
            timer = setTimeout(() => query(q), 350);   // servisi yormamak için bekle
        });
        input.addEventListener('keydown', e => {
            if (box.hidden || !items.length) { if (e.key === 'Enter' && opts.preventSubmit !== false) e.preventDefault(); return; }
            if (e.key === 'ArrowDown') { e.preventDefault(); active = (active + 1) % items.length; render(); }
            else if (e.key === 'ArrowUp') { e.preventDefault(); active = (active - 1 + items.length) % items.length; render(); }
            else if (e.key === 'Enter') { e.preventDefault(); choose(active < 0 ? 0 : active); }
            else if (e.key === 'Escape') { box.hidden = true; }
        });
        box.addEventListener('mousedown', e => {
            const it = e.target.closest('[data-i]');
            if (it) { e.preventDefault(); choose(+it.dataset.i); }
        });
        input.addEventListener('blur', () => setTimeout(() => box.hidden = true, 150));
    }

    window.LocusGeo = { attach };
})();
