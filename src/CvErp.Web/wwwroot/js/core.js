(function () {
    'use strict';

    const numberFormat = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 4 });
    const moneyFormat = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 0 });

    function parseNumber(value) {
        if (value === null || value === undefined || value === '') return 0;
        const normalized = String(value).replace(/\s/g, '').replace(/,/g, '.');
        const parsed = Number.parseFloat(normalized);
        return Number.isFinite(parsed) ? parsed : 0;
    }

    function escapeHtml(value) {
        return String(value ?? '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function debounce(fn, delay) {
        let timer;
        return function () {
            const args = arguments;
            clearTimeout(timer);
            timer = setTimeout(() => fn.apply(this, args), delay);
        };
    }

    function initShell() {
        const sidebar = document.getElementById('appSidebar');
        const backdrop = document.getElementById('sidebarBackdrop');
        const toggle = document.getElementById('sidebarToggle');

        function closeSidebar() {
            sidebar?.classList.remove('open');
            backdrop?.classList.remove('show');
        }

        toggle?.addEventListener('click', () => {
            const isOpen = sidebar?.classList.toggle('open');
            backdrop?.classList.toggle('show', !!isOpen);
        });
        backdrop?.addEventListener('click', closeSidebar);
        document.addEventListener('keydown', (e) => {
            if (e.key === 'Escape') closeSidebar();
        });

        // PWA install prompt
        const installButton = document.getElementById('btnInstallPwa');
        let deferredPrompt = null;
        window.addEventListener('beforeinstallprompt', (event) => {
            event.preventDefault();
            deferredPrompt = event;
            installButton?.classList.remove('d-none');
        });
        installButton?.addEventListener('click', async () => {
            if (!deferredPrompt) return;
            deferredPrompt.prompt();
            try {
                await deferredPrompt.userChoice;
            } finally {
                deferredPrompt = null;
                installButton.classList.add('d-none');
            }
        });
        window.addEventListener('appinstalled', () => installButton?.classList.add('d-none'));

        if ('serviceWorker' in navigator) {
            window.addEventListener('load', () => {
                navigator.serviceWorker.register('/sw.js').catch(() => { /* offline support is optional */ });
            });
        }

        // Demo account fillers on the login page
        document.querySelectorAll('[data-demo-user]').forEach((button) => {
            button.addEventListener('click', () => {
                const username = document.querySelector('#Username');
                const password = document.querySelector('#Password');
                if (username) username.value = button.getAttribute('data-demo-user') ?? '';
                if (password) password.value = button.getAttribute('data-demo-pass') ?? '';
                username?.focus();
            });
        });

        // Confirmation guards
        document.addEventListener('submit', (event) => {
            const form = event.target;
            if (!(form instanceof HTMLFormElement)) return;
            const message = form.getAttribute('data-confirm');
            if (message && !window.confirm(message)) {
                event.preventDefault();
            }
        });
        document.addEventListener('click', (event) => {
            const trigger = event.target.closest('button[data-confirm], a[data-confirm]');
            if (!trigger) return;
            if (trigger.closest('form[data-confirm]')) return;
            if (!window.confirm(trigger.getAttribute('data-confirm'))) {
                event.preventDefault();
                event.stopPropagation();
            }
        });

        // Auto-dismiss server alerts, but leave validation summaries alone.
        window.setTimeout(() => {
            document.querySelectorAll('.app-alert').forEach((alert) => {
                if (window.bootstrap?.Alert) {
                    window.bootstrap.Alert.getOrCreateInstance(alert).close();
                }
            });
        }, 8000);

        // Bootstrap tooltips
        if (window.bootstrap?.Tooltip) {
            document.querySelectorAll('[data-bs-toggle="tooltip"]').forEach((element) => {
                new window.bootstrap.Tooltip(element);
            });
        }
    }

    window.erpCore = { numberFormat, moneyFormat, parseNumber, escapeHtml, debounce };
    window.erpShell = { init: initShell };
})();
