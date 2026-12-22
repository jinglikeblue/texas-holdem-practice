using System;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        // Keep the public web link separate from the room wire, form, invitation
        // and PIN. A delayed response must never steal focus from another screen.
        string webAddress = null, webIssue = null;
        Texture2D webQr = null;
        bool WebLocalOnly => webAddress != null && new Uri(webAddress).IsLoopback;
        bool StartingWebShare => storage != null && !Options.DisableWebShare && webAddress == null && webIssue == null;

        void RefreshWebMenu()
        {
            if (menuPage != MenuPage.Home && !InRoomBrowser) return;
            if (modal == Window.WebShare) { dirty = true; return; }
            // Refresh only the strip so typing, focus and any open guide are preserved.
            var strip = canvas?.Q<VisualElement>("web-strip");
            if (strip == null) return;
            strip.Clear();
            WebShareButtons(strip, strip.style.width.value.value, strip.style.height.value.value);
        }

        void ToggleWebShare()
        {
            SetOptions(() => Options.DisableWebShare = !Options.DisableWebShare);
            ResetWebShare();
        }

        void ResetWebShare()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            pausedPort = 0;
            pausedTray = null;
            CloseWebShare();
            webIssue = null;
            webDeadline = Now + 15;
            webAttempt = Now;
            RefreshWebMenu();
#elif UNITY_EDITOR
            // Play Mode does not start a host. Point at the local server preview.
            webAddress = "http://" + RoomProtocol.LocalAddress + "/";
#else
            webAddress = RoomProtocol.PublicPageUrl(Application.absoluteURL);
            webIssue = webAddress == null ? "当前网页地址不可用" : null;
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        RoomSocket webHost;
        readonly string webClaim = Guid.NewGuid().ToString("N");
        int pausedPort;
        WindowsService pausedTray;
        double webDeadline, webAttempt;

        void CloseWebShare()
        {
            webHost?.Close(false);
            webHost = null;
            webAddress = null;
            if (webQr != null) Destroy(webQr);
            webQr = null;
            if (!OpeningLocalRoom && !ManualStarting) ReleaseLaunchHandle();
        }

        void WebShareFailure(string reason)
        {
            CloseWebShare();
            webIssue = reason;
            RefreshWebMenu();
        }

        void PumpWebShare()
        {
            if (Options.DisableWebShare || webIssue != null || localPort == pausedPort) return;
            // The receive loop queues its final frame before publishing Closed. Read
            // Closed first so a tray stop cannot race an automatic reconnect.
            bool closed = webHost?.Closed == true;
            string reply = webHost?.Read();
            if (!string.IsNullOrEmpty(reply)) { HandleWebShareReply(reply); return; }
            if (closed && webAddress != null)
            {
                // The service disappeared while the game was open. Reacquire it once;
                // a persistent port conflict is reported in the menu instead of looping.
                ResetWebShare();
                webAttempt = Now + .6;
                return;
            }
            if (webAddress != null) return;
            if (Now > webDeadline) { WebShareFailure(PortError); return; }
            if (webHost == null)
            {
                if (Now < webAttempt) return;
                webAttempt = Now + .2;
                if (HasLocalListener() == false)
                {
                    if (!File.Exists(Path.Combine(ServiceFolder, "wwwroot", "index.html")))
                        { WebShareFailure("当前安装包缺少网页版，请完整解压 Windows 发布包"); return; }
                    if (StartLocalHost() is string error) WebShareFailure(error);
                    return;
                }
                webHost = new RoomSocket(LocalSocketUrl, Pack(new RoomCommand { Op = "web", Id = webClaim, CanPauseWeb = true }));
            }
            else if (closed)
            {
                if (HasLocalListener() == true) WebShareFailure(PortError);
                else
                {
                    webHost = null;
                    if (StartLocalHost() is string error) WebShareFailure(error);
                }
            }
        }

        void HandleWebShareReply(string reply)
        {
            RoomMessage info;
            try { info = JsonUtility.FromJson<RoomMessage>(reply); }
            catch (ArgumentException) { if (webAddress == null) WebShareFailure(PortError); return; }
            // A stop can arrive before the first link or after the menu is ready.
            if (info?.Type == "webStopped" && info.Protocol == RoomProtocol.Version)
            {
                pausedPort = localPort;
                pausedTray = services == null ? null : Array.Find(services, item => item.Port == localPort && item.Managed);
                WebShareFailure("本次已手动停止，刷新链接可恢复共享");
                return;
            }
            if (webAddress != null || ShareAlongsideOldVersion(info)) return;
            if (info == null || info.Protocol != RoomProtocol.Version || info.Type != "web" ||
                info.WebVersion != Application.version || !RoomProtocol.IsWebHome(info.Invite))
            {
                WebShareFailure("请确认本机房间服务和网页都是 v" + Application.version + "，再刷新链接");
                return;
            }
            webAddress = info.Invite;
            if (!WebLocalOnly) webQr = DecodeQr(info.Qr);
            ReleaseLaunchHandle();
            RefreshWebMenu();
        }
