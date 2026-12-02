(function () {
    'use strict';

    function init() {
        const form = document.querySelector('form[data-sales-order]');
        if (!form) return;

        const totalHolder = form.querySelector('[data-line-total]');
        const taxRateInput = form.querySelector('[data-tax-rate]');
        const taxHolder = form.querySelector('[data-tax-total]');
        const grandHolder = form.querySelector('[data-grand-total]');
        if (!totalHolder || !taxHolder || !grandHolder) return;

        const parseMoney = (text) => {
            const digits = String(text ?? '').replace(/[^\d]/g, '');
            return digits ? Number.parseInt(digits, 10) : 0;
        };
        const format = (value) => `${new Intl.NumberFormat('vi-VN').format(Math.round(value))} đ`;

        function update() {
            const subtotal = parseMoney(totalHolder.textContent);
            const rate = Number.parseFloat(String(taxRateInput?.value ?? '0').replace(',', '.')) || 0;
            const tax = Math.round(subtotal * rate / 100);
            taxHolder.textContent = format(tax);
            grandHolder.textContent = format(subtotal + tax);
        }

        new MutationObserver(update).observe(totalHolder, { childList: true, characterData: true, subtree: true });
        taxRateInput?.addEventListener('input', update);
        update();
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();
