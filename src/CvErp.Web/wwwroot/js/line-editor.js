(function () {
    'use strict';

    const { numberFormat, moneyFormat, parseNumber, escapeHtml, debounce } = window.erpCore;

    function initLineEditors() {
        document.querySelectorAll('[data-line-editor]').forEach((container) => {
            const tbody = container.querySelector('[data-lines]');
            const template = container.querySelector('template[data-line-template]');
            const addButton = container.querySelector('[data-line-add]');
            if (!tbody || !template) return;

            const mode = container.getAttribute('data-calc') || 'stock';
            const itemInfoUrl = container.getAttribute('data-item-info-url');
            const availabilityUrl = container.getAttribute('data-availability-url');
            const availabilityEnabled = container.getAttribute('data-availability') === 'true';
            const useAverageCost = container.getAttribute('data-use-average-cost') === 'true';
            const lotMode = container.getAttribute('data-lot-mode') || 'none';
            const lotsUrl = container.getAttribute('data-lots-url');
            const availabilityCache = new Map();
            const lotCache = new Map();
            const itemInfoCache = new Map();
            let rowSequence = tbody.querySelectorAll('[data-line]').length;

            function rows() {
                return Array.from(tbody.querySelectorAll('[data-line]'));
            }

            function warehouseId() {
                const select = document.querySelector('[data-warehouse-select]');
                return select ? Number.parseInt(select.value, 10) || 0 : 0;
            }

            function selectedItem(row) {
                const select = row.querySelector('[data-item-select]');
                return select?.selectedOptions?.[0] ?? null;
            }

            function isLotTracked(row) {
                return selectedItem(row)?.dataset.lotTracked === 'true';
            }

            function reindex() {
                rows().forEach((row, index) => {
                    row.querySelectorAll('[name]').forEach((input) => {
                        input.name = input.name.replace(/Lines\[\d+\]/, `Lines[${index}]`);
                    });
                    const label = row.querySelector('.line-index');
                    if (label) label.textContent = String(index + 1);
                });
                rowSequence = rows().length;
            }

            function updateTotal() {
                const total = rows().reduce((sum, row) => {
                    const amountText = row.querySelector('[data-amount]')?.textContent ?? '0';
                    return sum + parseNumber(amountText.replace(/[^\d.,-]/g, '').replace(/\./g, '').replace(',', '.'));
                }, 0);
                const target = container.querySelector('[data-line-total]');
                if (target) target.textContent = `${moneyFormat.format(total)} đ`;
            }

            async function updateAvailability(row) {
                const holder = row.querySelector('[data-availability]');
                if (!holder || !availabilityEnabled) return;
                const itemId = Number.parseInt(row.querySelector('[data-item-select]')?.value, 10) || 0;
                const stockId = warehouseId();
                if (!itemId || !stockId || !availabilityUrl) {
                    holder.textContent = '—';
                    holder.classList.remove('text-bg-danger');
                    return;
                }

                const key = `${stockId}|${itemId}`;
                let available = availabilityCache.get(key);
                if (available === undefined) {
                    try {
                        const response = await fetch(`${availabilityUrl}?warehouseId=${stockId}&itemId=${itemId}`, {
                            headers: { 'Accept': 'application/json' }
                        });
                        const data = response.ok ? await response.json() : { quantity: 0 };
                        available = parseNumber(data.quantity);
                        availabilityCache.set(key, available);
                    } catch {
                        available = 0;
                    }
                }

                holder.textContent = numberFormat.format(available);
                const requested = parseNumber(row.querySelector('[data-qty]')?.value);
                holder.classList.toggle('text-bg-danger', requested > available);
                holder.classList.toggle('text-bg-warning', requested > 0 && requested <= available && available <= requested);
            }

            async function getItemInfo(itemId, stockId) {
                if (!itemInfoUrl || !itemId || itemId <= 0) return null;
                const key = `${itemId}|${stockId}`;
                if (itemInfoCache.has(key)) return itemInfoCache.get(key);
                try {
                    const query = stockId > 0
                        ? `?itemId=${encodeURIComponent(itemId)}&warehouseId=${encodeURIComponent(stockId)}`
                        : `?itemId=${encodeURIComponent(itemId)}`;
                    const response = await fetch(`${itemInfoUrl}${query}`, {
                        headers: { 'Accept': 'application/json' }
                    });
                    if (!response.ok) return null;
                    const data = await response.json();
                    const result = data && data.found !== false ? data : null;
                    itemInfoCache.set(key, result);
                    return result;
                } catch {
                    return null;
                }
            }

            /* ----- Lô & hạn sử dụng (FEFO) ----- */

            function lotHint(row) {
                return row.querySelector('[data-lot-hint]');
            }

            function setLotVisibility(row) {
                const cell = row.querySelector('[data-lot-cell]');
                if (!cell) return;
                const tracked = isLotTracked(row);
                cell.classList.toggle('d-none', !tracked);

                const lotNumber = row.querySelector('[data-lot-number]');
                if (lotNumber) {
                    lotNumber.required = tracked && lotMode === 'receipt';
                }
                if (!tracked) {
                    clearLot(row);
                }
            }

            function clearLot(row) {
                const select = row.querySelector('[data-lot-select]');
                if (select) {
                    select.value = '';
                    select.dataset.selectedLot = '';
                }
                const lotNumber = row.querySelector('[data-lot-number]');
                if (lotNumber) lotNumber.value = '';
                const expiry = row.querySelector('[data-lot-expiry]');
                if (expiry) expiry.value = '';
                const hint = lotHint(row);
                if (hint) {
                    hint.textContent = '';
                    hint.className = 'lot-hint small';
                }
            }

            function buildLotOptions(row, lots) {
                const select = row.querySelector('[data-lot-select]');
                if (!select) return;

                const desired = select.value || select.dataset.selectedLot || '';
                select.replaceChildren(new Option('— Chọn lô —', ''));
                lots.forEach((lot) => {
                    const label = `${lot.lotNumber} · HSD ${lot.expiryText} · còn ${numberFormat.format(parseNumber(lot.quantity))}`
                        + (lot.isExpired ? ' · QUÁ HẠN' : '');
                    const option = new Option(label, String(lot.lotId));
                    option.dataset.lotNumber = lot.lotNumber;
                    option.dataset.expiryText = lot.expiryText;
                    option.dataset.quantity = String(lot.quantity);
                    option.dataset.expired = lot.isExpired ? 'true' : 'false';
                    option.dataset.expiringSoon = lot.isExpiringSoon ? 'true' : 'false';
                    select.add(option);
                });

                const hasDesired = lots.some((lot) => String(lot.lotId) === desired);
                // FEFO: API đã sắp xếp hạn dùng sớm nhất trước; mặc định chọn lô đầu tiên.
                select.value = hasDesired ? desired : (lots[0] ? String(lots[0].lotId) : '');
                select.dataset.selectedLot = '';
            }

            function updateLotHint(row) {
                const hint = lotHint(row);
                if (!hint) return;
                hint.className = 'lot-hint small';

                if (!isLotTracked(row) || lotMode === 'none') {
                    hint.textContent = '';
                    return;
                }

                if (lotMode === 'receipt') {
                    hint.classList.add('text-muted');
                    hint.textContent = 'Số lô bắt buộc; hạn dùng có thể để trống.';
                    return;
                }

                const select = row.querySelector('[data-lot-select]');
                const option = select?.selectedOptions?.[0];
                if (!select || !option || !option.value) {
                    hint.classList.add('text-danger');
                    hint.textContent = 'Chưa có lô khả dụng trong kho — kiểm tra nhập kho trước.';
                    return;
                }

                const lotQuantity = parseNumber(option.dataset.quantity);
                const requested = parseNumber(row.querySelector('[data-qty]')?.value);
                const expiryText = option.dataset.expiryText || '';
                const lotNumber = option.dataset.lotNumber || '';

                if (option.dataset.expired === 'true') {
                    hint.classList.add('text-danger');
                    hint.innerHTML = `<i class="bi bi-exclamation-triangle me-1"></i>Lô ${escapeHtml(lotNumber)} đã quá hạn ${escapeHtml(expiryText)} — vẫn cho xuất, chỉ cảnh báo.`;
                } else if (requested > lotQuantity) {
                    hint.classList.add('text-danger');
                    hint.textContent = `Vượt tồn lô: chỉ còn ${numberFormat.format(lotQuantity)}.`;
                } else if (option.dataset.expiringSoon === 'true') {
                    hint.classList.add('text-warning');
                    hint.textContent = `HSD ${expiryText} · sắp hết hạn · còn ${numberFormat.format(lotQuantity)}.`;
                } else {
                    hint.classList.add('text-muted');
                    hint.textContent = `HSD ${expiryText} · còn ${numberFormat.format(lotQuantity)}.`;
                }
            }

            async function refreshLots(row) {
                if (lotMode === 'none') return;
                setLotVisibility(row);
                if (!isLotTracked(row)) return;

                const itemId = Number.parseInt(row.querySelector('[data-item-select]')?.value, 10) || 0;
                const stockId = warehouseId();
                if (!itemId) {
                    return;
                }

                if (lotMode === 'receipt') {
                    updateLotHint(row);
                    return;
                }

                if (!stockId || !lotsUrl) {
                    updateLotHint(row);
                    return;
                }

                const key = `${stockId}|${itemId}`;
                let lots = lotCache.get(key);
                if (!lots) {
                    try {
                        const response = await fetch(`${lotsUrl}?itemId=${itemId}&warehouseId=${stockId}`, {
                            headers: { 'Accept': 'application/json' }
                        });
                        const data = response.ok ? await response.json() : { lots: [] };
                        lots = Array.isArray(data.lots) ? data.lots : [];
                    } catch {
                        lots = [];
                    }
                    lotCache.set(key, lots);
                }

                buildLotOptions(row, lots);
                updateLotHint(row);
            }

            async function recalcRow(row) {
                const itemId = Number.parseInt(row.querySelector('[data-item-select]')?.value, 10) || 0;
                const quantity = parseNumber(row.querySelector('[data-qty]')?.value);
                const scrap = parseNumber(row.querySelector('[data-scrap]')?.value);
                const effective = mode === 'bom' ? quantity * (1 + scrap / 100) : quantity;

                const effectiveHolder = row.querySelector('[data-effective]');
                if (effectiveHolder) {
                    effectiveHolder.textContent = itemId ? numberFormat.format(effective) : '—';
                }

                let unitCost = 0;
                const costInput = row.querySelector('[data-unit-cost-input]');
                if (costInput) {
                    unitCost = parseNumber(costInput.value);
                }

                if (itemId && itemInfoUrl) {
                    const info = await getItemInfo(itemId, warehouseId());
                    if (info) {
                        const averageQuantity = parseNumber(info.averageQuantity);
                        const defaultCost = useAverageCost && averageQuantity > 0
                            ? parseNumber(info.averageCost)
                            : parseNumber(info.standardCost);

                        if (costInput) {
                            costInput.readOnly = useAverageCost;
                            if (useAverageCost || costInput.dataset.autofilled === 'true' || unitCost <= 0) {
                                unitCost = defaultCost;
                                costInput.value = unitCost;
                                costInput.dataset.autofilled = 'true';
                            }
                        } else {
                            unitCost = defaultCost;
                        }
                        const costHolder = row.querySelector('[data-unit-cost]');
                        if (costHolder) costHolder.textContent = unitCost ? moneyFormat.format(unitCost) : '—';
                        const unitHint = row.querySelector('[data-unit-hint]');
                        if (unitHint) unitHint.textContent = info.unit ?? '';
                    }
                } else {
                    const costHolder = row.querySelector('[data-unit-cost]');
                    if (costHolder) costHolder.textContent = unitCost ? moneyFormat.format(unitCost) : '—';
                }

                const amountHolder = row.querySelector('[data-amount]');
                if (amountHolder) {
                    amountHolder.textContent = itemId
                        ? `${moneyFormat.format(Math.round(effective * unitCost))} đ`
                        : '—';
                }

                await refreshLots(row);
                await updateAvailability(row);
            }

            const recalcAll = debounce(async () => {
                await Promise.all(rows().map((row) => recalcRow(row)));
                updateTotal();
            }, 120);

            function addRow() {
                const html = template.innerHTML.replace(/__index__/g, String(rowSequence));
                const wrapper = document.createElement('tbody');
                wrapper.innerHTML = html.trim();
                const newRow = wrapper.firstElementChild;
                if (!newRow) return null;
                tbody.appendChild(newRow);
                rowSequence++;
                reindex();
                recalcRow(newRow).then(updateTotal);
                return newRow;
            }

            addButton?.addEventListener('click', () => {
                const row = addRow();
                row?.querySelector('[data-item-select]')?.focus();
            });

            /* ----- Quét QR / mã vạch để thêm dòng ----- */
            const scanBar = container.querySelector('[data-scan-bar]');
            const scanInput = scanBar?.querySelector('[data-scan-input]');
            const scanFeedback = scanBar?.querySelector('[data-scan-feedback]');
            const scanUrl = scanBar?.getAttribute('data-scan-url');
            let scanBusy = false;

            function setScanFeedback(message, state) {
                if (!scanFeedback) return;
                scanFeedback.className = `scan-feedback ${state || ''}`.trim();
                scanFeedback.replaceChildren();

                const icon = document.createElement('i');
                icon.className = state === 'error'
                    ? 'bi bi-exclamation-circle me-1'
                    : state === 'success'
                        ? 'bi bi-check-circle me-1'
                        : 'bi bi-info-circle me-1';
                scanFeedback.append(icon, document.createTextNode(message));
            }

            async function handleScan(rawCode) {
                if (!scanUrl || scanBusy) return;
                const code = String(rawCode ?? '').trim();
                if (!code) return;

                scanBusy = true;
                setScanFeedback('Đang tìm vật tư...', '');
                try {
                    const response = await fetch(`${scanUrl}?code=${encodeURIComponent(code)}`, {
                        headers: { 'Accept': 'application/json' }
                    });
                    const data = response.ok ? await response.json() : null;
                    if (!data || !data.found) {
                        setScanFeedback(`Không tìm thấy vật tư với mã "${code}".`, 'error');
                        scanInput?.select();
                        return;
                    }

                    let row = rows().find((candidate) =>
                        Number.parseInt(candidate.querySelector('[data-item-select]')?.value, 10) === Number(data.itemId));
                    if (!row) {
                        row = rows().find((candidate) =>
                            !Number.parseInt(candidate.querySelector('[data-item-select]')?.value, 10)) || addRow();
                    }
                    if (!row) {
                        setScanFeedback('Không thêm được dòng mới.', 'error');
                        return;
                    }

                    const select = row.querySelector('[data-item-select]');
                    if (select) {
                        select.value = String(data.itemId);
                    }
                    const costInput = row.querySelector('[data-unit-cost-input]');
                    if (costInput && !costInput.value) {
                        costInput.dataset.autofilled = 'true';
                    }

                    await recalcRow(row);
                    updateTotal();

                    const quantityInput = row.querySelector('[data-qty]');
                    quantityInput?.focus();
                    quantityInput?.select();
                    setScanFeedback(
                        `Đã chọn ${data.name} (${data.code}) · tổng tồn ${numberFormat.format(parseNumber(data.totalQuantity))} ${data.unit}.`,
                        'success');
                    if (scanInput) scanInput.value = '';
                } catch {
                    setScanFeedback('Không kết nối được máy chủ để tra mã.', 'error');
                } finally {
                    scanBusy = false;
                }
            }

            scanInput?.addEventListener('keydown', (event) => {
                if (event.key !== 'Enter') return;
                event.preventDefault();
                handleScan(scanInput.value);
            });

            scanBar?.querySelector('[data-scan-camera]')?.addEventListener('click', () => {
                if (window.erpBarcodeScanner) {
                    window.erpBarcodeScanner.open(handleScan);
                } else {
                    setScanFeedback('Trình duyệt không hỗ trợ camera; hãy nhập mã bên cạnh.', 'error');
                    scanInput?.focus();
                }
            });

            container.addEventListener('click', (event) => {
                const removeButton = event.target.closest('[data-line-remove]');
                if (!removeButton) return;
                const row = removeButton.closest('[data-line]');
                if (!row) return;
                row.remove();
                reindex();
                recalcAll();
            });

            container.addEventListener('change', (event) => {
                const target = event.target;
                if (target.matches('[data-item-select]')) {
                    const row = target.closest('[data-line]');
                    const costInput = row?.querySelector('[data-unit-cost-input]');
                    if (costInput) {
                        costInput.value = '';
                        costInput.dataset.autofilled = 'true';
                    }
                    // Đổi vật tư thì bỏ lô đang chọn để tránh gán nhầm lô của vật tư cũ.
                    if (row) {
                        const lotSelect = row.querySelector('[data-lot-select]');
                        if (lotSelect) {
                            lotSelect.value = '';
                            lotSelect.dataset.selectedLot = '';
                        }
                        const lotNumber = row.querySelector('[data-lot-number]');
                        if (lotNumber) lotNumber.value = '';
                        const expiry = row.querySelector('[data-lot-expiry]');
                        if (expiry) expiry.value = '';
                    }
                    recalcAll();
                } else if (target.matches('[data-warehouse-select]')) {
                    availabilityCache.clear();
                    lotCache.clear();
                    recalcAll();
                } else if (target.matches('[data-lot-select]')) {
                    updateLotHint(target.closest('[data-line]'));
                } else if (target.matches('[data-qty], [data-scrap], [data-unit-cost-input]')) {
                    recalcAll();
                }
            });

            // Ô chọn kho nằm ngoài vùng dòng chi tiết, cần lắng nghe riêng để
            // làm mới tồn khả dụng và danh sách lô khi người dùng đổi kho.
            document.querySelectorAll('[data-warehouse-select]').forEach((select) => {
                select.addEventListener('change', () => {
                    availabilityCache.clear();
                    lotCache.clear();
                    recalcAll();
                });
            });

            container.addEventListener('input', (event) => {
                if (event.target.matches('[data-unit-cost-input]')) {
                    event.target.dataset.autofilled = 'false';
                }
                if (event.target.matches('[data-qty], [data-scrap], [data-unit-cost-input]')) {
                    recalcAll();
                }
            });

            reindex();
            Promise.all(rows().map((row) => recalcRow(row))).then(updateTotal);
        });
    }

    window.erpLineEditor = { init: initLineEditors };
})();
