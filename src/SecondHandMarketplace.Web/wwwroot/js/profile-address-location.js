(function () {
    'use strict';

    function normalize(value) {
        return (value || '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/gi, 'd').toLocaleLowerCase('vi').replace(/^(tinh|thanh pho|quan|huyen|thi xa|phuong|xa)\s+/, '').trim();
    }

    function findOptionByName(select, names) {
        if (!select) return null;
        var candidates = names.map(normalize).filter(Boolean);
        return Array.from(select.options).find(function (option) {
            if (!option.value) return false;
            var text = normalize(option.textContent);
            return candidates.some(function (candidate) { return text === candidate || text.indexOf(candidate) >= 0 || candidate.indexOf(text) >= 0; });
        }) || null;
    }

    function waitForOptions(select, timeoutMs) {
        var started = Date.now();
        return new Promise(function (resolve) {
            (function check() {
                if (!select.disabled && select.options.length > 1) return resolve(true);
                if (Date.now() - started >= timeoutMs) return resolve(false);
                window.setTimeout(check, 100);
            })();
        });
    }

    function firstResult(data) {
        if (data.hit) return data.hit;
        if (data.result) return data.result;
        if (data.results && data.results.length) return data.results[0];
        if (data.hits && data.hits.length) return data.hits[0];
        return data;
    }

    async function fillAddress(button, position) {
        var province = button.dataset.locationProvince ? document.getElementById(button.dataset.locationProvince) : null;
        var ward = button.dataset.locationWard ? document.getElementById(button.dataset.locationWard) : null;
        var detail = button.dataset.locationDetail ? document.getElementById(button.dataset.locationDetail) : null;
        var url = button.dataset.locationReverseUrl || '/api/maps/reverse';
        var params = new URLSearchParams({ lat: position.coords.latitude, lng: position.coords.longitude });
        var response = await fetch(url + '?' + params.toString(), { headers: { Accept: 'application/json' } });
        var data = await response.json();
        if (!response.ok) throw new Error(data.error || 'Không tra được địa chỉ từ OSRMRoute.');
        var result = firstResult(data);
        if (!result || result.code === 'NoNearbyAddress') throw new Error('OSRMRoute không tìm thấy địa chỉ gần vị trí này.');

        var address = result.address || {};
        var label = result.display_name || result.label || result.name || [result.road, result.district, result.city, result.state, result.country].filter(Boolean).join(', ');
        if (detail && label) detail.value = label;

        var provinceNames = [result.state, result.province, address.state, address.province, result.city];
        var wardNames = [result.district, result.county, result.ward, result.suburb, address.district, address.county, address.city, address.suburb, result.city];
        var provinceOption = findOptionByName(province, provinceNames);
        if (provinceOption && province && ward) {
            if (typeof window.rmChonKhuVuc === 'function') window.rmChonKhuVuc(provinceOption.value, '');
            else {
                province.value = provinceOption.value;
                province.dispatchEvent(new Event('change', { bubbles: true }));
            }
            var loaded = await waitForOptions(ward, 6000);
            if (loaded) {
                var wardOption = findOptionByName(ward, wardNames);
                if (wardOption) ward.value = wardOption.value;
            }
        }

        if (provinceOption && ward && ward.value) return 'Đã điền địa chỉ gần đúng. Hãy kiểm tra phường/xã và địa chỉ trước khi lưu.';
        if (provinceOption) return 'Đã điền địa chỉ và tỉnh/thành. Hãy chọn phường/xã, kiểm tra lại rồi lưu.';
        return 'Đã điền địa chỉ gần đúng. Hãy kiểm tra và chọn tỉnh/thành, phường/xã trước khi lưu.';
    }

    function initLocationButtons() {
        document.querySelectorAll('[data-profile-locate]').forEach(function (button) {
            button.addEventListener('click', function () {
                var status = button.parentElement.querySelector('[data-profile-location-status]');
                if (!navigator.geolocation) {
                    if (status) status.textContent = 'Trình duyệt này không hỗ trợ lấy vị trí.';
                    return;
                }
                button.disabled = true;
                if (status) status.textContent = 'Đang xác định vị trí hiện tại…';
                navigator.geolocation.getCurrentPosition(async function (position) {
                    try {
                        var message = await fillAddress(button, position);
                        if (status) status.textContent = message;
                    } catch (error) {
                        if (status) status.textContent = error.message || 'Không thể tra cứu địa chỉ hiện tại.';
                    } finally {
                        button.disabled = false;
                    }
                }, function (error) {
                    button.disabled = false;
                    if (status) status.textContent = error.code === 1
                        ? 'Bạn chưa cấp quyền định vị. Hãy cho phép trình duyệt truy cập vị trí.'
                        : 'Không lấy được vị trí. Hãy kiểm tra quyền định vị và thử lại.';
                }, { enableHighAccuracy: false, timeout: 12000, maximumAge: 60000 });
            });
        });
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initLocationButtons);
    else initLocationButtons();
})();
