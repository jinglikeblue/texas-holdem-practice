// WebGL uses the browser's WebSocket and native input keyboard, never a background thread.
mergeInto(LibraryManager.library, {
  // Honor changes to the browser's accessibility preference during play.
  HoldemReducedMotion: function () {
    return typeof window !== 'undefined' && window.matchMedia &&
      window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 1 : 0;
  },
  // The tab title works on plain LAN HTTP too. Only the settings button may ask
  // for permission, and a browser without desktop notifications keeps the title.
  HoldemCanAskNotifications: function () {
    return window.isSecureContext && window.Notification &&
      !/Android|iPhone|iPad|iPod/.test(navigator.userAgent) &&
      Notification.permission === 'default' && typeof Notification.requestPermission === 'function' ? 1 : 0;
  },
  HoldemAskNotifications: function () {
    function finish(result) {
      if (Module.holdemTurns) SendMessage('Practice', 'NotificationPermission', result);
    }
    try {
      Notification.requestPermission().then(finish, function () { finish('denied'); });
    } catch (e) { finish('denied'); }
  },
  HoldemTurnAlerts: function (enabled, soloReady) {
    var turns = Module.holdemTurns;
    if (enabled < 0) {
      if (turns) turns.dispose();
      Module.holdemTurns = null;
      return;
    }
    if (!turns) {
      turns = Module.holdemTurns = {};
      var title = null, notification = null, notified = '', timer;
      function clear() {
        if (title !== null) document.title = title;
        title = null;
        if (notification) notification.close();
        notification = null;
      }
      function refresh() {
        clearTimeout(timer);
        var link = Module.pokerLink;
        var key = turns.solo ? 'solo' : (link && !link.closed && link.turn) || '';
        // A reconnect can resume the very same decision. Only solo reuses its key.
        if (!turns.solo && notified === 'solo') notified = '';
        if (!turns.enabled || !key || (!document.hidden && document.hasFocus())) { clear(); return; }
        if (!turns.solo) {
          var delay = link.readyAt - performance.now();
          if (link.submitting || delay > 0) {
            clear();
            if (!link.submitting) timer = setTimeout(refresh, delay);
            return;
          }
        }
        if (title === null) {
          title = document.title;
          document.title = '🔔 轮到你行动 · ' + title;
        }
        // Repeated states, focus changes and browser wake events belong to the same decision.
        if (notified === key || !window.isSecureContext || !window.Notification || Notification.permission !== 'granted') return;
        notified = key;
        try {
          if (notification) notification.close();
          notification = new Notification('轮到你行动', {
            body: '德州扑克练习室', icon: 'Build/holdem-icon.png', silent: true
          });
          notification.onclick = function () { window.focus(); };
        } catch (e) { /* Some mobile browsers expose Notification but reject its constructor. */ }
      }
      turns.refresh = refresh;
      document.addEventListener('visibilitychange', refresh);
      window.addEventListener('focus', refresh);
      window.addEventListener('blur', refresh);
      turns.dispose = function () {
        clearTimeout(timer);
        document.removeEventListener('visibilitychange', refresh);
        window.removeEventListener('focus', refresh);
        window.removeEventListener('blur', refresh);
        clear();
      };
    }
    turns.enabled = enabled;
    turns.solo = soloReady;
    turns.refresh();
  },
  // Keep real hover separate from the click a browser synthesizes after touch.
  // Coordinates are normalized to the rendered canvas (including high-DPI displays).
  HoldemPocketPointer: function (outX, outY) {
    var p = Module.holdemPeek;
    if (!p) {
      var canvas = Module.canvas;
      p = Module.holdemPeek = { mode:0, id:-1, x:0, y:0 };
      function reset() { p.mode = 0; p.id = -1; }
      function position(e) {
        var r = canvas.getBoundingClientRect();
        p.x = (e.clientX - r.left) / r.width;
        p.y = (e.clientY - r.top) / r.height;
      }
      canvas.addEventListener('pointerdown', function (e) {
        if (!e.isPrimary) { reset(); return; }
        position(e);
        if (e.pointerType === 'mouse') p.mode = 1;
        else { p.id = e.pointerId; p.mode = 2; }
      });
      canvas.addEventListener('pointermove', function (e) {
        if (e.pointerType === 'mouse' && p.id === -1) { position(e); p.mode = 1; }
        else if (e.pointerId === p.id) position(e);
      });
      window.addEventListener('pointerup', function (e) {
        if (e.pointerId === p.id) reset();
      }, true);
      canvas.addEventListener('pointerleave', reset);
      window.addEventListener('pointercancel', reset, true);
      window.addEventListener('blur', reset);
      document.addEventListener('visibilitychange', reset);
    }
    HEAPF32[outX >> 2] = p.x;
    HEAPF32[outY >> 2] = p.y;
    var mode = p.mode;
    if (mode === 2) p.mode = 3;
    return mode;
  },
  HoldemConnect: function (address, greeting) {
    var previous = Module.pokerLink;
    if (previous && previous.stop) previous.stop();
    var link = { messages: [], arrival: [], closed: false };
    // A background tab can receive several seconds of snapshots before Unity
    // renders again. Preserve the remaining turn and absence clocks on wake.
    link.take = function () {
      var raw = link.messages.shift(), arrival = link.arrival.shift();
      if (arrival == null) return raw;
      var delay = Math.floor(performance.now() - arrival);
      if (delay < 16) return raw;
      var m = JSON.parse(raw);
      if (m.HasHand) m.AgeMs = Math.min(2147483647, (m.AgeMs || 0) + delay);
      if (m.AwayRemainingMs > 0) m.AwayRemainingMs = Math.max(0, m.AwayRemainingMs - delay);
      if (m.ActingVisit > 0) {
        var wait = m.TurnDelayMs || 0;
        m.TurnMs = Math.min(2147483647, (m.TurnMs || 0) + Math.max(0, delay - wait));
        m.TurnDelayMs = Math.max(0, wait - delay);
      }
      return JSON.stringify(m);
    };
    Module.pokerLink = link;
    try {
      var endpoint = UTF8ToString(address);
      var ws = link.ws = new WebSocket(endpoint);
      var hello = UTF8ToString(greeting);
      var request = JSON.parse(hello);
      var ping = JSON.stringify({ Protocol: request.Protocol, Op: 'ping' });
      var timer, lastTick = 0, unanswered = 0, lastState = null;
      // Measurement is local to this WebSocket. The directory, leaderboard and
      // web sharing probes must never populate the game header.
      var game = request.Op === 'create' || request.Op === 'join' || request.Op === 'resume' ||
          request.Op === 'quickSit' || request.Op === 'quickWatch';
      var admitted = false, sequence = 0, pending = '', sentAt = 0, arrivedAt = 0, sample = -1;
      var lastWake = -1000;
      var tagged = false, outstanding = 0, unique = false;
      function forget() { pending = ''; sample = -1; }
      function reply(id, received) {
        if (id) {
          if (id !== pending) return;
          tagged = true;
          outstanding = 0;
        } else {
          // Old room services send bare pongs. Drain overlapping or stale
          // replies without ever matching them to the latest probe.
          if (tagged || !outstanding || --outstanding || !unique) return;
        }
        if (!pending) return;
        pending = '';
        arrivedAt = received;
        var elapsed = received - sentAt;
        sample = !document.hidden && elapsed >= 0 && elapsed < 3000 ? elapsed : -1;
      }
      link.rtt = function () {
        if (link.closed || !admitted || document.hidden) return -1;
        var now = performance.now();
        return (pending && now - sentAt >= 3000) || now - arrivedAt >= 15000 ? -1 : sample;
      };

      // The browser may suspend Unity's frame loop while the WebSocket is still healthy.
      // Only count unanswered probes in uninterrupted foreground time.
      function beat(fresh) {
        if (link.closed || ws.readyState !== 1) return;
        var now = performance.now();
        if (fresh || document.hidden || now - lastTick > 12000) {
          unanswered = 0;
          forget();
        }
        lastTick = now;
        if (unanswered && now - unanswered > 15000) { link.stop(); return; }
        if (!unanswered) unanswered = now;
        var packet = ping;
        if (game) {
          if (!tagged) unique = ++outstanding === 1;
          if (admitted && !document.hidden) {
            if (pending && now - sentAt >= 3000) sample = -1;
            pending = String(++sequence);
            packet = JSON.stringify({ Protocol: request.Protocol, Op: 'ping', Id: pending });
            sentAt = performance.now();
          }
        }
        try { ws.send(packet); } catch (e) { link.stop(); }
      }
      function wake(event) {
        if (link.closed) return;
        // Visibility, pageshow and focus may describe one return to the tab.
        var now = performance.now();
        if (event && !document.hidden && now - lastWake < 200) return;
        lastWake = document.hidden ? -1000 : now;
        clearInterval(timer);
        beat(true);
        if (!link.closed) timer = setInterval(function () { beat(false); }, 6000);
      }
      // A hidden tab may receive a full hand while Unity renders no frames.
      // Track only the current decision and its server unlock time, never the cards.
      function updateTurn(packet) {
        var frame = packet.Frame;
        var mine = packet.Protocol === request.Protocol && packet.HasHand && !packet.Watching &&
          packet.YouVisit > 0 && packet.ActingVisit === packet.YouVisit &&
          frame && frame.Actor === 0 && !frame.Settled && !frame.Spectating &&
          Array.isArray(packet.Members) && packet.Members.some(function (m) {
            return m && m.Visit === packet.YouVisit && m.Connected && !m.Away && !m.Left && !m.Out;
          });
        var key = mine ? packet.HandKey + '/' + packet.TurnId : '';
        var ready = performance.now() + (packet.TurnDelayMs || 0);
        link.readyAt = key && link.turn === key ? Math.min(link.readyAt, ready) : ready;
        if (link.turn !== key || packet.Earlier) link.submitting = false;
        link.turn = key;
        if (Module.holdemTurns) Module.holdemTurns.refresh();
      }
      link.stop = function () {
        if (link.closed) return;
        link.closed = true;
        if (Module.holdemTurns) Module.holdemTurns.refresh();
        clearInterval(timer);
        document.removeEventListener('visibilitychange', wake);
        window.removeEventListener('pageshow', wake);
        window.removeEventListener('focus', wake);
        window.removeEventListener('online', wake);
        if (ws.readyState < 2) ws.close();
      };
      ws.onopen = function () {
        if (link.closed) return;
        ws.send(hello);
        if (request.Op === 'list' || request.Op === 'quickList') return;
        lastTick = performance.now();
        timer = setInterval(function () { beat(false); }, 6000);
        document.addEventListener('visibilitychange', wake);
        window.addEventListener('pageshow', wake);
        window.addEventListener('focus', wake);
        window.addEventListener('online', wake);
      };
      ws.onmessage = function (e) {
        if (link.closed) return;
        var received = performance.now();
        if (typeof e.data !== 'string' || e.data.length > 2097152) { link.stop(); return; }
        var packet;
        try { packet = JSON.parse(e.data); } catch (err) { link.stop(); return; }
        unanswered = 0;
        // A seat change or resume rotates the token. Record it before Unity
        // processes the queue, even while a background tab isn't rendering.
        if (game && packet.Type === 'welcome' && packet.Protocol === request.Protocol &&
            /^[0-9]{6}$/.test(packet.Code) && /^[0-9a-f]{64}$/i.test(packet.Token)) {
          Module.holdemTab.resume = endpoint + '|' + packet.Code + '|' + packet.Token;
        }
        if (packet.Type === 'pong') {
          if (game && packet.Protocol === request.Protocol) reply(packet.RequestId, received);
          return;
        }
        if (game && !admitted && packet.Protocol === request.Protocol &&
            (packet.Type === 'pending' || packet.Type === 'state')) {
          admitted = true;
          wake();
        }
        // Don't replay expired reactions after a suspended tab wakes. Game states
        // and player actions always get priority in a congested background tab.
        if (packet.Type === 'reaction' && (document.hidden || link.messages.length >= 32)) return;

        // Collapse duplicate lobby snapshots, never distinct actions or a reconnect history.
        var state = packet.Type === 'state';
        if (state || packet.Type === 'removed') updateTurn(packet);
        if (packet.Type === 'error' && link.submitting) {
          link.submitting = false;
          if (Module.holdemTurns) Module.holdemTurns.refresh();
        }
        if (state && lastState && link.messages.length && !lastState.Earlier &&
            lastState.Revision === packet.Revision && lastState.Hand === packet.Hand &&
            !lastState.AwayExpired && lastState.HasHand === packet.HasHand) {
          link.messages.pop(); link.arrival.pop();
        }
        if (state && link.messages.length >= 128) {
          // If a long sleep filled the queue, ask for this seat's complete current
          // hand on the same socket instead of disconnecting and losing its seat.
          link.messages = link.messages.filter(function (raw) {
            var old = JSON.parse(raw);
            return old.Type !== 'state' && old.Type !== 'show';
          });
          link.arrival = link.messages.map(function () { return null; });
          lastState = null;
          if (packet.HasHand && !packet.Earlier) {
            ws.send(JSON.stringify({ Protocol: request.Protocol, Op:'sync' }));
            return;
          }
        }
        if (link.messages.length >= 128) { link.stop(); return; }
        lastState = state ? packet : null;
        link.messages.push(e.data);
        link.arrival.push(state ? received : null);
      };
      ws.onerror = ws.onclose = link.stop;
    } catch (e) { link.closed = true; }
  },
  HoldemRoomRtt: function () {
    var link = Module.pokerLink;
    return link && link.rtt ? link.rtt() : -1;
  },
  HoldemClosed: function () { return !Module.pokerLink || Module.pokerLink.closed ? 1 : 0; },
  HoldemRead: function () {
    var link = Module.pokerLink;
    if (!link || !link.messages.length) return 0;
    var text = link.take(), size = lengthBytesUTF8(text) + 1;
    var result = _malloc(size);
    stringToUTF8(text, result, size);
    return result;
  },
  HoldemSend: function (json) {
    var link = Module.pokerLink;
    if (!link || !link.ws || link.ws.readyState !== 1) return;
    var raw = UTF8ToString(json);
    link.ws.send(raw);
    if (link.turn) {
      var command = JSON.parse(raw);
      if (command.Op === 'act' || (command.Op === 'away' && command.Away)) {
        link.submitting = true;
        if (Module.holdemTurns) Module.holdemTurns.refresh();
      }
    }
  },
  HoldemDisconnect: function (leave, protocol) {
    var link = Module.pokerLink;
    Module.pokerLink = null;
    if (!link || !link.ws) return;
    if (leave && link.ws.readyState === 1) link.ws.send(JSON.stringify({Protocol:protocol,Op:'leave'}));
    link.stop();
  },
  // Fragments stay out of HTTP requests. Consume each invitation once, including
  // a link opened in an existing tab, and leave no secret in the visible URL.
  HoldemWatchInvitation: function () {
    function take() {
      var hash = window.location.hash;
      if (hash.indexOf('#/room/') !== 0 && hash.indexOf('#/table/') !== 0) return '';
      try {
        window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search);
      } catch (e) { /* The client still checks the room and key if history is restricted. */ }
      return hash.length <= 320 ? hash : '#/room/';
    }
    if (!Module.holdemWatchingInvites) {
      Module.holdemWatchingInvites = true;
      window.addEventListener('hashchange', function () {
        var hash = take();
        if (hash) SendMessage('Practice', 'OpenInvitation', hash);
      });
    }
    // A newer link opened while the player was loading takes priority.
    var value = take() || Module.holdemStartupRoom;
    Module.holdemStartupRoom = '';
    if (!value) return 0;
    var size = lengthBytesUTF8(value) + 1, buf = _malloc(size);
    stringToUTF8(value, buf, size);
    return buf;
  },
  // A guest belongs to this tab and service, even after voluntarily leaving
  // a seat. Only the seat's resume token expires on leave.
  HoldemStoreQuickGuest: function (address, guest) {
    Module.holdemTab.guests[UTF8ToString(address)] = UTF8ToString(guest);
  },
  HoldemQuickGuest: function (address) {
    var value = Module.holdemTab.guests[UTF8ToString(address)];
    if (!value) return 0;
    var size = lengthBytesUTF8(value) + 1, buf = _malloc(size);
    stringToUTF8(value, buf, size);
    return buf;
  },
  HoldemForgetRoom: function () {
    Module.holdemTab.resume = '';
  },
  HoldemRestoreRoom: function () {
    var value = Module.holdemTab.resume;
    if (!value) return 0;
    var size = lengthBytesUTF8(value) + 1, buf = _malloc(size);
    stringToUTF8(value, buf, size);
    return buf;
  },
  // Persistent native fields are anchored to the actual Unity control rectangles.
  // Reusing each element on resize keeps mobile focus and Chinese IME composition.
  HoldemKeepFields: function (mode) {
    // The address belongs to the lobby. Modal fields are mounted exclusively,
    // including a field-free page for browsing same-server friend rooms.
    Module.holdemAllowed = [
      [], ['pin'], ['address'], [], ['code','pin'], ['nick'], ['buy']
    ][mode];
    if (typeof window !== 'undefined' && window.holdemFriendBack)
      window.holdemFriendBack(mode === 1 || mode === 3 || mode === 4);
    Module.holdemFormHost = typeof window !== 'undefined' && window.holdemFriendViewport ?
      window.holdemFriendViewport(mode === 1 || mode === 4) : null;
    var fields = Module.holdemFields || {};
    Object.keys(fields).forEach(function (key) {
      if (Module.holdemAllowed.indexOf(key) < 0) {
        fields[key].remove();
        delete fields[key];
      }
    });
  },
  // A slider or BB chip can update the amount without rebuilding the DOM.
  HoldemBuyValue: function (valuePtr) {
    var input = Module.holdemFields && Module.holdemFields.buy;
    if (input) input.value = UTF8ToString(valuePtr);
  },
  HoldemRoomValue: function (keyPtr, valuePtr) {
    var field = Module.holdemFields && Module.holdemFields[UTF8ToString(keyPtr)];
    if (field) field.value = UTF8ToString(valuePtr);
  },
  HoldemPinMask: function (masked) {
    var field = Module.holdemFields && Module.holdemFields.pin;
    if (field) field.type = masked ? 'password' : 'text';
  },
  HoldemRoomField: function (keyPtr, labelPtr, valuePtr, max, x, y, w, h, font, masked) {
    var key = UTF8ToString(keyPtr), label = UTF8ToString(labelPtr), value = UTF8ToString(valuePtr);
    if (!Module.holdemAllowed || Module.holdemAllowed.indexOf(key) < 0) return;
    var fields = Module.holdemFields || (Module.holdemFields = {});
    var digits = key === 'pin' || key === 'code';
    var field = fields[key];
    if (!field) {
      field = document.createElement('input');
      fields[key] = field;
      field.id = 'field-' + key;
      field.setAttribute('aria-label', label);
      // Never convert a room number or PIN to a number: leading zeroes matter.
      field.type = masked ? 'password' : 'text';
      // A nickname's budget counts Chinese characters twice. Preserve the
      // entire edit, including overflow, so Unity can explain the exact cost.
      if (max > 0) field.maxLength = max;
      field.autocomplete = key === 'pin' ? 'new-password' : 'off';
      field.autocapitalize = 'none'; field.spellcheck = false;
      // Preserve invalid decimal text so 40.0 cannot silently become 400.
      field.inputMode = digits || key === 'buy' ? 'numeric' : key === 'address' ? 'url' : 'text';
      field.addEventListener('focus', function () { field.select(); });
      field.addEventListener('compositionstart', function () { field.composing = true; });
      field.addEventListener('compositionend', function () { field.composing = false; changed(); });
      function changed() {
        if (fields[key] !== field || field.composing) return;
        if (key === 'code' && field.previousCode !== field.value && fields.pin)
          fields.pin.value = '';
        if (key === 'code') field.previousCode = field.value;
        SendMessage('Practice', 'RoomFieldChanged', key + '|' + field.value);
      }
      field.addEventListener('input', changed);
      field.addEventListener('keydown', function (e) {
        e.stopPropagation();
        if (fields[key] !== field || e.isComposing || field.composing || e.keyCode === 229) return;
        var naming = key === 'nick' && Module.holdemAllowed.length === 1;
        if (e.key === 'Enter') {
          e.preventDefault();
          if (e.repeat) return;
          if (key === 'code' && /^[0-9]{6}$/.test(field.value) && fields.pin) {
            fields.pin.focus();
            return;
          }
          field.blur();
          if (naming) SendMessage('Practice', 'RoomFieldChanged', 'confirm|');
          else if (key === 'pin') SendMessage('Practice', 'RoomFieldChanged', 'submit|');
        } else if (e.key === 'Escape' && (naming || digits)) {
          e.preventDefault();
          if (!e.repeat) SendMessage('Practice', 'RoomFieldChanged', naming ? 'cancel|' : 'back|');
        }
      });
      field.addEventListener('keyup', function (e) { e.stopPropagation(); });
      (Module.holdemFormHost || document.body).appendChild(field);
    }
    if (field.value !== value && !field.composing) field.value = value;
    if (key === 'code') {
      field.previousCode = value;
      field.placeholder = '请输入 6 位房号';
    }
    if (key === 'pin') {
      field.type = masked ? 'password' : 'text';
      field.placeholder = '请输入 4 位数字口令';
    }
    // The scrollable friend form shares the canvas origin, including after
    // keyboard pan. All other overlays use the viewport origin as before.
    var rect = Module.canvas.getBoundingClientRect(), host = Module.holdemFormHost;
    var left = host ? 0 : rect.left, top = host ? 0 : rect.top;
    field.style.cssText = (host ? 'position:absolute;' : 'position:fixed;') +
        'z-index:10;box-sizing:border-box;background:#194239;color:#fffdf5;' +
        'border:1px solid #487165;outline-color:#8cdbc2;border-radius:9px;padding:0 11px;line-height:1.25;font-family:system-ui,sans-serif;' +
        'left:' + (left+x*rect.width) + 'px;top:' + (top+y*rect.height) + 'px;' +
        'width:' + (w*rect.width) + 'px;height:' + (h*rect.height) + 'px;font-size:' + Math.max(16, font*rect.height) + 'px;' +
        (digits ? 'letter-spacing:.08em;font-weight:600;' : '');
  },
  HoldemNewPin: function () {
    var v = new Uint16Array(1);
    do { window.crypto.getRandomValues(v); } while (v[0] >= 60000);
    return v[0] % 10000;
  },
  // Create the CSV entirely in the player's browser. Include a UTF-8 BOM for Excel.
  HoldemDownloadScores: function (name, csv) {
    var url, link;
    try {
      var blob = new Blob(['\uFEFF', UTF8ToString(csv)], { type:'text/csv;charset=utf-8' });
      url = URL.createObjectURL(blob);
      link = document.createElement('a');
      link.href = url;
      link.download = UTF8ToString(name);
      document.body.appendChild(link);
      link.click();
      return 1;
    } catch (e) { return 0; }
    finally {
      if (link) link.remove();
      if (url) setTimeout(function () { URL.revokeObjectURL(url); }, 30000);
    }
  },
  // Reserve clipboard access at click time. Rendering the full report can span
  // many Unity frames; browsers that need a fresh gesture get an explicit retry.
  HoldemBeginScoreCopy: function () {
    if (Module.closeHoldemPreview) Module.closeHoldemPreview();
    var job = Module.holdemScoreJob = {};
    if (!window.isSecureContext || !navigator.clipboard || !navigator.clipboard.write ||
        typeof ClipboardItem !== 'function') return;
    job.canCopy = true;
    try {
      var image = new Promise(function (ready, cancel) { job.ready = ready; job.cancel = cancel; });
      image.catch(function () {});
      job.result = navigator.clipboard.write([new ClipboardItem({'image/png':image})]).then(
        function () { return true; }, function () { return false; });
    } catch (_) { job.result = null; }
  },
  HoldemCancelScoreCopy: function () {
    var job = Module.holdemScoreJob;
    Module.holdemScoreJob = null;
    if (job && job.cancel) job.cancel(new Error('No image'));
  },
  HoldemDownloadPng: function (name, bytes, count) {
    var src, host;
    try {
      if (count < 32) return 0;
      var job = Module.holdemScoreJob;
      var blob = new Blob([HEAPU8.slice(bytes, bytes + count)], { type: 'image/png' });
      if (job && job.ready) job.ready(blob);
      Module.holdemScoreJob = null;
      src = URL.createObjectURL(blob);
      var link = document.createElement('a');
      link.download = UTF8ToString(name);
      link.href = src;
      var mobile = (typeof window.matchMedia === 'function' && window.matchMedia('(pointer: coarse)').matches) ||
                   /Android|iPhone|iPad|iPod/.test(navigator.userAgent);
      if (!mobile && !job) {
        document.body.appendChild(link);
        link.click(); link.remove();
        setTimeout(function () { URL.revokeObjectURL(src); }, 30000);
        return 1;
      }
      if (Module.closeHoldemPreview) Module.closeHoldemPreview();
      host = document.createElement('div');
      host.id = 'holdem-image-preview';
      host.style.cssText = 'position:fixed;z-index:10000;display:flex;flex-direction:column;box-sizing:border-box;' +
        'font:15px/1.5 system-ui;color:#def3ea;touch-action:auto;' +
        (mobile ? 'inset:0;background:#082720ed;padding:calc(10px + env(safe-area-inset-top)) 12px calc(10px + env(safe-area-inset-bottom));' :
          'left:50%;transform:translateX(-50%);top:12px;width:max-content;max-width:calc(100% - 24px);max-height:91vh;' +
          'border:1px solid #638577;box-shadow:0 6px 20px #001f1955;border-radius:14px;padding:6px 12px;background:#10382f;');
      var tools = document.createElement('div');
      tools.style.cssText = 'display:flex;gap:9px;align-items:center;justify-content:center;flex-wrap:wrap;padding:4px 0';
      var tip = document.createElement('span');
      tip.setAttribute && tip.setAttribute('role','status');
      tip.textContent = job && job.canCopy ? '正在复制完整图片…' : mobile ? '未复制，请长按图片保存' : '未复制，可下载 PNG';
      var control = function (title, action) {
        var button = document.createElement('button');
        button.textContent = title;
        button.style.cssText = 'font:inherit;border:1px solid #739588;background:#14443b;color:white;border-radius:8px;' +
          'min-height:42px;padding:6px 14px;cursor:pointer';
        button.onclick = action;
        return button;
      };
      var timer;
      var dismiss = function () {
        if (!host) return;
        if (timer) clearTimeout(timer);
        host.remove(); host = null;
        URL.revokeObjectURL(src);
        Module.closeHoldemPreview = null;
        if (Module.canvas) Module.canvas.focus();
      };
      var close = control('关闭', dismiss);
      link.textContent = '下载 PNG';
      link.style.cssText = 'display:inline-block;background:#f2d292;color:#112d27;padding:10px 13px;border-radius:8px;text-decoration:none';
      var scroller = document.createElement('div');
      scroller.style.cssText = 'min-height:0;flex:1;overflow:auto;-webkit-overflow-scrolling:touch;touch-action:pan-y pinch-zoom;overscroll-behavior:contain';
      var img = document.createElement('img');
      img.alt = '完整积分长图'; img.src = src;
      img.style.cssText = 'display:block;margin:auto;width:100%;max-width:850px;-webkit-touch-callout:default;user-select:auto;touch-action:auto';
      img.onerror = function () { if (host) tip.textContent = '预览受限，请点下载 PNG'; };
      host.onclick = function (e) { if (e.target === host) dismiss(); };
      tools.appendChild(tip);
      var retry;
      function outcome(ok) {
        if (!host) return;
        tip.textContent = ok ? '图片已复制，可直接粘贴' :
          mobile ? '未复制，请点「复制图片」或长按保存' : '图片未复制，请重试或下载 PNG';
        if (retry) { retry.hidden = ok; retry.disabled = false; }
        if (ok && !mobile) timer = setTimeout(dismiss, 12000);
      }
      if (job && job.canCopy) {
        retry = control('复制图片', function () {
          retry.disabled = true;
          try {
            navigator.clipboard.write([new ClipboardItem({'image/png':blob})]).then(
              function () { outcome(true); }, function () { outcome(false); });
          } catch (_) { outcome(false); }
        });
        retry.hidden = true;
        tools.appendChild(retry);
      }
      if (!mobile) {
        scroller.hidden = true;
        var view = control('预览', function () {
          if (timer) clearTimeout(timer);
          scroller.hidden = !scroller.hidden;
          host.style.width = scroller.hidden ? 'max-content' : 'min(92vw,760px)';
          view.textContent = scroller.hidden ? '预览' : '收起';
        });
        tools.appendChild(view);
      }
      tools.appendChild(link); tools.appendChild(close);
      scroller.appendChild(img); host.appendChild(tools); host.appendChild(scroller);
      document.body.appendChild(host); Module.closeHoldemPreview = dismiss;
      if (job && job.canCopy) {
        if (job.result) job.result.then(outcome);
        else outcome(false);
      } else if (!mobile) {
        try { link.click(); tip.textContent = '网页无法复制图片，已请求下载 PNG'; } catch (_) {}
      }
      return 1;
    } catch (error) {
      if (host) host.remove();
      if (src) URL.revokeObjectURL(src);
      return 0;
    }
  },
  // Copy from HTTP LAN pages as well as secure origins. Never put the PIN in an invitation.
  HoldemCopy: function (text) {
    var value = UTF8ToString(text);
    function finish(ok) { SendMessage('Practice', 'RoomCopied', ok ? '1' : '0'); }
    function fallback() {
      var box = document.createElement('textarea');
      box.style.cssText = 'position:fixed;left:0;top:0;opacity:0;font-size:16px';
      box.value = value; box.readOnly = true;
      document.body.appendChild(box); box.focus(); box.select(); box.setSelectionRange(0, value.length);
      var copied = false;
      try { copied = document.execCommand('copy'); } catch (e) {}
      box.remove(); Module.canvas.focus(); finish(copied);
    }
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(value).then(function () { finish(true); }, fallback);
    } else fallback();
  }
});
