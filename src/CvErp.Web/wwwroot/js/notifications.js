(function () {
    'use strict';

    function initNotificationBell() {
        const list = document.querySelector('[data-notification-list]');
        if (!list) return;

        const endpoint = list.getAttribute('data-endpoint');
        const badge = document.querySelector('[data-notification-badge]');
        const summary = document.querySelector('[data-notification-summary]');
        const trigger = document.querySelector('.notification-trigger');
        if (!endpoint) return;

        let loading = false;

        function severityIcon(severity) {
            if (severity === 'Critical') return ['bi-exclamation-octagon-fill', 'critical'];
            if (severity === 'Warning') return ['bi-exclamation-triangle-fill', 'warning'];
            return ['bi-info-circle-fill', 'info'];
        }

        function emptyState() {
            const empty = document.createElement('div');
            empty.className = 'notification-empty';

            const icon = document.createElement('i');
            icon.className = 'bi bi-bell-slash';
            const title = document.createElement('strong');
            title.textContent = 'Chưa có thông báo';
            const hint = document.createElement('span');
            hint.textContent = 'Cảnh báo tồn kho sẽ xuất hiện ở đây.';

            empty.append(icon, title, hint);
            return empty;
        }

        function renderItems(items) {
            list.replaceChildren();

            if (!items || items.length === 0) {
                list.appendChild(emptyState());
                return;
            }

            items.forEach((item) => {
                const [iconClass, cssClass] = severityIcon(item.severity);

                const link = document.createElement('a');
                link.className = 'notification-item' + (item.isRead ? '' : ' unread');
                link.href = item.url;

                const iconWrap = document.createElement('span');
                iconWrap.className = `notification-icon ${cssClass}`;
                const icon = document.createElement('i');
                icon.className = `bi ${iconClass}`;
                iconWrap.appendChild(icon);

                const copy = document.createElement('span');
                copy.className = 'notification-copy';

                const title = document.createElement('span');
                title.className = 'notification-title';
                title.textContent = item.title;

                const message = document.createElement('span');
                message.className = 'notification-message';
                message.textContent = item.message;

                const time = document.createElement('span');
                time.className = 'notification-time';
                time.textContent = item.createdAtText;

                copy.append(title, message, time);
                link.append(iconWrap, copy);
                list.appendChild(link);
            });
        }

        async function refresh() {
            if (loading) return;
            loading = true;
            try {
                const response = await fetch(endpoint, {
                    headers: { 'Accept': 'application/json' },
                    credentials: 'same-origin'
                });
                if (!response.ok) return;

                const data = await response.json();
                renderItems(data.items);

                if (badge) {
                    const count = Number(data.unreadCount) || 0;
                    badge.textContent = count > 99 ? '99+' : String(count);
                    badge.classList.toggle('d-none', count <= 0);
                }

                if (summary) {
                    summary.textContent = `${Number(data.unreadCount) || 0} chưa đọc · ${Number(data.activeCount) || 0} đang mở`;
                }

                if (trigger) {
                    trigger.setAttribute('aria-label', `Thông báo (${Number(data.unreadCount) || 0} chưa đọc)`);
                }
            } catch {
                // Giữ nguyên nội dung cũ nếu mất kết nối tạm thời.
            } finally {
                loading = false;
            }
        }

        window.setInterval(refresh, 60000);
        document.addEventListener('visibilitychange', () => {
            if (!document.hidden) refresh();
        });
        window.addEventListener('focus', refresh);
    }

    window.erpNotifications = { init: initNotificationBell };
})();
