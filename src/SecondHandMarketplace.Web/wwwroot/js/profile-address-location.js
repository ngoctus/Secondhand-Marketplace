(function () {
    'use strict';

    function normalize(value) {
        return (value || '')
            .normalize('NFD')
            .replace(/[\u0300-\u036f]/g, '')
            .replace(/đ/gi, 'd')
            .toLocaleLowerCase('vi')
            .replace(/\b(tinh|thanh pho|tp\.?|quan|huyen|thi xa|thi tran|phuong|xa|city|province|district|ward|commune)\b/g, ' ')
            .replace(/[.,\-_/]+/g, ' ')
            .replace(/\s+/g, ' ')
            .trim();
    }

    function findOptionByName(select, names) {
        if (!select) return null;
        var candidates = names.map(normalize).filter(Boolean);
        if (!candidates.length) return null;

        var options = Array.from(select.options).filter(function (o) { return !!o.value; });
        // Ưu tiên khớp chính xác trước, sau đó mới khớp chuỗi con
        for (var i = 0; i < candidates.length; i++) {
            var exact = options.find(function (o) { return normalize(o.textContent) === candidates[i]; });
            if (exact) return exact;
        }
        for (var j = 0; j < candidates.length; j++) {
            var c = candidates[j];
            if (c.length < 2) continue;
            var partial = options.find(function (o) {
                var t = normalize(o.textContent);
                return t && (t.indexOf(c) >= 0 || c.indexOf(t) >= 0);
            });
            if (partial) return partial;
        }
        return null;
    }

    function waitForOptions(select, timeoutMs) {
        var started = Date.now();
        return new Promise(function (resolve) {
            (function check() {
                if (!select.disabled && select.options.length > 1) return resolve(true);
                if (Date.now() - started >= timeoutMs) return resolve(false);
                window.setTimeout(check, 80);
            })();
        });
    }

    function firstResult(data) {
        if (!data) return null;
        if (data.hit) return data.hit;
        if (data.result) return data.result;
        if (data.results && data.results.length) return data.results[0];
        if (data.hits && data.hits.length) return data.hits[0];
        return data;
    }

    async function applyProvinceAndWard(province, ward, provinceVal, wardVal, wardCandidateNames) {
        if (!province || !provinceVal) return { provinceMatched: false, wardMatched: false };

        var pVal = String(provinceVal);
        var wVal = wardVal ? String(wardVal) : '';

        if (province.value !== pVal) {
            if (typeof window.rmChonKhuVuc === 'function') {
                window.rmChonKhuVuc(pVal, wVal);
            } else {
                province.value = pVal;
                province.dispatchEvent(new Event('change', { bubbles: true }));
            }
        } else if (wVal && typeof window.rmChonKhuVuc === 'function') {
            window.rmChonKhuVuc(pVal, wVal);
        }

        if (!ward) return { provinceMatched: true, wardMatched: false };

        var loaded = await waitForOptions(ward, 6000);
        if (!loaded) return { provinceMatched: true, wardMatched: false };

        if (wVal && Array.from(ward.options).some(function (o) { return o.value === wVal; })) {
            if (ward.value !== wVal) {
                ward.value = wVal;
                ward.dispatchEvent(new Event('change', { bubbles: true }));
            }
            return { provinceMatched: true, wardMatched: true };
        }

        if (wardCandidateNames && wardCandidateNames.length) {
            var wardOption = findOptionByName(ward, wardCandidateNames);
            if (wardOption) {
                ward.value = wardOption.value;
                ward.dispatchEvent(new Event('change', { bubbles: true }));
                return { provinceMatched: true, wardMatched: true };
            }
        }

        return { provinceMatched: true, wardMatched: !!ward.value };
    }

    async function tryKhuVucReverse(lat, lng) {
        try {
            var resp = await fetch('/KhuVuc/ReverseGeocode?lat=' + encodeURIComponent(lat) + '&lng=' + encodeURIComponent(lng), {
                headers: { Accept: 'application/json' }
            });
            if (!resp.ok) return null;
            var data = await resp.json();
            return (data && data.ok) ? data : null;
        } catch {
            return null;
        }
    }

    async function tryOsrmReverse(url, lat, lng) {
        try {
            var params = new URLSearchParams({ lat: lat, lng: lng });
            var response = await fetch(url + '?' + params.toString(), { headers: { Accept: 'application/json' } });
            if (!response.ok) return null;
            var data = await response.json();
            var result = firstResult(data);
            if (!result || result.code === 'NoNearbyAddress') return null;
            return result;
        } catch {
            return null;
        }
    }

    async function fillAddress(button, position) {
        var province = button.dataset.locationProvince ? document.getElementById(button.dataset.locationProvince) : null;
        var ward = button.dataset.locationWard ? document.getElementById(button.dataset.locationWard) : null;
        var detail = button.dataset.locationDetail ? document.getElementById(button.dataset.locationDetail) : null;
        var reverseUrl = button.dataset.locationReverseUrl || '/api/maps/reverse';
        var lat = position.coords.latitude;
        var lng = position.coords.longitude;

        // 1. Gọi /KhuVuc/ReverseGeocode trước (khớp trực tiếp mã Tỉnh/Thành & Phường/Xã từ DB)
        var kvData = await tryKhuVucReverse(lat, lng);
        var osrmResult = null;
        if (!kvData || !kvData.maTinh || !kvData.maXa) {
            osrmResult = await tryOsrmReverse(reverseUrl, lat, lng);
        }

        if (!kvData && !osrmResult) {
            throw new Error('Không tra cứu được địa chỉ từ tọa độ hiện tại. Vui lòng thử lại.');
        }

        // 2. Điền địa chỉ chi tiết (ưu tiên đường/số nhà ngắn gọn từ KhuVuc, fallback sang OSRM)
        var address = (osrmResult && osrmResult.address) || {};
        var osrmLabel = osrmResult
            ? (osrmResult.display_name || osrmResult.label || osrmResult.name || [osrmResult.road, osrmResult.district, osrmResult.city, osrmResult.state].filter(Boolean).join(', '))
            : '';
        var detailText = (kvData && (kvData.street || kvData.displayName)) || osrmLabel;
        if (detail && detailText) {
            detail.value = detailText;
            detail.dispatchEvent(new Event('input', { bubbles: true }));
            detail.dispatchEvent(new Event('change', { bubbles: true }));
        }

        // 3. Gom tất cả ứng viên tên Tỉnh/Thành & Phường/Xã (kể cả tách theo dấu phẩy từ displayName)
        var fullText = (kvData && kvData.displayName) || osrmLabel || '';
        var commaParts = fullText.split(',').map(function (p) { return p.trim(); }).filter(Boolean);

        var provinceNames = [
            kvData && kvData.tenTinh,
            osrmResult && osrmResult.state,
            osrmResult && osrmResult.province,
            address.state,
            address.province,
            osrmResult && osrmResult.city
        ].concat(commaParts.slice().reverse()).filter(Boolean);

        var wardNames = [
            kvData && kvData.tenXa,
            osrmResult && osrmResult.ward,
            osrmResult && osrmResult.suburb,
            address.ward,
            address.suburb,
            address.quarter,
            address.neighbourhood,
            address.village,
            address.town,
            osrmResult && osrmResult.district,
            osrmResult && osrmResult.county,
            address.district,
            address.county
        ].concat(commaParts).filter(Boolean);

        var provinceVal = (kvData && kvData.maTinh) ? String(kvData.maTinh) : '';
        if (!provinceVal && province) {
            var pOpt = findOptionByName(province, provinceNames);
            if (pOpt) provinceVal = pOpt.value;
        }
        var wardVal = (kvData && kvData.maXa) ? String(kvData.maXa) : '';

        var applied = await applyProvinceAndWard(province, ward, provinceVal, wardVal, wardNames);

        if (applied.provinceMatched && applied.wardMatched) {
            return 'Đã tự động cập nhật địa chỉ, Tỉnh/TP và Phường/Xã theo vị trí hiện tại.';
        }
        if (applied.provinceMatched) {
            return 'Đã tự động cập nhật địa chỉ và Tỉnh/TP. Bạn kiểm tra/chọn lại Phường/Xã nếu cần.';
        }
        return 'Đã điền địa chỉ gần đúng. Hãy chọn Tỉnh/TP và Phường/Xã rồi kiểm tra lại.';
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
                }, { enableHighAccuracy: true, timeout: 12000, maximumAge: 60000 });
            });
        });
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initLocationButtons);
    else initLocationButtons();
})();