#endif

        void WebShareBar(float x, float y, float w, float h)
        {
            var strip = Box(canvas, x, y, w, h, Clear);
            strip.name = "web-strip";
            WebShareButtons(strip, w, h);
        }

        void WebShareButtons(VisualElement strip, float w, float h)
        {
            bool ready = webAddress != null;
            bool home = menuPage == MenuPage.Home;
            bool narrow = w < 385;
            float qrW = home ? (narrow ? 86 : 130) : ready ? (narrow ? h : 112) : w;
            string label = home ? "网页版" : ready ? (narrow ? "" : WebLocalOnly ? "仅本机" : "网页版") : Options.DisableWebShare ? "网页版 · 自动共享已关" :
                StartingWebShare ? "正在准备网页版…" : "网页版不可用 · 查看";
            float font = narrow ? 15 : home ? 19 : 17;
            float icon = narrow ? 19 : 24;
            var show = Tap(strip, "web-share", label, 0, 0, qrW, h, font,
                () => Open(Window.WebShare), ready ? "accent" : "");
            if (label.Length > 0) show.style.paddingLeft = icon + 6;
            Icon(show, CanHostHere ? "room" : "web", (qrW - icon - (label.Length > 0 ? label.Length * font + 6 : 0)) / 2,
                 (h - icon) / 2, icon, ready ? White : Mint);
            show.tooltip = CanHostHere ? "网页版链接与共享设置" : "查看与复制网页版链接";
            if (!ready)
            {
                if (home)
                {
                    string status = !CanHostHere ? "当前网页地址不可用" : Options.DisableWebShare ? "自动共享已关闭" :
                        StartingWebShare ? "正在获取网址…" : "暂时无法共享，点击查看";
                    Tap(strip, "web-status", status, qrW + 7, 0, w - qrW - 7, h,
                        narrow ? 13 : 16, () => Open(Window.WebShare));
                }
                return;
            }

            float copyW = narrow ? 45 : 63;
            float linkW = w - qrW - 7;
            var copy = Tap(strip, "web-copy", "", qrW + 7, 0, linkW, h, 1, () => CopyRoomValue(webAddress));
            string address = narrow && !home ? new Uri(webAddress).Authority : webAddress;
            float textW = linkW - copyW - 15;
            float urlFont = Mathf.Clamp(textW / Mathf.Max(1, address.Length) * 1.72f, 12, narrow ? 13 : home ? 18 : 16);
            var value = Left(copy, address, 10, 0, textW, h, urlFont, White);
            value.name = "web-url";
            value.style.overflow = Overflow.Hidden;
            value.style.textOverflow = TextOverflow.Ellipsis;
            Box(copy, linkW - copyW, h * .24f, 1, h * .52f, Line);
            Text(copy, "复制", linkW - copyW, 0, copyW, h, narrow ? 13 : 16, Mint, TextAnchor.MiddleCenter, true);
            copy.tooltip = "复制网页版链接 " + webAddress;
        }

        void WebSharePanel()
        {
            bool ready = webAddress != null;
            if (!CanHostHere)
            {
                // Browser clients can share the public page, but cannot toggle the PC host.
                Dialog(540, 318, "网页版链接", Close);
                float inner = pw - Pad * 2;
                var address = Text(panel, webAddress ?? "当前网页地址不可用", Pad, TitleH + 6, inner, 80,
                    Font, Gold, TextAnchor.MiddleCenter, true);
                address.style.whiteSpace = WhiteSpace.Normal;
                var tip = Text(panel, WebLocalOnly ? "这个地址仅限本机访问。请用开服电脑的局域网链接邀请好友。" :
                    "这是游戏首页。邀请好友加入指定房间，请复制房间内的邀请链接。",
                    Pad, TitleH + 88, inner, 65, Font - 2, Muted);
                tip.style.whiteSpace = WhiteSpace.Normal;
                Tap(panel, "copy-web-address", "复制网页链接", Pad, ph - 72, inner, 50, Font,
                    () => CopyRoomValue(webAddress), "primary").SetEnabled(ready);
                return;
            }
            bool qr = ready && webQr != null;
            Dialog(compact ? 650 : 490, compact ? 350 : qr ? 635 : 378, "网页版链接", Close);
            float w = pw - 2 * Pad;
            float side = qr ? (compact ? 178 : Mathf.Min(238, w - 28)) : 0;
            float x = Pad + (qr && compact ? side + 19 : 0);
            float textW = pw - Pad - x;
            float top = TitleH + (compact ? 8 : 14);
            if (qr)
            {
                var code = Box(panel, compact ? Pad : (pw - side) / 2, top + 5, side, side, White);
                code.name = "web-qr";
                code.style.backgroundImage = new StyleBackground(webQr);
                if (!compact) top += side + 14;
            }

            string title = !ready ? (Options.DisableWebShare ? "自动共享已关闭" : StartingWebShare ? "正在准备网页…" : "暂时无法共享") :
                WebLocalOnly ? "仅本机可访问" : "同一局域网内扫码即可打开";
            Text(panel, title, x, top, textW, 36, Font + 1, Gold, TextAnchor.MiddleCenter, true);
            string detail = !ready ? (Options.DisableWebShare ? "单机练习仍可使用。本机开房时会按需启动服务。" :
                webIssue ?? "服务就绪后会自动显示链接") :
                WebLocalOnly ? "请连接局域网并刷新，或检查服务的局域网设置。" : "这是游戏首页。要免输口令，请分享房间邀请链接。";
            var hint = Text(panel, detail, x, top + 37, textW, 50, Font - 2, Muted);
            hint.style.whiteSpace = WhiteSpace.Normal;
            if (ready) ShareLine(panel, "web-address", webAddress, webAddress, x, top + 91, textW, 44, White);

            float buttonsY = top + (ready ? 142 : 96);
            if (!Options.DisableWebShare)
                Tap(panel, "web-refresh", "刷新链接", x, buttonsY, textW, compact ? 41 : 45, Font - 2, ResetWebShare)
                    .SetEnabled(!StartingWebShare);
            Box(panel, Pad, ph - 79, w, 1, Line);
            SwitchRow(panel, "web-auto", "启动时自动共享网页版", !Options.DisableWebShare, Pad, ph - 77, w, 47,
                Font - 1, ToggleWebShare);
            Text(panel, "仅在可信网络开启。关闭后已有房间和常驻服务会保留。", Pad, ph - 34, w, 28,
                portrait ? 11 : 13, Muted);
        }
    }
}
