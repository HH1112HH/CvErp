(function () {
    'use strict';

    function initBarcodeScanner() {
        const modalElement = document.getElementById('barcodeScanModal');
        if (!modalElement || !window.bootstrap?.Modal) return;

        const modal = new window.bootstrap.Modal(modalElement);
        const video = document.getElementById('barcodeVideo');
        const placeholder = document.getElementById('barcodeCameraPlaceholder');
        const status = document.getElementById('barcodeCameraStatus');
        const manualInput = document.getElementById('barcodeManualInput');
        const manualSubmit = document.getElementById('barcodeManualSubmit');
        let stream = null;
        let detector = null;
        let detectTimer = null;
        let callback = null;
        let handled = false;
        let session = 0;

        function setStatus(message, kind) {
            if (!status) return;
            status.className = `scan-feedback mt-2 ${kind || ''}`.trim();
            status.replaceChildren();

            const icon = document.createElement('i');
            icon.className = kind === 'error'
                ? 'bi bi-exclamation-circle me-1'
                : kind === 'success'
                    ? 'bi bi-check-circle me-1'
                    : 'bi bi-info-circle me-1';
            status.append(icon, document.createTextNode(message));
        }

        function setPlaceholder(title, detail) {
            if (!placeholder) return;
            const strong = placeholder.querySelector('strong');
            const span = placeholder.querySelector('span');
            if (strong) strong.textContent = title;
            if (span) span.textContent = detail;
        }

        function stopCamera() {
            if (detectTimer) {
                window.clearInterval(detectTimer);
                detectTimer = null;
            }
            if (stream) {
                stream.getTracks().forEach((track) => track.stop());
                stream = null;
            }
            if (video) {
                video.srcObject = null;
            }
            detector = null;
        }

        function accept(code) {
            const value = String(code ?? '').trim();
            if (!value || handled) return;
            handled = true;

            const activeCallback = callback;
            callback = null;
            stopCamera();
            modal.hide();
            if (activeCallback) activeCallback(value);
        }

        async function startCamera(currentSession) {
            if (!navigator.mediaDevices?.getUserMedia) {
                setPlaceholder('Camera không khả dụng', 'Trình duyệt không hỗ trợ camera. Nhập mã bên dưới.');
                setStatus('Nhập mã vật tư hoặc dùng súng quét mã.', '');
                return;
            }

            if (!('BarcodeDetector' in window) || typeof window.BarcodeDetector.getSupportedFormats !== 'function') {
                setPlaceholder('Camera không khả dụng', 'Trình duyệt chưa hỗ trợ BarcodeDetector. Nhập mã bên dưới.');
                setStatus('Nhập mã vật tư hoặc dùng súng quét mã.', '');
                return;
            }

            try {
                const formats = await window.BarcodeDetector.getSupportedFormats();
                if (!formats.includes('qr_code')) {
                    setPlaceholder('Camera không khả dụng', 'Trình duyệt không đọc được QR. Nhập mã bên dưới.');
                    setStatus('Nhập mã vật tư hoặc dùng súng quét mã.', '');
                    return;
                }

                stream = await navigator.mediaDevices.getUserMedia({
                    video: { facingMode: { ideal: 'environment' } },
                    audio: false
                });
                if (currentSession !== session) {
                    stream.getTracks().forEach((track) => track.stop());
                    stream = null;
                    return;
                }
                if (video) {
                    video.srcObject = stream;
                    await video.play();
                }
                placeholder?.classList.add('d-none');
                detector = new window.BarcodeDetector({ formats: ['qr_code'] });
                setStatus('Đưa mã QR vào khung hình...', '');

                detectTimer = window.setInterval(async () => {
                    if (!detector || !video || !video.videoWidth || handled) return;
                    try {
                        const results = await detector.detect(video);
                        if (results.length > 0 && results[0].rawValue) {
                            accept(results[0].rawValue);
                        }
                    } catch {
                        // Bỏ qua frame lỗi, thử lại ở nhịp sau.
                    }
                }, 350);
            } catch {
                placeholder?.classList.remove('d-none');
                setPlaceholder('Không mở được camera', 'Kiểm tra quyền truy cập camera hoặc nhập mã bên dưới.');
                setStatus('Không mở được camera. Nhập mã vật tư để tiếp tục.', 'error');
            }
        }

        function open(activeCallback) {
            session++;
            const currentSession = session;
            callback = activeCallback;
            handled = false;
            if (manualInput) manualInput.value = '';
            placeholder?.classList.remove('d-none');
            setPlaceholder('Đang mở camera...', 'Đưa mã QR vào khung hình.');
            if (video) video.srcObject = null;
            setStatus('Đang mở camera...', '');
            modal.show();

            window.setTimeout(() => {
                if (currentSession !== session) return;
                manualInput?.focus();
                startCamera(currentSession);
            }, 250);
        }

        window.erpBarcodeScanner = { open };

        modalElement.addEventListener('hidden.bs.modal', () => {
            session++;
            stopCamera();
            callback = null;
            handled = false;
        });

        manualSubmit?.addEventListener('click', () => accept(manualInput?.value));
        manualInput?.addEventListener('keydown', (event) => {
            if (event.key !== 'Enter') return;
            event.preventDefault();
            accept(manualInput.value);
        });
    }

    window.erpBarcodeScannerInit = initBarcodeScanner;
})();
