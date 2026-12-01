(function () {
    'use strict';

    function init() {
        window.erpShell?.init();
        window.erpNotifications?.init();
        window.erpBarcodeScannerInit?.();
        window.erpLineEditor?.init();
        window.erpBomPreview?.init();
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();
