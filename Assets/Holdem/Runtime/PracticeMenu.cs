using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        static readonly string[] Speeds = { "慢速", "标准", "快速" };

        // Only the two play modes navigate. Help and web sharing open over the
        // current screen, and the solo form stays on its own page.
        enum MenuPage { Home, Solo, Online }
        MenuPage menuPage;
        bool OnlinePage => menuPage == MenuPage.Online && !Reviewing;

        void Menu()
        {
            if (menuPage == MenuPage.Solo) { PracticeSetup(); return; }
            if (OnlinePage) { OnlineScreen(); return; }

            var field = FeltBackdrop("mode-menu");
            bool stackedTool = HomeTools(field);
            float s = portrait ? Mathf.Min(W / 390, H / 705) : Mathf.Min(W / 1080, H / 720);
            // Short landscape screens need room for both the URL and version footer.
            float art = (portrait ? 200 : compact ? 184 : 218) * s;
            float title = (portrait ? 36 : 52) * s;
            float gap = (portrait ? 12 : 18) * s;
            float w = (portrait ? 350 : 337) * s;
            if (compact) w = Mathf.Max(222, w);
            float h = Mathf.Max(51, (portrait ? 68 : 86) * s);
            float actions = portrait ? h * 2 + gap : h;
            float width = portrait ? w : w * 2 + gap;
            float helpH = Mathf.Max(43, (portrait ? 51 : 58) * s);
            float webH = Mathf.Max(42, (portrait ? 48 : 54) * s);
            float above = 12 * s, below = 30 * s, webGap = 22 * s;
            float total = art + above + title * 1.5f + below + actions + gap + helpH + webGap + webH;
            float y = (H - total) * .5f - 16 * s;
            // A second toolbar row in a narrow desktop window must clear the logo.
            float logo = stackedTool ? Mathf.Min(art, Mathf.Max(W - 264, art * .70f, y + art - 105)) : art;
            Hero(field, W / 2, y + art - logo / 2, logo);
            y += art + above;
            Text(field, "德州扑克练习室", 0, y, W, title * 1.5f, title, White, TextAnchor.MiddleCenter, true);
            y += title * 1.5f + below;
            float firstX = portrait ? (W - w) / 2 : W / 2 - w - gap / 2;
            ModeButton(field, true, firstX, y, w, h);
            ModeButton(field, false, portrait ? firstX : W / 2 + gap / 2, portrait ? y + h + gap : y, w, h);
            // Reserve the web row even while the local server starts to avoid layout jumps.
            y += actions + gap;
            LearningButtons(W / 2, y, width, helpH, gap);
            WebShareBar((W - width) / 2, y + helpH + webGap, width, webH);
            if (!string.IsNullOrEmpty(publicMessage)) LobbyNotice(field,H-(compact?34:48),compact?31:41);
            else Text(field, "v" + Application.version, 0, H - (compact ? 31 : 49), W, compact ? 22 : 30,
                compact ? 12 : portrait ? 13 : 15, Muted).name = "app-version";
        }

        // Keep the nickname editor beside the leaderboard, including on phones.
        bool HomeTools(VisualElement field)
        {
            bool small = portrait || compact;
            float inset = small ? 12 : 26, gap = small ? 8 : 12;
            float w = small ? 113 : 143, h = small ? 44 : 49, font = small ? 15 : 18;
            float right = W - inset - w;
            Button Tool(string id, string text, string icon, float x, System.Action click)
            {
                var button = Tap(field, id, text, x, inset, w, h, font, click);
                button.style.paddingLeft = small ? 23 : 27;
                float d = small ? 18 : 22;
                Icon(button, icon, small ? 11 : 14, (h - d) / 2 - 1, d, Mint);
                return button;
            }
            Tool("release-notes", "版本日志", "log", inset, () => Open(Window.ReleaseNotes));
            var edit = Tool("edit-nickname", "修改昵称", "player", right - w - gap, () => AskName(edit:true));
            edit.tooltip = Options.HasNickname ? "当前昵称  " + Options.LastNickname : "设置游戏昵称";
            var leaders = Tap(field, "leaders", "排行榜", right, inset, w, h, font + 1, OpenLeaders, "learn");
            leaders.style.paddingLeft = small ? 30 : 39;
            Trophy(leaders, small ? 9 : 12, 3, h - 8);
            bool stack = inset + w * 2 + gap > W / 2 - Mathf.Min(W * .13f, 143);
            float x = stack ? inset : inset + w + gap, y = stack ? inset + h + gap : inset;
#if UNITY_WEBGL && !UNITY_EDITOR
            if (HoldemCanDownloadPC() == 0) return false;
            var download = Tap(field, "pc-download", "", x, y, w, h, font, RequestPCDownload);
            download.tooltip = "下载完整 Windows x64 压缩包";
            Icon(download, "download", small ? 9 : 14, (h - 22) / 2, 22, Mint);
            Text(download, "PC端下载", 25, 1, w - 30, h * .54f, font, White, TextAnchor.MiddleCenter, true);
            Text(download, "Windows x64", 25, h * .52f, w - 30, h * .41f, small ? 11 : 13, Mint);
            return stack;
#elif UNITY_STANDALONE_WIN && !UNITY_EDITOR
            LocalButton(field, x, y, w, h, font);
            return stack;
#else
            return false;
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern int HoldemCanDownloadPC();
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern int HoldemDownloadPC(string version);
        void RequestPCDownload()
        {
            if (modal != Window.None || menuPage != MenuPage.Home || View != null) return;
            int result = HoldemDownloadPC(Application.version);
            if (result > 0) Notify("已请求下载，请查看浏览器下载列表");
            else if (result == 0) Notify("未能请求下载，请稍后重试");
        }
#endif

        void ModeButton(VisualElement parent, bool solo, float x, float y, float w, float h)
        {
            var b = Tap(parent, solo ? "solo" : "online", solo ? "单机练习" : "联机对战",
                x, y, w, h, h * .36f, () => {
                    if (solo) { menuPage = MenuPage.Solo; Close(); }
                    else OpenOnline();
                }, solo ? "primary" : "accent");
            Round(b, h * .18f);
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            b.style.paddingLeft = h * .58f;
            Icon(b, solo ? "player" : "players", (w - 2.03f * h) / 2, h * .27f, h * .46f, solo ? Ink : White);
        }

        void BackToModes()
        {
            menuPage = MenuPage.Home;
            Close();
        }

        // Share the same sound and history controls on both second-level screens.
        float MenuTools(float right, float header)
        {
            float buttonW = portrait || compact ? 78 : 123;
            float bh = portrait || compact ? 46 : 50;
            float soundW = portrait ? 91 : compact ? 100 : 132;
            float x = right - buttonW - soundW - 9;
            SwitchRow(canvas, "menu-sound", "声音", Options.Sound, x, (header - bh) / 2,
                soundW, bh, portrait || compact ? 13 : 17, ToggleSound);
            Tap(canvas, "history", "历史牌局", right - buttonW, (header - bh) / 2, buttonW, bh,
                compact || portrait ? 16 : 18, OpenHistory);
            return x;
        }

        void PracticeSetup()
        {
            float left = portrait ? 0 : W * (compact ? .36f : .43f);
            float header = compact ? 56 : portrait ? 68 : 94;
            float inset = portrait ? 16 : compact ? 18 : 38;
            if (!portrait) Box(canvas, 0, 0, left, H, Hex(0x123D34));
            float size = portrait || compact ? 46 : 52;
            Symbol(canvas, "solo-back", "back", inset - 8, (header - size) / 2, size, BackToModes);
            Left(canvas, "德州扑克练习室", inset + size - 3, 0, 200, header,
                portrait ? 17 : compact ? 18 : 26, White, true);
            MenuTools(W - inset, header);
            if (portrait)
            {
                float formH = Mathf.Min(534, H * .625f);
                float artH = H - formH - header - 66;
                Hero(canvas, W / 2, header + artH * .5f, Mathf.Min(artH * .94f, W * .59f));
                float formW = Mathf.Min(W - 34, 536);
                Form((W - formW) / 2, header + artH, formW, formH);
                LearningButtons(W / 2, H - 58, formW, 50);
            }
            else
            {
                Hero(canvas, left / 2, H * .5f, Mathf.Min(left * .72f, H * .60f));
                float formW = Mathf.Min(W - left - (compact ? 42 : 130), compact ? 550 : 710);
                float formH = Mathf.Min(H - header - (compact ? 16 : 54), compact ? 395 : 556);
                Form(left + (W - left - formW) / 2, header + (H - header - formH) * .38f, formW, formH);
                LearningButtons(left / 2, H - (compact ? 61 : 94), Mathf.Min(398, left - (compact ? 20 : 52)), compact ? 49 : 56);
            }
        }

        // Keep the reference and guided hand adjacent, with two distinct tap targets.
        void LearningButtons(float cx, float y, float width, float height, float spacing = 0)
        {
            float gap = spacing > 0 ? spacing : compact ? 7 : 12, w = (width - gap) * .5f;
            float font = compact ? 15 : portrait ? 16 : spacing > 0 ? 21 : 19;
            Tap(canvas, "rules", "玩法与牌型", cx - w - gap / 2, y, w, height, font, () => Open(Window.Ranks), "reference");
            Tap(canvas, "tutorial", "新手引导", cx + gap / 2, y, w, height, font, StartTutorial, "learn");
        }

        // A small hand-drawn vector mark built out of the same cards and chips used at the table.
        void Hero(VisualElement canvas, float cx, float cy, float size)
        {
            float d = size * .94f;
            var ring = Box(canvas, cx - d / 2, cy - d / 2, d, d, Hex(0x174B3D), d / 2);
            Border(ring, Hex(0x326455), 1.2f);
            var inner = Box(canvas, cx - d * .44f, cy - d * .44f, d * .88f, d * .88f, Clear, d * .44f);
            Border(inner, Hex(0x437565), 1);
            float w = size * .45f;
            Card(canvas, 23, cx - .377f * size, cy - .305f * size, w, -14, large:true);
            Card(canvas, 12, cx - .067f * size, cy - .36f * size, w, 12, large:true);
            Chip(canvas, cx - .20f * size, cy + .27f * size, size * .235f, Hex(0xC76151));
            Chip(canvas, cx - .010f * size, cy + .31f * size, size * .21f, Hex(0x338E79));
            Chip(canvas, cx + .22f * size, cy + .235f * size, size * .305f, Gold, true);
        }

        void Form(float x, float y, float w, float h)
        {
            var form = Box(canvas, x, y, w, h, Clear);
            float fs = portrait ? 17 : compact ? 15 : 20;
            float title = portrait ? 29 : compact ? 26 : 42;
            float gap = compact ? 6 : portrait ? 3 : 10;
            Left(form, "单机练习", 0, 0, w * .54f, h * .11f, title, White, true);
            Right(form, "无限注  ·  虚拟筹码", w * .47f, 0, w * .53f, h * .11f, fs - 2, Muted);

            Left(form, "开局人数", 0, h * .145f, w * .4f, h * .085f, fs, White);
            Right(form, "你 + " + (Options.Count - 1) + " 名电脑", w * .4f, h * .145f, w * .6f,
                h * .085f, fs - 1, Mint);
            float unit = (w - gap * 6) / 7;
            for (int i = 0; i < 7; i++)
            {
                int seats = i + Practice.Minimum;
                var b = Tap(form, "count-" + seats, seats.ToString(), i * (unit + gap), h * .247f,
                    unit, Mathf.Max(48, h * .116f), fs + 3, () => SetOptions(() => Options.Count = seats),
                    seats == Options.Count ? "primary" : "");
                Round(b, compact ? 7 : 10);
            }

            float top = h * (compact ? .43f : .405f);
            float rowH = h * (compact ? .09f : .11f);
            Left(form, "盲注", 0, top, .16f * w, rowH, fs - 1, Muted);
            Left(form, "5 / 10", .16f * w, top, .21f * w, rowH, fs, White, true);
            Box(form, .424f * w, top + rowH * .22f, 1, rowH * .56f, Line);
            Left(form, "起始筹码", .49f * w, top, .25f * w, rowH, fs - 1, Muted);
            Right(form, "1,000", .73f * w, top, .27f * w, rowH, fs, White, true);

            if (compact)
            {
                // A short landscape screen places the two quick settings on the same row.
                Tap(form, "speed", "速度  " + Speeds[Options.Pace], 0, h * .568f, w * .49f, 49, fs,
                    () => SetOptions(() => Options.Pace = (Options.Pace + 1) % 3));
                SwitchRow(form, "hints", "练习提示", Options.Hints, w * .51f + 6, h * .568f, w * .49f - 6,
                    49, fs, ToggleHints);
            }
            else
            {
                Box(form, 0, h * .52f, w, 1, Line);
                PaceRow(form, 0, h * .55f, w, Mathf.Max(48, h * .098f), fs);
                SwitchRow(form, "hints", "练习提示", Options.Hints, 0, h * .68f, w,
                    Mathf.Max(48, h * .10f), fs, ToggleHints);
            }
            float startH = Mathf.Max(54, h * .137f);
            Tap(form, "start", "开始练习", 0, h - startH, w, startH, fs + 2, StartPractice, "primary");
        }

        void ToggleHints() => SetOptions(() => Options.Hints = !Options.Hints);

        void PaceRow(VisualElement parent, float x, float y, float width, float height, float font)
        {
            Left(parent, "出牌速度", x, y, width * .35f, height, font, White);
            float gap = 5;
            float buttonW = (width * .65f - 2 * gap) / 3;
            for (int i = 0; i < 3; i++)
            {
                int speed = i;
                Tap(parent, "pace-" + i, Speeds[i], x + width * .35f + i * (buttonW + gap), y, buttonW, height, font - 1,
                    () => SetOptions(() => Options.Pace = speed), Options.Pace == i ? "selected" : "bare");
            }
        }

        // One tap target for the title, value and rail. The same state drives
        // both the text and the thumb, including compact table headers.
        Button SwitchRow(VisualElement parent, string id, string title, bool on, float x, float y, float width, float height,
                         float font, System.Action action, float labelInset = 1)
        {
            var button = Tap(parent, id, "", x, y, width, height, font, action, "bare");
            bool mini = width < 121;
            float railW = width < 100 ? 37 : mini ? 41 : width < 165 ? 45 : 52;
            float railH = mini ? 22 : width < 165 ? 25 : 30;
            float pad = mini ? 3 : 4;
            float diameter = railH - pad * 2, trackX = width - railW - 2;
            float valueW = mini ? 18 : 25;
            float valueX = trackX - valueW - (mini ? 3 : 5);
            Left(button, title, labelInset, 0, valueX - labelInset - 1, height,
                Mathf.Min(font, (valueX - labelInset - 2) / title.Length), White);
            Text(button, on ? "开" : "关", valueX, 0, valueW, height, Mathf.Max(12, font - 1),
                on ? Mint : Muted).name = id + "-state";
            var rail = Box(button, trackX, (height - railH) / 2, railW, railH,
                on ? Hex(0x228765) : Hex(0x536C64), railH / 2);
            rail.name = id + "-track";
            Box(rail, on ? railW - pad - diameter : pad, pad, diameter, diameter, White, diameter / 2).name = id + "-thumb";
            button.tooltip = title + " · " + (on ? "开" : "关");
            return button;
        }
    }
}
