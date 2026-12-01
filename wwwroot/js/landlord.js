/* ============================================================
   Locus — Ev sahibi profili: ilan yönetimi
   "Yayından kaldır / Tekrar yayına al" ve "Sil" butonları Fetch API ile
   sunucuya JSON istek atar; sayfa yenilenmeden liste güncellenir.
   ============================================================ */
(function () {
    'use strict';

    const cfg = window.LOCUS_LANDLORD;
    const $ = (sel, root = document) => root.querySelector(sel);

    const lists = { active: $('#lc-active-listings'), past: $('#lc-past-listings') };

    function toast(msg, isError = false) {
        const t = document.createElement('div');
        t.className = 'lc-toast';
        if (isError) t.style.background = '#b91c1c';
        t.textContent = msg;
        document.body.appendChild(t);
        setTimeout(() => t.remove(), 3500);
    }

    async function post(url) {
        const res = await fetch(url, {
            method: 'POST',
            headers: { 'RequestVerificationToken': cfg.antiforgery, 'X-Requested-With': 'XMLHttpRequest', 'Accept': 'application/json' }
        });
        const data = await res.json().catch(() => ({}));
        if (!res.ok) throw new Error(data.error || 'İşlem tamamlanamadı. Lütfen tekrar deneyin.');
        return data;
    }

    // Sayaçları ve "ilan yok" mesajlarını listedeki satır sayısına göre güncelle.
    function refreshCounts() {
        for (const key of ['active', 'past']) {
            const n = lists[key].children.length;
            $(`[data-count="${key}"]`).textContent = n;
            $(`[data-empty="${key}"]`).hidden = n > 0;
        }
    }

    function setStatus(row, isActive) {
        row.classList.toggle('lc-listing-past', !isActive);
        const status = row.querySelector(':scope > .lc-listing-price, :scope > .lc-badge');
        const el = document.createElement('span');
        if (isActive) { el.className = 'lc-listing-price'; el.textContent = row.dataset.price; }
        else { el.className = 'lc-badge'; el.textContent = 'Yayında değil'; }
        status?.replaceWith(el);

        const btn = row.querySelector('[data-toggle-active]');
        btn.dataset.active = String(isActive);
        btn.textContent = isActive ? '⏸ Yayından kaldır' : '▶ Tekrar yayına al';

        (isActive ? lists.active : lists.past).prepend(row);
        refreshCounts();
    }

    document.addEventListener('click', async e => {
        const toggleBtn = e.target.closest('[data-toggle-active]');
        const deleteBtn = e.target.closest('[data-delete-listing]');
        if (!toggleBtn && !deleteBtn) return;

        const row = e.target.closest('[data-listing]');
        const btn = toggleBtn || deleteBtn;

        if (toggleBtn) {
            const makeActive = toggleBtn.dataset.active !== 'true';
            btn.disabled = true;
            try {
                await post(`${cfg.setActiveUrl}?id=${row.dataset.listing}&active=${makeActive}`);
                setStatus(row, makeActive);
                toast(makeActive ? 'İlan tekrar yayında.' : 'İlan yayından kaldırıldı');
            } catch (err) {
                toast(err.message, true);
            } finally {
                btn.disabled = false;
            }
            return;
        }

        const title = row.querySelector('b')?.textContent ?? 'Bu ilan';
        if (!confirm(`"${title}" kalıcı olarak silinsin mi? Bu işlem geri alınamaz.`)) return;
        btn.disabled = true;
        try {
            await post(`${cfg.deleteUrl}?id=${row.dataset.listing}`);
            row.classList.add('lc-removing');
            setTimeout(() => { row.remove(); refreshCounts(); }, 250);
            toast('İlan silindi');
        } catch (err) {
            toast(err.message, true);
            btn.disabled = false;
        }
    });
})();
