document.addEventListener('DOMContentLoaded', () => {
    const loaiGiamSelect = document.querySelector('[data-km-loai-giam]');
    const giamToiDaGroup = document.querySelector('[data-km-giam-toi-da-wrap]');

    if (loaiGiamSelect && giamToiDaGroup) {
        const syncDiscountType = () => {
            const isPercent = loaiGiamSelect.value === 'PERCENT';
            giamToiDaGroup.style.display = isPercent ? '' : 'none';
        };
        loaiGiamSelect.addEventListener('change', syncDiscountType);
        syncDiscountType();
    }

    const scopeSelect = document.querySelector('[data-hh-pham-vi]');
    const categoryWrap = document.querySelector('[data-hh-danh-muc-wrap]');
    const shopWrap = document.querySelector('[data-hh-cua-hang-wrap]');

    if (scopeSelect && categoryWrap && shopWrap) {
        const syncCommissionScope = () => {
            const scope = scopeSelect.value;
            categoryWrap.style.display = scope === 'CATEGORY' ? '' : 'none';
            shopWrap.style.display = scope === 'SHOP' ? '' : 'none';
        };
        scopeSelect.addEventListener('change', syncCommissionScope);
        syncCommissionScope();
    }
});
