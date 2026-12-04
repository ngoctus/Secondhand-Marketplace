(function () {
    'use strict';

    var reduced = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    var motionEnabled = !(reduced || typeof IntersectionObserver === 'undefined');
    if (motionEnabled) {
        document.documentElement.classList.add('rm-motion');
    }

    function khiSanSang(fn) {
        if (document.readyState !== 'loading') fn();
        else document.addEventListener('DOMContentLoaded', fn);
    }

    function quanSat(nodes, onEnter, options) {
        var io = new IntersectionObserver(function (entries) {
            entries.forEach(function (entry) {
                if (!entry.isIntersecting) return;
                onEnter(entry.target);
                io.unobserve(entry.target);
            });
        }, options || { rootMargin: '0px 0px -8% 0px', threshold: 0.08 });
        nodes.forEach(function (el) { io.observe(el); });
        return io;
    }

    function dinhDangSo(n) {
        try { return n.toLocaleString('vi-VN'); } catch (e) { return String(Math.round(n)); }
    }

    function demTangDan(el) {
        var preserve = el.getAttribute('data-rm-count') === 'preserve';
        var rawAttr = preserve ? el.getAttribute('data-rm-value') : el.getAttribute('data-rm-count');
        var dich = parseFloat(rawAttr);
        if (isNaN(dich) || dich <= 0) return;

        var finalText = el.textContent.trim();
        var thoiGian = parseInt(el.getAttribute('data-rm-duration'), 10) || (preserve ? 900 : 1050);
        var batDau = performance.now();

        if (preserve) {
            var numMatch = finalText.match(/[\d.,]+/);
            var prefix = numMatch ? finalText.slice(0, numMatch.index) : '';
            var suffix = numMatch ? finalText.slice(numMatch.index + numMatch[0].length) : '';
            var isEn = (document.documentElement.lang || '').toLowerCase().indexOf('en') === 0;
            var hasDecimals = /\.\d{2}$/.test(numMatch ? numMatch[0] : '') && isEn;
            var locale = isEn ? 'en-US' : 'vi-VN';

            function buocPreserve(moc) {
                var tienDo = Math.min((moc - batDau) / thoiGian, 1);
                var eased = 1 - Math.pow(1 - tienDo, 3);
                if (tienDo >= 1) {
                    el.textContent = finalText;
                    return;
                }
                var giaTri = dich * eased;
                var formatted = hasDecimals
                    ? giaTri.toLocaleString(locale, { minimumFractionDigits: 2, maximumFractionDigits: 2 })
                    : Math.round(giaTri).toLocaleString(locale);
                el.textContent = prefix + formatted + suffix;
                requestAnimationFrame(buocPreserve);
            }

            requestAnimationFrame(buocPreserve);
            return;
        }

        var hoan = el.getAttribute('data-rm-suffix') || '';

        function buoc(moc) {
            var tienDo = Math.min((moc - batDau) / thoiGian, 1);
            var giaTri = dich * (1 - Math.pow(1 - tienDo, 3));
            el.textContent = (tienDo >= 1 ? dinhDangSo(dich) : dinhDangSo(Math.round(giaTri))) + hoan;
            if (tienDo < 1) requestAnimationFrame(buoc);
        }

        el.textContent = '0' + hoan;
        requestAnimationFrame(buoc);
    }

    function skeletonAnh(box) {
        var img = box.querySelector('img');
        if (!img || (img.complete && img.naturalWidth > 0)) return;

        var skeleton = document.createElement('span');
        skeleton.className = 'rm-skeleton';
        skeleton.setAttribute('aria-hidden', 'true');
        box.appendChild(skeleton);
        img.classList.add('rm-img-loading');

        function ketThuc() {
            img.classList.remove('rm-img-loading');
            img.classList.add('rm-img-loaded');
            if (skeleton.parentNode) skeleton.parentNode.removeChild(skeleton);
        }

        img.addEventListener('load', ketThuc, { once: true });
        img.addEventListener('error', function () {
            img.classList.remove('rm-img-loading');
            if (skeleton.parentNode) skeleton.parentNode.removeChild(skeleton);
        }, { once: true });
    }

    function quet(root) {
        if (!motionEnabled) return;
        var theHienDan = root.querySelectorAll('[data-rm-reveal]');
        theHienDan.forEach(function (el) {
            var c = el.getAttribute('data-rm-reveal');
            el.setAttribute('data-rm-reveal', c === '' ? 'up' : c);
        });

        root.querySelectorAll('[data-rm-stagger]').forEach(function (grid) {
            Array.prototype.slice.call(grid.children).forEach(function (child, i) {
                if (child.nodeType !== 1) return;
                if (!child.hasAttribute('data-rm-reveal')) child.setAttribute('data-rm-reveal', 'up');
                child.style.setProperty('--rm-delay', (Math.min(i, 11) * 45) + 'ms');
            });
        });

        root.querySelectorAll('.admin-table-stagger').forEach(function (tbl) {
            var rows = tbl.querySelectorAll('tbody tr');
            rows.forEach(function (tr, idx) {
                tr.style.setProperty('--rm-row-delay', (Math.min(idx, 9) * 28) + 'ms');
            });
        });

        quanSat(root.querySelectorAll('[data-rm-reveal]'), function (el) { el.classList.add('rm-reveal-in'); });
        quanSat(root.querySelectorAll('.admin-table-stagger'), function (tbl) { tbl.classList.add('rm-reveal-in'); },
            { rootMargin: '0px 0px -6% 0px', threshold: 0.05 });
        quanSat(root.querySelectorAll('[data-rm-count]'), demTangDan,
            { rootMargin: '0px', threshold: 0.25 });
        root.querySelectorAll('[data-rm-media]').forEach(skeletonAnh);
    }

    // Khối nội dung nạp bằng fetch (lọc nhanh B-04) không đi qua DOMContentLoaded lần nữa,
    // nên trang gọi hàm này sau khi thay HTML để thẻ mới cũng được reveal như thẻ cũ.
    window.rmHienThien = function (root) { quet(root || document); };

    // Ghi nhớ và khôi phục vị trí thanh cuộn cho mọi menu (Admin sidebar, User sidebar, Mega-menu, Mobile drawer)
    var menuScrollRegistry = {};

    function bindMenuScroll(selector, storageKey) {
        var nav = document.querySelector(selector);
        if (!nav) return;

        var yKey = storageKey + ':y';
        var clickKey = storageKey + ':clicked';
        var savedRaw = null;
        try { savedRaw = sessionStorage.getItem(yKey); } catch (e) { return; }
        var savedY = savedRaw !== null ? parseFloat(savedRaw) : NaN;

        function applySaved() {
            if (!isNaN(savedY) && savedY > 0) {
                nav.scrollTop = savedY;
            }
        }

        if (!menuScrollRegistry[storageKey]) {
            menuScrollRegistry[storageKey] = { selector: selector, storageKey: storageKey, boundEl: null };
        }
        menuScrollRegistry[storageKey].savedY = savedY;

        applySaved();

        if (nav.dataset.rmScrollBound === '1') return;
        nav.dataset.rmScrollBound = '1';

        function saveNow(markClicked) {
            try {
                if (nav.offsetParent !== null || nav.scrollTop > 0) {
                    sessionStorage.setItem(yKey, String(nav.scrollTop));
                    menuScrollRegistry[storageKey].savedY = nav.scrollTop;
                }
                if (markClicked) sessionStorage.setItem(clickKey, '1');
            } catch (e) { /* ignore storage errors */ }
        }

        nav.addEventListener('scroll', function () { saveNow(false); }, { passive: true });
        nav.addEventListener('click', function (e) {
            if (e.target && e.target.closest('a[href]')) saveNow(true);
        });
        window.addEventListener('pagehide', function () { saveNow(false); });
    }

    window.rmBindMenuScroll = bindMenuScroll;

    khiSanSang(function () {
        window.rmHienThien(document);

        bindMenuScroll('.admin-nav', 'rm_scroll_admin_nav');
        bindMenuScroll('.rm-user-sidebar-nav', 'rm_scroll_user_nav');
        bindMenuScroll('.rm-mega-admin-list', 'rm_scroll_mega_admin');
        bindMenuScroll('.rm-mobile-drawer', 'rm_scroll_mobile_drawer');

        // Đợi các script đánh dấu .active chạy xong, rồi giữ nguyên scrollTop (nếu vừa click trong menu)
        // hoặc cuộn nhẹ tới mục đang active nếu người dùng đi từ link bên ngoài.
        requestAnimationFrame(function () {
            Object.keys(menuScrollRegistry).forEach(function (storageKey) {
                var entry = menuScrollRegistry[storageKey];
                var nav = document.querySelector(entry.selector);
                if (!nav) return;

                var clickKey = storageKey + ':clicked';
                var yKey = storageKey + ':y';
                var wasClicked = false;
                try {
                    wasClicked = sessionStorage.getItem(clickKey) === '1';
                    sessionStorage.removeItem(clickKey);
                } catch (e) { /* ignore */ }

                if (wasClicked && !isNaN(entry.savedY)) {
                    nav.scrollTop = entry.savedY;
                    return;
                }

                if (!isNaN(entry.savedY) && entry.savedY > 0) {
                    nav.scrollTop = entry.savedY;
                }

                var activeItem = nav.querySelector('.active');
                if (activeItem && nav.scrollHeight > nav.clientHeight) {
                    var itemTop = activeItem.offsetTop;
                    var itemBottom = itemTop + activeItem.offsetHeight;
                    if (itemTop < nav.scrollTop || itemBottom > nav.scrollTop + nav.clientHeight) {
                        activeItem.scrollIntoView({ block: 'nearest' });
                        try { sessionStorage.setItem(yKey, String(nav.scrollTop)); } catch (e) { /* ignore */ }
                    }
                }
            });
        });

        // Với menu ẩn (display:none khi đóng như mega-menu hoặc mobile drawer), trình duyệt reset scrollTop khi ẩn,
        // nên cần khôi phục ngay sau khi mở menu.
        [['#userMenuBtn', '.rm-mega-admin-list', 'rm_scroll_mega_admin'],
         ['#mobileMenuBtn', '.rm-mobile-drawer', 'rm_scroll_mobile_drawer']].forEach(function (pair) {
            var btn = document.querySelector(pair[0]);
            if (!btn) return;
            btn.addEventListener('click', function () {
                requestAnimationFrame(function () {
                    bindMenuScroll(pair[1], pair[2]);
                });
            });
        });

        var adminTopbar = document.querySelector('.admin-topbar');
        if (adminTopbar) {
            var syncTopbar = function () {
                adminTopbar.classList.toggle('is-scrolled', window.scrollY > 12);
            };
            syncTopbar();
            window.addEventListener('scroll', syncTopbar, { passive: true });
        }

        initPageScrollMemory();
        initAdminAjaxLists();
    });

    // Ghi nhớ vị trí cuộn trang theo từng URL để khi quay lại (nút Quay lại / Back / POST) không phải cuộn lại từ đầu.
    function initPageScrollMemory() {
        var PREFIX = 'rm_page_scroll:';
        var FORCE_KEY = 'rm_scroll_force_url';
        var SKIP_KEY = 'rm_scroll_skip_url';
        var POST_KEY = 'rm_scroll_post_path';

        function ssGet(k) {
            try { return sessionStorage.getItem(k); } catch (e) { return null; }
        }
        function ssSet(k, v) {
            try { sessionStorage.setItem(k, v); } catch (e) { /* ignore */ }
        }
        function ssRemove(k) {
            try { sessionStorage.removeItem(k); } catch (e) { /* ignore */ }
        }
        function pageKey(href) {
            try {
                var u = new URL(href || window.location.href, window.location.href);
                var p = u.pathname.replace(/\/+$/, '').toLowerCase() || '/';
                return p + u.search;
            } catch (e) {
                return window.location.pathname + window.location.search;
            }
        }
        function pathOnly(href) {
            try {
                var u = new URL(href || window.location.href, window.location.href);
                return u.pathname.replace(/\/+$/, '').toLowerCase() || '/';
            } catch (e) {
                return window.location.pathname;
            }
        }
        function revealVisibleNodes() {
            var threshold = window.innerHeight + 80;
            document.querySelectorAll('[data-rm-reveal], .admin-table-stagger').forEach(function (el) {
                var rect = el.getBoundingClientRect();
                if (rect.top <= threshold) {
                    el.classList.add('rm-reveal-in');
                }
            });
        }

        var readyToSave = false;
        function saveCurrentScroll() {
            if (!readyToSave) return;
            ssSet(PREFIX + pageKey(window.location.href), String(Math.max(0, Math.round(window.scrollY || 0))));
        }

        var forceUrl = ssGet(FORCE_KEY); ssRemove(FORCE_KEY);
        var skipUrl = ssGet(SKIP_KEY); ssRemove(SKIP_KEY);
        var postPath = ssGet(POST_KEY); ssRemove(POST_KEY);

        var navEntry = window.performance && performance.getEntriesByType ? performance.getEntriesByType('navigation')[0] : null;
        var navType = navEntry ? navEntry.type : 'navigate';
        var curKey = pageKey(window.location.href);
        var curPath = pathOnly(window.location.href);
        var savedRaw = ssGet(PREFIX + curKey);
        var targetY = savedRaw !== null ? parseInt(savedRaw, 10) : NaN;

        var shouldRestore = !window.location.hash
            && !isNaN(targetY)
            && targetY > 20
            && (
                forceUrl === curKey
                || navType === 'back_forward'
                || navType === 'reload'
                || (postPath && postPath === curPath && skipUrl !== curKey)
            );

        if (shouldRestore) {
            var userTouched = false;
            var markTouched = function () { userTouched = true; };
            ['wheel', 'touchstart', 'keydown'].forEach(function (ev) {
                window.addEventListener(ev, markTouched, { once: true, passive: true });
            });

            var applyRestore = function () {
                if (userTouched) return;
                window.scrollTo(0, targetY);
                revealVisibleNodes();
            };

            applyRestore();
            requestAnimationFrame(applyRestore);
            window.addEventListener('load', function () {
                if (!userTouched && Math.abs((window.scrollY || 0) - targetY) > 24) {
                    applyRestore();
                }
                readyToSave = true;
            }, { once: true });
            window.setTimeout(function () { readyToSave = true; }, 220);
        } else {
            readyToSave = true;
        }

        var scrollTimer = null;
        window.addEventListener('scroll', function () {
            if (!readyToSave) return;
            window.clearTimeout(scrollTimer);
            scrollTimer = window.setTimeout(saveCurrentScroll, 120);
        }, { passive: true });

        window.addEventListener('pagehide', saveCurrentScroll);

        document.addEventListener('click', function (e) {
            if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;

            var link = e.target && e.target.closest ? e.target.closest('a[href]') : null;
            if (link) {
                if (link.hasAttribute('download')) return;
                if (link.target && link.target.toLowerCase() !== '_self') return;
                var rawHref = link.getAttribute('href') || '';
                if (!rawHref || rawHref.charAt(0) === '#' || rawHref.indexOf('javascript:') === 0) return;

                try {
                    var parsed = new URL(link.href, window.location.href);
                    if (parsed.origin !== window.location.origin) return;
                    var destKey = pageKey(parsed.href);
                    readyToSave = true;
                    saveCurrentScroll();

                    if (link.closest('.admin-nav, .rm-user-sidebar-nav, .rm-mega-admin-list, .rm-mobile-drawer, .navbar-brand')) {
                        ssRemove(FORCE_KEY);
                        ssSet(SKIP_KEY, destKey);
                    } else if (link.classList.contains('admin-back-link')) {
                        ssRemove(SKIP_KEY);
                        ssSet(FORCE_KEY, destKey);
                    } else {
                        ssRemove(SKIP_KEY);
                        ssRemove(FORCE_KEY);
                    }
                } catch (err) { /* ignore */ }
                return;
            }

            var row = e.target && e.target.closest ? e.target.closest('tr.admin-clickable-row[data-href]') : null;
            if (row && !e.target.closest('a, button, input, select, textarea, form, label')) {
                readyToSave = true;
                saveCurrentScroll();
                ssRemove(SKIP_KEY);
                ssRemove(FORCE_KEY);
            }
        });

        document.addEventListener('submit', function (e) {
            var form = e.target && e.target.closest ? e.target.closest('form') : null;
            if (!form || form.hasAttribute('data-rm-ajax-form')) return;
            var method = (form.getAttribute('method') || 'get').toLowerCase();
            if (method === 'post') {
                readyToSave = true;
                saveCurrentScroll();
                ssSet(POST_KEY, curPath);
            }
        });
    }

    // Lọc không tải lại trang cho các bảng danh sách Admin (Orders, Products, ...)
    function initAdminAjaxLists() {
        var root = document.querySelector('[data-rm-ajax-root]');
        if (!root || typeof window.fetch !== 'function' || typeof window.DOMParser !== 'function') return;

        var basePath = new URL(root.getAttribute('data-rm-ajax-path') || window.location.pathname, window.location.href)
            .pathname.replace(/\/+$/, '').toLowerCase();
        var reqSeq = 0;
        var debounceTimer = null;

        function isSameListPath(href) {
            try {
                var parsed = new URL(href, window.location.href);
                if (parsed.origin !== window.location.origin) return false;
                var p = parsed.pathname.replace(/\/+$/, '').toLowerCase();
                return p === basePath || p === basePath + '/index';
            } catch (e) {
                return false;
            }
        }

        function buildUrlFromForm(form) {
            var params = new URLSearchParams();
            new FormData(form).forEach(function (val, key) {
                var s = val === null || val === undefined ? '' : String(val).trim();
                if (s !== '') params.append(key, s);
            });
            var currentReturnUrl = new URLSearchParams(window.location.search).get('returnUrl');
            if (currentReturnUrl && !params.has('returnUrl')) {
                params.set('returnUrl', currentReturnUrl);
            }
            var action = form.getAttribute('action') || root.getAttribute('data-rm-ajax-path') || window.location.pathname;
            var actionPath = new URL(action, window.location.href).pathname;
            var qs = params.toString();
            return actionPath + (qs ? '?' + qs : '');
        }

        function syncFormToUrl(url) {
            var form = root.querySelector('form[data-rm-ajax-form]');
            if (!form) return;
            var searchParams = new URL(url, window.location.href).searchParams;
            var lookup = {};
            searchParams.forEach(function (v, k) {
                lookup[k.toLowerCase()] = v;
            });

            form.querySelectorAll('input, select').forEach(function (el) {
                if (!el.name) return;
                if (el === document.activeElement) return;
                var key = el.name.toLowerCase();
                var nextVal = Object.prototype.hasOwnProperty.call(lookup, key) ? lookup[key] : '';
                if (el.type === 'hidden' && key === 'pagesize' && !nextVal) return;
                el.value = nextVal;
            });

            // Cập nhật trạng thái nút chọn nhanh ngày nếu có
            var fromVal = lookup.from || '';
            var toVal = lookup.to || '';
            var quickBtns = form.querySelectorAll('.admin-quick-date-btn');
            if (quickBtns.length > 0) {
                var now = new Date();
                var vnMs = now.getTime() + (now.getTimezoneOffset() + 420) * 60000;
                var fmt = function (offset) {
                    var d = new Date(vnMs);
                    d.setDate(d.getDate() + offset);
                    return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
                };
                var todayStr = fmt(0);
                var d7Str = fmt(-6);
                var d30Str = fmt(-29);
                quickBtns.forEach(function (btn) {
                    var p = btn.getAttribute('data-preset');
                    var active = (p === 'all' && !fromVal && !toVal)
                        || (p === 'today' && fromVal === todayStr && toVal === todayStr)
                        || (p === '7d' && fromVal === d7Str && toVal === todayStr)
                        || (p === '30d' && fromVal === d30Str && toVal === todayStr);
                    btn.classList.toggle('is-active', active);
                });
            }
        }

        async function fetchAndSwap(url, pushHistory) {
            var currentId = ++reqSeq;
            var tableSlot = root.querySelector('[data-rm-ajax-slot="table"]');
            if (tableSlot) tableSlot.classList.add('rm-ajax-loading');

            try {
                var res = await fetch(url, {
                    headers: { 'X-Requested-With': 'XMLHttpRequest' },
                    credentials: 'same-origin'
                });
                if (!res.ok) throw new Error('HTTP ' + res.status);
                var html = await res.text();
                if (currentId !== reqSeq) return;

                var doc = new window.DOMParser().parseFromString(html, 'text/html');
                var nextRoot = doc.querySelector('[data-rm-ajax-root]');
                if (!nextRoot) {
                    window.location.href = url;
                    return;
                }

                root.querySelectorAll('[data-rm-ajax-slot]').forEach(function (curSlot) {
                    var slotName = curSlot.getAttribute('data-rm-ajax-slot');
                    var nextSlot = nextRoot.querySelector('[data-rm-ajax-slot="' + slotName + '"]');
                    if (!nextSlot) return;

                    if (slotName === 'stats') {
                        // Cập nhật số liệu tại chỗ, không chạy lại hiệu ứng đếm từ 0 khi lọc
                        nextSlot.querySelectorAll('[data-rm-count]').forEach(function (n) { n.removeAttribute('data-rm-count'); });
                        nextSlot.querySelectorAll('[data-rm-reveal]').forEach(function (n) { n.removeAttribute('data-rm-reveal'); });
                    }
                    curSlot.className = nextSlot.className;
                    curSlot.innerHTML = nextSlot.innerHTML;
                    if (curSlot.hasAttribute('data-rm-reveal')) {
                        curSlot.classList.add('rm-reveal-in');
                    }
                });

                syncFormToUrl(url);
                if (pushHistory) window.history.pushState({ rmAjaxUrl: url }, '', url);

                if (tableSlot) {
                    if (tableSlot.hasAttribute('data-rm-reveal')) tableSlot.classList.add('rm-reveal-in');
                    var tbl = tableSlot.querySelector('.admin-table-stagger');
                    if (tbl) {
                        tbl.querySelectorAll('tbody tr').forEach(function (tr, idx) {
                            tr.style.setProperty('--rm-row-delay', (Math.min(idx, 9) * 24) + 'ms');
                        });
                        requestAnimationFrame(function () {
                            tbl.classList.add('rm-reveal-in');
                        });
                    }
                }

                // Bảo đảm mọi thẻ thống kê / biểu đồ / reveal bên trong vùng vừa nạp đều hiện mượt sau AJAX
                root.querySelectorAll('[data-rm-reveal]').forEach(function (el) {
                    el.classList.add('rm-reveal-in');
                });
            } catch (err) {
                window.location.href = url;
            } finally {
                var latestTable = root.querySelector('[data-rm-ajax-slot="table"]');
                if (currentId === reqSeq && latestTable) {
                    latestTable.classList.remove('rm-ajax-loading');
                }
            }
        }

        root.addEventListener('submit', function (e) {
            var form = e.target.closest('form[data-rm-ajax-form]');
            if (!form) return;
            e.preventDefault();
            fetchAndSwap(buildUrlFromForm(form), true);
        });

        root.addEventListener('change', function (e) {
            var form = e.target.closest('form[data-rm-ajax-form]');
            if (!form) return;
            if (e.target.matches('select, input[type="date"]')) {
                fetchAndSwap(buildUrlFromForm(form), true);
            }
        });

        root.addEventListener('input', function (e) {
            var form = e.target.closest('form[data-rm-ajax-form]');
            if (!form || !e.target.matches('input[name="q"], input[name="search"], input[name="tuKhoa"], input[name="userId"], input[name="action"]')) return;
            window.clearTimeout(debounceTimer);
            debounceTimer = window.setTimeout(function () {
                fetchAndSwap(buildUrlFromForm(form), true);
            }, 320);
        });

        root.addEventListener('click', function (e) {
            if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
            var link = e.target.closest('a[href]');
            if (!link || !root.contains(link)) return;
            if (link.target && link.target.toLowerCase() !== '_self') return;
            var href = link.getAttribute('href');
            if (!href || href.charAt(0) === '#') return;
            if (!isSameListPath(href)) return;

            e.preventDefault();
            var parsed = new URL(href, window.location.href);
            var currentReturnUrl = new URLSearchParams(window.location.search).get('returnUrl');
            if (currentReturnUrl && !parsed.searchParams.has('returnUrl')) {
                parsed.searchParams.set('returnUrl', currentReturnUrl);
            }
            fetchAndSwap(parsed.pathname + parsed.search, true);
        });

        window.addEventListener('popstate', function () {
            fetchAndSwap(window.location.pathname + window.location.search, false);
        });
    }
})();
