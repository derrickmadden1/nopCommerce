(function () {
    const azureUrl = 'https://rcsfunctions.azurewebsites.net/api/PageHit?code=AfDAxdaDaTzYTAcdANjcHu7mNH09dOsFTHKpt0bKi4pjo4mHJF/f6Q==';
    let hitSent = false;

    function sendHit(ip, city) {
        if (hitSent) return;
        hitSent = true;

        // Skip sending telemetry in local/development environments to avoid CORS errors on localhost
        if (window.location.hostname === 'localhost' || window.location.hostname === '127.0.0.1' || window.location.hostname === '[::1]') {
            return;
        }

        const payload = JSON.stringify({
            ip: ip || '',
            city: city || '',
            path: window.location.pathname
        });

        if (typeof fetch === 'function') {
            fetch(azureUrl, {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json'
                },
                body: payload,
                keepalive: true
            }).catch(function () {
                // Ignore network errors on send
            });
        } else if (navigator.sendBeacon) {
            const blob = new Blob([payload], { type: 'application/json' });
            navigator.sendBeacon(azureUrl, blob);
        } else if (typeof $ !== 'undefined' && $.ajax) {
            $.ajax({
                url: azureUrl,
                type: 'POST',
                contentType: 'application/json',
                data: payload
            });
        }
    }

    function logPageHit() {
        if (window.location.hostname === 'localhost' || window.location.hostname === '127.0.0.1' || window.location.hostname === '[::1]') {
            return;
        }

        // Retrieve visitor location populated by Cloudflare headers on the server
        const ipMeta = document.querySelector('meta[name="cf-visitor-ip"]');
        const cityMeta = document.querySelector('meta[name="cf-visitor-city"]');

        const ip = ipMeta ? (ipMeta.getAttribute('content') || '') : '';
        const city = cityMeta ? (cityMeta.getAttribute('content') || '') : '';

        sendHit(ip, city);
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', logPageHit);
    } else {
        logPageHit();
    }
})();