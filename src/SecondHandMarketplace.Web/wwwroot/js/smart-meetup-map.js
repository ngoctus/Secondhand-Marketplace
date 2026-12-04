(function () {
    'use strict';

    var maps = [];
    var nearbyCache = new Map();

    function haversineKm(a, b) {
        var rad = function (v) { return v * Math.PI / 180; };
        var dLat = rad(b.lat - a.lat);
        var dLng = rad(b.lng - a.lng);
        var h = Math.sin(dLat / 2) ** 2 + Math.cos(rad(a.lat)) * Math.cos(rad(b.lat)) * Math.sin(dLng / 2) ** 2;
        return 6371 * 2 * Math.atan2(Math.sqrt(h), Math.sqrt(1 - h));
    }

    function normalizePlace(place, origin, index) {
        var point = place.point || place.location || {};
        var lat = Number(point.lat);
        var lng = Number(point.lng !== undefined ? point.lng : point.lon);
        if (!Number.isFinite(lat) || !Number.isFinite(lng)) return null;
        var type = (place.type || place.category || '').toString().toLocaleLowerCase('vi').replaceAll('_', ' ');
        var safeTypes = ['cafe', 'restaurant', 'library', 'university', 'police', 'cinema', 'marketplace', 'post office', 'bank', 'shopping mall', 'community centre'];
        if (!safeTypes.some(function (safe) { return type.includes(safe); })) return null;
        var distance = Number(place.distance_m !== undefined ? place.distance_m : place.distance_meters);
        if (!Number.isFinite(distance)) distance = haversineKm(origin, { lat: lat, lng: lng }) * 1000;
        return {
            key: String(place.id || place.osm_id || (place.name || 'place') + ':' + lat + ':' + lng + ':' + index),
            lat: lat,
            lng: lng,
            name: place.name || 'Địa điểm công cộng',
            address: place.address || place.label || [place.city, place.state].filter(Boolean).join(', '),
            type: type || 'public place',
            distanceKm: distance / 1000
        };
    }

    async function findNearbyPlaces(origin, endpoint) {
        var cacheKey = origin.lat.toFixed(3) + ':' + origin.lng.toFixed(3);
        var cached = nearbyCache.get(cacheKey);
        if (cached && cached.expires > Date.now()) return cached.places;

        var controller = new AbortController();
        var timeout = window.setTimeout(function () { controller.abort(); }, 20000);
        try {
            var params = new URLSearchParams({ lat: origin.lat, lng: origin.lng });
            var response = await fetch((endpoint || '/api/maps/nearby') + '?' + params.toString(), {
                headers: { Accept: 'application/json' },
                signal: controller.signal
            });
            var data = await response.json();
            if (!response.ok) throw new Error(data.error || 'OSRMRoute không tìm được địa điểm gần bạn.');
            var places = (data.places || []).map(function (place, index) { return normalizePlace(place, origin, index); })
                .filter(function (place) { return place && place.distanceKm <= 2.5; })
                .sort(function (a, b) { return a.distanceKm - b.distanceKm; })
                .slice(0, 5);
            nearbyCache.set(cacheKey, { places: places, expires: Date.now() + 120000 });
            return places;
        } catch (error) {
            if (error.name === 'AbortError') throw new Error('Tìm địa điểm mất quá nhiều thời gian. Hãy thử lại sau.');
            throw error;
        } finally {
            window.clearTimeout(timeout);
        }
    }

    function markerNode(className) {
        var node = document.createElement('span');
        node.className = className;
        return node;
    }

    function initMap(element) {
        if (element.dataset.mapReady === 'true') return;
        element.dataset.mapReady = 'true';
        var maplibregl = window.maplibregl;
        if (!maplibregl) {
            element.textContent = 'Không tải được thư viện bản đồ. Hãy làm mới trang.';
            return;
        }

        var form = element.closest('form');
        var latInput = element.dataset.mapLatInput
            ? (form ? form.querySelector('[name="' + element.dataset.mapLatInput + '"]') : document.getElementById(element.dataset.mapLatInput))
            : null;
        var lngInput = element.dataset.mapLonInput
            ? (form ? form.querySelector('[name="' + element.dataset.mapLonInput + '"]') : document.getElementById(element.dataset.mapLonInput))
            : null;
        var placeInput = element.dataset.mapLocationInput ? document.getElementById(element.dataset.mapLocationInput) : null;
        var shell = element.closest('.rm-meetup-map-shell') || element.parentElement;
        var label = shell.querySelector('[data-map-coordinates]');
        var resultsBox = shell.querySelector('[data-map-results]');
        var hasInitial = element.dataset.initialLat !== '' && element.dataset.initialLon !== '';
        var center = hasInitial
            ? [Number(element.dataset.initialLon), Number(element.dataset.initialLat)]
            : [106.7009, 10.7769];
        var map = new maplibregl.Map({
            container: element,
            style: element.dataset.mapStyleUrl || 'https://osrmroute.com/api/basemaps/light',
            center: center,
            zoom: hasInitial ? 16 : 12,
            attributionControl: true,
            cooperativeGestures: true
        });
        element._meetupMap = map;

        var selectedMarker = null;
        var userMarker = null;
        var placeMarkers = [];

        function setPoint(lat, lng, moveMap, placeName) {
            if (!Number.isFinite(lat) || !Number.isFinite(lng) || lat < -90 || lat > 90 || lng < -180 || lng > 180) return;
            var point = [lng, lat];
            if (!selectedMarker) selectedMarker = new maplibregl.Marker({ color: '#168450' }).setLngLat(point).addTo(map);
            else selectedMarker.setLngLat(point);
            if (moveMap) map.flyTo({ center: point, zoom: 16 });
            if (latInput) latInput.value = lat.toFixed(7);
            if (lngInput) lngInput.value = lng.toFixed(7);
            if (placeName && placeInput) {
                placeInput.value = placeName;
                placeInput.dispatchEvent(new Event('input', { bubbles: true }));
                placeInput.dispatchEvent(new Event('change', { bubbles: true }));
            }
            if (label) label.textContent = placeName
                ? 'Điểm hẹn đã chọn: ' + placeName
                : 'Đã chọn tọa độ: ' + lat.toFixed(6) + ', ' + lng.toFixed(6);
        }

        function selectPlace(place) {
            var labelText = place.address ? place.name + ', ' + place.address : place.name;
            setPoint(place.lat, place.lng, true, labelText);
            if (resultsBox) resultsBox.querySelectorAll('.rm-meetup-place-result').forEach(function (button) {
                button.classList.toggle('is-selected', button.dataset.placeKey === place.key);
            });
        }

        function showPlaces(places) {
            if (!resultsBox) return;
            resultsBox.replaceChildren();
            resultsBox.hidden = false;
            placeMarkers.forEach(function (marker) { marker.remove(); });
            placeMarkers = [];
            if (!places.length) {
                var empty = document.createElement('div');
                empty.className = 'small text-muted';
                empty.textContent = 'OSRMRoute không tìm thấy địa điểm công cộng phù hợp trong bán kính 2,5 km. Bạn có thể chạm bản đồ để chọn ghim.';
                resultsBox.appendChild(empty);
                return;
            }

            places.forEach(function (place, index) {
                var marker = new maplibregl.Marker({ color: '#d9822b' })
                    .setLngLat([place.lng, place.lat])
                    .setPopup(new maplibregl.Popup({ offset: 24 }).setText(place.name))
                    .addTo(map);
                marker.getElement().addEventListener('click', function () { selectPlace(place); });
                placeMarkers.push(marker);

                var button = document.createElement('button');
                button.type = 'button';
                button.className = 'rm-meetup-place-result';
                button.dataset.placeKey = place.key;
                button.addEventListener('click', function () { selectPlace(place); });

                var text = document.createElement('span');
                text.className = 'min-w-0';
                var title = document.createElement('span');
                title.className = 'd-block fw-semibold text-dark text-truncate';
                title.textContent = (index + 1) + '. ' + place.name;
                var subtitle = document.createElement('span');
                subtitle.className = 'd-block text-muted small';
                subtitle.textContent = place.type + (place.address ? ' · ' + place.address : '');
                text.append(title, subtitle);
                var distance = document.createElement('span');
                distance.className = 'badge rounded-pill bg-light text-success border text-nowrap';
                distance.textContent = place.distanceKm < 1
                    ? Math.round(place.distanceKm * 1000) + ' m'
                    : place.distanceKm.toFixed(1) + ' km';
                button.append(text, distance);
                resultsBox.appendChild(button);
            });
        }

        map.on('error', function () {
            if (!map.isStyleLoaded() && label) label.textContent = 'Không tải được bản đồ OSRMRoute. Kiểm tra kết nối rồi làm mới trang.';
        });
        map.on('load', function () {
            if (hasInitial) setPoint(Number(element.dataset.initialLat), Number(element.dataset.initialLon), false);
        });

        if (element.dataset.mapReadonly !== 'true') {
            map.on('click', function (event) { setPoint(event.lngLat.lat, event.lngLat.lng, false); });
            var locate = shell.querySelector('[data-map-locate]');
            if (locate) locate.addEventListener('click', function () {
                if (!navigator.geolocation) {
                    if (label) label.textContent = 'Trình duyệt không hỗ trợ định vị. Hãy chạm bản đồ để chọn điểm.';
                    return;
                }
                locate.disabled = true;
                if (label) label.textContent = 'Đang xác định vị trí và tìm địa điểm gần bạn…';
                navigator.geolocation.getCurrentPosition(function (position) {
                    var origin = { lat: position.coords.latitude, lng: position.coords.longitude };
                    map.flyTo({ center: [origin.lng, origin.lat], zoom: 15 });
                    if (!userMarker) userMarker = new maplibregl.Marker({ element: markerNode('rm-map-current-location-marker') });
                    userMarker.setLngLat([origin.lng, origin.lat]).addTo(map);
                    findNearbyPlaces(origin, element.dataset.mapNearbyUrl).then(function (places) {
                        showPlaces(places);
                        if (label) label.textContent = places.length
                            ? 'Tìm thấy ' + places.length + ' địa điểm công cộng gần bạn. Chọn một điểm để lưu vào lịch hẹn.'
                            : 'Vị trí hiện tại chỉ dùng để tìm kiếm, chưa được lưu làm điểm hẹn.';
                    }).catch(function (error) {
                        if (label) label.textContent = error.message || 'Không tải được địa điểm gần đây.';
                    }).finally(function () { locate.disabled = false; });
                }, function (error) {
                    locate.disabled = false;
                    if (label) label.textContent = error.code === 1
                        ? 'Bạn chưa cấp quyền định vị. Hãy cho phép trình duyệt truy cập vị trí hoặc chọn ghim thủ công.'
                        : 'Không lấy được vị trí hiện tại. Hãy kiểm tra quyền định vị hoặc chọn ghim thủ công.';
                }, { enableHighAccuracy: false, timeout: 12000, maximumAge: 60000 });
            });
        }

        maps.push(map);
        document.querySelectorAll('[data-bs-toggle="collapse"]').forEach(function (toggle) {
            toggle.addEventListener('click', function () { window.setTimeout(function () { map.resize(); }, 250); });
        });
    }

    function initMeetupMaps() {
        document.querySelectorAll('[data-meetup-map]').forEach(initMap);
    }

    window.rmRefreshMeetupMaps = function () { maps.forEach(function (map) { map.resize(); }); };

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initMeetupMaps);
    else initMeetupMaps();
})();
