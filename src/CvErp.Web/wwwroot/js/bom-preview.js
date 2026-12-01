(function () {
    'use strict';

    const { numberFormat, moneyFormat, parseNumber, escapeHtml, debounce } = window.erpCore;

    function initBomPreview() {
        document.querySelectorAll('[data-bom-preview]').forEach((container) => {
            const url = container.getAttribute('data-bom-preview-url');
            const body = container.querySelector('[data-bom-body]');
            const status = container.querySelector('[data-bom-status]');
            const total = container.querySelector('[data-bom-total]');
            const product = document.querySelector('[data-bom-product]');
            const quantity = document.querySelector('[data-bom-quantity]');
            if (!url || !body || !product) return;

            let requestId = 0;

            async function load() {
                const productId = Number.parseInt(product.value, 10) || 0;
                const amount = parseNumber(quantity?.value) || 1;
                if (!productId) {
                    body.innerHTML = `<tr><td colspan="6"><div class="empty-state py-4">
                        <i class="bi bi-diagram-3"></i><strong>Chưa chọn thành phẩm</strong>
                        <p>Chọn thành phẩm và số lượng để xem nhu cầu vật tư.</p></div></td></tr>`;
                    if (status) status.textContent = 'Chọn thành phẩm để xem BOM';
                    if (total) total.textContent = '0 đ';
                    return;
                }

                const current = ++requestId;
                if (status) status.textContent = 'Đang tải định mức...';
                try {
                    const response = await fetch(`${url}?productId=${productId}&quantity=${encodeURIComponent(amount)}`, {
                        headers: { 'Accept': 'application/json' }
                    });
                    if (!response.ok) throw new Error('request failed');
                    const data = await response.json();
                    if (current !== requestId) return;

                    if (!data.found || !data.rows || data.rows.length === 0) {
                        body.innerHTML = `<tr><td colspan="6"><div class="empty-state py-4">
                            <i class="bi bi-exclamation-triangle"></i><strong>Thành phẩm chưa có BOM đang áp dụng</strong>
                            <p>Hãy tạo định mức BOM trước khi lập lệnh sản xuất.</p></div></td></tr>`;
                        if (status) {
                            status.textContent = 'Không tìm thấy BOM';
                            status.className = 'badge text-bg-warning';
                        }
                        if (total) total.textContent = '0 đ';
                        return;
                    }

                    let sum = 0;
                    body.innerHTML = data.rows.map((row) => {
                        sum += parseNumber(row.amount);
                        return `<tr>
                            <td class="strong-code">${escapeHtml(row.code)}</td>
                            <td class="fw-semibold">${escapeHtml(row.name)}</td>
                            <td>${escapeHtml(row.unit)}</td>
                            <td class="num">${numberFormat.format(parseNumber(row.standardQuantity))}</td>
                            <td class="num">${moneyFormat.format(parseNumber(row.unitCost))}</td>
                            <td class="num fw-semibold">${moneyFormat.format(parseNumber(row.amount))}</td>
                        </tr>`;
                    }).join('');
                    if (status) {
                        status.textContent = `${data.bomCode} · ${data.rows.length} nguyên vật liệu`;
                        status.className = 'badge text-bg-success';
                    }
                    if (total) total.textContent = `${moneyFormat.format(Math.round(sum))} đ`;
                } catch {
                    if (current !== requestId) return;
                    if (status) {
                        status.textContent = 'Không tải được định mức';
                        status.className = 'badge text-bg-danger';
                    }
                }
            }

            const debounced = debounce(load, 250);
            product.addEventListener('change', load);
            quantity?.addEventListener('input', debounced);
            if (product.value && Number.parseInt(product.value, 10) > 0) {
                load();
            }
        });
    }

    window.erpBomPreview = { init: initBomPreview };
})();
