// WebGL uses the browser's WebSocket and native input keyboard, never a background thread.
mergeInto(LibraryManager.library, {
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
    var link = { messages: [], closed: false };
    Module.pokerLink = link;
    try {
      var ws = link.ws = new WebSocket(UTF8ToString(address));
      var hello = UTF8ToString(greeting);
      ws.onopen = function () { ws.send(hello); };
      ws.onmessage = function (e) {
        if (typeof e.data !== 'string' || e.data.length > 2097152 || link.messages.length >= 128) {
          ws.close(); link.closed = true; return;
        }
        link.messages.push(e.data);
      };
      ws.onerror = ws.onclose = function () { link.closed = true; };
    } catch (e) { link.closed = true; }
  },
  HoldemClosed: function () { return !Module.pokerLink || Module.pokerLink.closed ? 1 : 0; },
  HoldemRead: function () {
    var link = Module.pokerLink;
    if (!link || !link.messages.length) return 0;
    var text = link.messages.shift(), size = lengthBytesUTF8(text) + 1;
    var result = _malloc(size);
    stringToUTF8(text, result, size);
    return result;
  },
  HoldemSend: function (json) {
    var link = Module.pokerLink;
    if (link && link.ws && link.ws.readyState === 1) link.ws.send(UTF8ToString(json));
  },
  HoldemDisconnect: function (leave, protocol) {
    var link = Module.pokerLink;
    Module.pokerLink = null;
    if (!link || !link.ws) return;
    if (leave && link.ws.readyState === 1) link.ws.send(JSON.stringify({Protocol:protocol,Op:'leave'}));
    link.ws.close();
  },
  // A per-tab resume secret can survive a refresh but never appears in the invitation.
  HoldemRememberRoom: function (text) {
    try {
      var value = UTF8ToString(text);
      if (value) sessionStorage.setItem('holdem.resume.v2', value);
      else sessionStorage.removeItem('holdem.resume.v2');
    } catch (e) {}
  },
  HoldemRestoreRoom: function () {
    try {
      var value = sessionStorage.getItem('holdem.resume.v2');
      if (value) {
        var size = lengthBytesUTF8(value) + 1, buf = _malloc(size);
        stringToUTF8(value, buf, size);
        return buf;
      }
    } catch (e) {}
    return 0;
  },
  // Persistent native fields are anchored to the actual Unity control rectangles.
  // Reusing each element on resize keeps mobile focus and Chinese IME composition.
  HoldemKeepFields: function (mode) {
    Module.holdemAllowed = [
      [], ['address','nick','pin','capacity'], ['address','nick'], ['nick','pin'], ['nick','code','pin']
    ][mode];
    var fields = Module.holdemFields || {};
    Object.keys(fields).forEach(function (key) {
      if (Module.holdemAllowed.indexOf(key) < 0) {
        fields[key].remove();
        delete fields[key];
      }
    });
  },
  HoldemRoomField: function (keyPtr, labelPtr, valuePtr, max, x, y, w, h, font) {
    var key = UTF8ToString(keyPtr), label = UTF8ToString(labelPtr), value = UTF8ToString(valuePtr);
    if (!Module.holdemAllowed || Module.holdemAllowed.indexOf(key) < 0) return;
    var fields = Module.holdemFields || (Module.holdemFields = {});
    var menu = key === 'capacity', digits = key === 'pin' || key === 'code';
    var field = fields[key];
    if (!field) {
      field = document.createElement(menu ? 'select' : 'input');
      fields[key] = field;
      field.id = 'field-' + key;
      field.setAttribute('aria-label', label);
      if (menu) {
        for (var n = 2; n <= 9; n++) field.add(new Option(n + ' 人', String(n)));
      } else {
        // PINs stay plain text so leading zeroes survive editing and copying.
        field.type = 'text'; field.maxLength = max;
        field.autocomplete = 'off'; field.autocapitalize = 'none'; field.spellcheck = false;
        field.inputMode = digits ? 'numeric' : key === 'address' ? 'url' : 'text';
        field.addEventListener('focus', function () { field.select(); });
        field.addEventListener('compositionstart', function () { field.composing = true; });
        field.addEventListener('compositionend', function () { field.composing = false; changed(); });
      }
      function changed() {
        if (fields[key] !== field || field.composing) return;
        if (digits) field.value = field.value.replace(/[^0-9]/g, '').slice(0, max);
        if (key === 'code' && field.previousCode && field.previousCode !== field.value && fields.pin)
          fields.pin.value = '';
        if (key === 'code') field.previousCode = field.value.length === 6 ? field.value : '';
        SendMessage('Practice', 'RoomFieldChanged', key + '|' + field.value);
      }
      field.addEventListener(menu ? 'change' : 'input', changed);
      field.addEventListener('keydown', function (e) {
        e.stopPropagation();
        if (!e.isComposing && e.key === 'Enter' && !menu) field.blur();
      });
      field.addEventListener('keyup', function (e) { e.stopPropagation(); });
      document.body.appendChild(field);
    }
    if (field.value !== value && !field.composing) field.value = value;
    if (key === 'code') field.previousCode = value.length === 6 ? value : '';
    if (key === 'pin') field.placeholder = '请输入 4 位口令';
    var rect = Module.canvas.getBoundingClientRect();
    field.style.cssText = 'position:fixed;z-index:10;box-sizing:border-box;background:#194239;color:#fffdf5;' +
        'border:1px solid #487165;outline-color:#8cdbc2;border-radius:9px;padding:0 11px;line-height:1.25;font-family:system-ui,sans-serif;' +
        'left:' + (rect.left+x*rect.width) + 'px;top:' + (rect.top+y*rect.height) + 'px;' +
        'width:' + (w*rect.width) + 'px;height:' + (h*rect.height) + 'px;font-size:' + Math.max(16, font*rect.height) + 'px';
  },
  HoldemNewPin: function () {
    var v = new Uint16Array(1);
    do { window.crypto.getRandomValues(v); } while (v[0] >= 60000);
    return v[0] % 10000;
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
