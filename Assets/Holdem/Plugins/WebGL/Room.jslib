// WebGL uses the browser's WebSocket and native input keyboard, never a background thread.
mergeInto(LibraryManager.library, {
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
  HoldemDisconnect: function (leave) {
    var link = Module.pokerLink;
    Module.pokerLink = null;
    if (!link || !link.ws) return;
    if (leave && link.ws.readyState === 1) link.ws.send('{"Protocol":1,"Op":"leave"}');
    link.ws.close();
  },
  // A per-tab resume secret can survive a refresh but never appears in the invitation.
  HoldemRememberRoom: function (text) {
    try {
      var value = UTF8ToString(text);
      if (value) sessionStorage.setItem('holdem.resume.v1', value);
      else sessionStorage.removeItem('holdem.resume.v1');
    } catch (e) {}
  },
  HoldemRestoreRoom: function () {
    try {
      var value = sessionStorage.getItem('holdem.resume.v1');
      if (value) {
        var size = lengthBytesUTF8(value) + 1, buf = _malloc(size);
        stringToUTF8(value, buf, size);
        return buf;
      }
    } catch (e) {}
    return 0;
  },
  HoldemRoomInput: function (key, label, initial, maxLen) {
    var field = UTF8ToString(key);
    if (Module.pokerEditor) Module.pokerEditor.remove();
    var overlay = document.createElement('div');
    Module.pokerEditor = overlay;
    overlay.style.cssText = 'position:fixed;inset:0;background:#031413cb;z-index:10000;display:grid;place-items:center;overflow:auto;font:16px system-ui,sans-serif;color:white';
    var form = document.createElement('form');
    form.style.cssText = 'width:min(90%,420px);box-sizing:border-box;padding:22px;background:#143830;border-radius:16px;border:1px solid #49796b';
    overlay.appendChild(form);
    var title = document.createElement('label');
    title.textContent = UTF8ToString(label);
    form.appendChild(title);
    var input = document.createElement('input');
    input.type = field === 'pin' ? 'password' : 'text';
    input.inputMode = field === 'pin' || field === 'code' ? 'numeric' : field === 'address' ? 'url' : 'text';
    input.style.cssText = 'box-sizing:border-box;background:#0d2723;color:white;font-size:18px;border-radius:8px;padding:12px;display:block;width:100%;border:1px solid #72bca4;margin:16px 0';
    input.autocomplete = 'off'; input.spellcheck = false; input.maxLength = maxLen;
    input.value = UTF8ToString(initial);
    title.appendChild(input);
    function finish(ok) {
      if (Module.pokerEditor !== overlay) return;
      Module.pokerEditor = null;
      overlay.remove(); Module.canvas.focus();
      SendMessage('Practice', 'FinishRoomInput', (ok ? '1' : '0') + input.value);
    }
    ['取消','确定'].forEach(function (caption, i) {
      var b = document.createElement('button'); b.textContent = caption; b.type = i ? 'submit' : 'button';
      b.style.cssText = 'margin:0 1%;width:48%;border-radius:8px;height:48px;padding:0;background:'+(i?'#f2d292;color:#122923':'#275449;color:white');
      if (!i) b.onclick = function () { finish(false); };
      form.appendChild(b);
    });
    form.onsubmit = function (e) { e.preventDefault(); finish(true); };
    input.onkeydown = function (e) { if (e.key === 'Escape') finish(false); };
    document.body.appendChild(overlay);
    input.focus(); input.select();
  },
  HoldemCopyInvite: function (text) {
    var value = UTF8ToString(text);
    var box = document.createElement('textarea');
    box.value = value; document.body.appendChild(box); box.select();
    var copied = false;
    try { copied = document.execCommand('copy'); } catch(e) {}
    box.remove(); Module.canvas.focus();
    if (!copied) window.prompt('请复制邀请链接', value);
  }
});
