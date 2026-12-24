// Save each completed hand to IndexedDB while the page is still open.
mergeInto(LibraryManager.library, {
    // iOS treats ordinary Web Audio as ringer-sensitive ambient sound.
    // Use the media route, leaving the actual media volume entirely to iOS.
    HoldemGameAudio__deps: ['$WEBAudio'],
    HoldemGameAudio: function (enabled) {
        var active = Module.holdemGameAudio;
        if (!enabled) {
            if (active) active.dispose();
            return;
        }
        if (active) return;
        if (!/iPhone|iPad|iPod/i.test(navigator.userAgent || '') &&
            !(/Mac/i.test(navigator.platform || '') && navigator.maxTouchPoints > 1)) return;

        var previous = null;
        function route(play) {
            // Older Safari and some embedded views lack AudioSession or
            // reject changes. Keep Unity's normal playback available there.
            try {
                var session = navigator.audioSession;
                if (!session) return;
                if (play && session.type !== 'playback') {
                    var old = session.type;
                    session.type = 'playback';
                    previous = old;
                } else if (!play && previous !== null) {
                    if (session.type === 'playback') session.type = previous;
                    previous = null;
                }
            } catch (_) {}
        }
        function wake() {
            if (document.hidden) { route(false); return; }
            route(true);
            // Reuse the context holding Unity's clips. Safari can defer
            // activation until touchend or interrupt it while switching tabs.
            var ctx = WEBAudio.audioContext;
            if (!ctx || ctx.state === 'closed') return;
            if (ctx.state === 'running') {
                // Unity queues all cues until its state callback has run.
                if (WEBAudio.contextIsRunning === false && typeof ctx.onstatechange === 'function')
                    ctx.onstatechange();
            } else if (ctx.state === 'suspended' || ctx.state === 'interrupted') {
                try { ctx.resume().catch(function () {}); } catch (_) {}
            }
        }
        var events = ['touchend', 'click', 'pageshow', 'focus'];
        var options = { capture: true, passive: true };
        events.forEach(function (name) { window.addEventListener(name, wake, options); });
        document.addEventListener('visibilitychange', wake);
        Module.holdemGameAudio = {
            dispose: function () {
                events.forEach(function (name) { window.removeEventListener(name, wake, options); });
                document.removeEventListener('visibilitychange', wake);
                route(false);
                Module.holdemGameAudio = null;
            }
        };
        // Let Unity finish its initial state transition before attempting
        // recovery on a later gesture or return to the foreground.
        route(!document.hidden);
    },

    // The boot page resolves the device preference before Unity decides
    // whether an invitation needs the initial nickname dialog.
    HoldemDeviceName: function () {
        var value = Module.holdemPlayerName && Module.holdemPlayerName.name;
        if (!value) return 0;
        var size = lengthBytesUTF8(value) + 1, output = _malloc(size);
        stringToUTF8(value, output, size);
        return output;
    },
    HoldemStoreName: function (value, seed) {
        if (!Module.holdemPlayerName) return;
        Module.holdemPlayerName.write(UTF8ToString(value), !!seed).then(function (ok) {
            if (!ok) SendMessage('Practice', 'NameShareFailed', '');
        });
    },
    // Only the first unsaved preference uses this classification. In particular
    // iPadOS desktop mode and Android tablet browsers must keep privacy enabled.
    HoldemPhone: function () {
        var ua = navigator.userAgent || "", hints = navigator.userAgentData;
        if (/ipad|tablet|kindle|silk/i.test(ua) ||
            (/mac/i.test(navigator.platform || "") && navigator.maxTouchPoints > 1)) return 0;
        if (/iphone|ipod|windows phone/i.test(ua)) return 1;
        if (/android/i.test(ua)) return (/mobile/i.test(ua) || (hints && hints.mobile)) ? 1 : 0;
        return hints && hints.mobile ? 1 : 0;
    },
    // Browser identity, not canvas dimensions or touch support alone, selects the desktop entry.
    HoldemCanDownloadPC: function () {
        var ua = navigator.userAgent || "";
        var data = navigator.userAgentData;
        var platform = (data && data.platform) || navigator.platform || "";
        if ((data && data.mobile) || /android|iphone|ipad|ipod|mobile|tablet|kindle|silk|windows phone/i.test(platform + " " + ua)) return 0;
        if (/mac/i.test(platform) && navigator.maxTouchPoints > 1) return 0;
        return /win|mac|linux|x11|chrome os|cros/i.test(platform || ua) ? 1 : 0;
    },

    // The anchor is transient and same-origin. Never put an invite, query or the ZIP in the Unity heap.
    HoldemDownloadPC: function (value) {
        var a;
        try {
            var version = UTF8ToString(value);
            if (!/^\d+\.\d+\.\d+$/.test(version) || !/^https?:$/.test(location.protocol)) return 0;
            var filename = "HoldemPractice-" + version + "-Windows-x64.zip";
            var url = new URL("./downloads/" + filename, location.href);
            if (url.origin !== location.origin || url.username || url.password) return 0;
            var now = performance.now();
            if (now < (Module.holdemDownloadAfter || 0)) return -1;
            a = document.createElement("a");
            a.href = url.href;
            a.download = filename;
            a.referrerPolicy = "no-referrer";
            a.style.display = "none";
            document.body.appendChild(a);
            a.click();
            Module.holdemDownloadAfter = now + 2000;
            return 1;
        } catch (_) { return 0; }
        finally { if (a && a.parentNode) a.parentNode.removeChild(a); }
    },

    HoldemFlushStorage: function () {
        if (Module.holdemSaving) {
            Module.holdemPending = true;
            return;
        }
        function save() {
            Module.holdemSaving = true;
            Module.holdemPending = false;
            FS.syncfs(false, function (error) {
                Module.holdemSaving = false;
                if (error) {
                    SendMessage('Practice', 'StorageFailed', String(error));
                } else if (Module.holdemPending) {
                    save();
                }
            });
        }
        save();
    },

    // CSS viewport units matter for touch targets on high-density mobile screens.
    HoldemPixelRatio: function () {
        var canvas = Module.canvas;
        return canvas.clientWidth ? canvas.width / canvas.clientWidth : 1;
    }
});
