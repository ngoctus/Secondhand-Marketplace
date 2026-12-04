/**
 * Re:Market Recently Viewed Products (localStorage, max 8 items)
 */
(function () {
    'use strict';

    const STORAGE_KEY = 'rm_recently_viewed_v1';
    const MAX_ITEMS = 8;

    function loadItems() {
        try {
            const raw = localStorage.getItem(STORAGE_KEY);
            const parsed = JSON.parse(raw || '[]');
            return Array.isArray(parsed) ? parsed : [];
        } catch {
            return [];
        }
    }

    function saveItems(items) {
        try {
            localStorage.setItem(STORAGE_KEY, JSON.stringify(items.slice(0, MAX_ITEMS)));
        } catch { }
    }

    function escapeHtml(str) {
        return String(str || '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;');
    }

    // 1. Record current product if on Details page
    const recorder = document.getElementById('rmRecentlyViewedRecorder');
    if (recorder) {
        const id = parseInt(recorder.getAttribute('data-id') || '0', 10);
        if (id > 0) {
            const entry = {
                id,
                name: recorder.getAttribute('data-name') || '',
                priceText: recorder.getAttribute('data-price') || '',
                image: recorder.getAttribute('data-image') || '/uploads/products/placeholder.svg',
                category: recorder.getAttribute('data-category') || '',
                url: recorder.getAttribute('data-url') || ('/Products/Details/' + id),
                viewedAt: Date.now()
            };
            const list = loadItems().filter(x => x && x.id !== id);
            list.unshift(entry);
            saveItems(list);
        }
    }

    // 2. Render strip in any [data-rm-recently-viewed] container
    function renderContainers() {
        const containers = document.querySelectorAll('[data-rm-recently-viewed]');
        if (!containers.length) return;

        const all = loadItems();
        containers.forEach(section => {
            const excludeId = parseInt(section.getAttribute('data-exclude-id') || '0', 10);
            const visible = all.filter(x => x && x.id !== excludeId);
            if (visible.length === 0) {
                section.hidden = true;
                return;
            }

            const titleText = section.getAttribute('data-title') || 'Sản phẩm bạn vừa xem';
            const clearText = section.getAttribute('data-clear-label') || 'Xóa lịch sử';

            section.innerHTML = `
                <div class="rm-rv-card-wrap">
                    <div class="rm-rv-header">
                        <h2 class="rm-rv-title">
                            <i class="bi bi-clock-history text-primary"></i>
                            <span>${escapeHtml(titleText)}</span>
                            <span class="badge rounded-pill bg-light text-secondary border small">${visible.length}</span>
                        </h2>
                        <button type="button" class="btn btn-link btn-sm text-muted text-decoration-none p-0" data-rm-rv-clear>
                            <i class="bi bi-trash3 me-1"></i>${escapeHtml(clearText)}
                        </button>
                    </div>
                    <div class="rm-rv-grid">
                        ${visible.map(item => `
                            <a href="${escapeHtml(item.url)}" class="rm-rv-item">
                                <img src="${escapeHtml(item.image)}" alt="${escapeHtml(item.name)}" class="rm-rv-thumb" loading="lazy"
                                     onerror="this.src='/uploads/products/placeholder.svg';" />
                                <div class="rm-rv-body">
                                    <div class="rm-rv-cat">${escapeHtml(item.category)}</div>
                                    <div class="rm-rv-name">${escapeHtml(item.name)}</div>
                                    <div class="rm-rv-price">${escapeHtml(item.priceText)}</div>
                                </div>
                            </a>
                        `).join('')}
                    </div>
                </div>
            `;
            section.hidden = false;

            const clearBtn = section.querySelector('[data-rm-rv-clear]');
            if (clearBtn) {
                clearBtn.addEventListener('click', () => {
                    saveItems([]);
                    document.querySelectorAll('[data-rm-recently-viewed]').forEach(s => { s.hidden = true; s.innerHTML = ''; });
                });
            }
        });
    }

    renderContainers();
})();
