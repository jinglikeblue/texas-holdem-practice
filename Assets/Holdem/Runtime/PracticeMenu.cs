using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        static readonly string[] Speeds = { "慢速", "标准", "快速" };

        void Menu()
        {
            float left = portrait ? 0 : W * (compact ? .36f : .43f);
            float header = compact ? 56 : portrait ? 68 : 94;
            float inset = portrait ? 16 : compact ? 18 : 38;
            if (!portrait) Box(canvas, 0, 0, left, H, Hex(0x123D34));
            float logo = portrait ? 34 : compact ? 30 : 44;
            Chip(canvas, inset + logo / 2, header / 2, logo, Gold, true);
            // Stack the version below the title on phones so both header buttons stay clear.
            float titleX = inset + logo + 10;
            bool stacked = portrait || compact;
            Left(canvas, "德州扑克练习室", titleX, stacked ? 4 : 0, stacked ? 163 : 190,
                stacked ? header * .55f : header, portrait ? 20 : compact ? 18 : 26, White, true);
            Left(canvas, "v" + Application.version, stacked ? titleX : titleX + 198,
                stacked ? header * .57f : 2, 109, stacked ? header * .36f : header,
                stacked ? 13 : 17, Muted).name = "app-version";

            float buttonW = portrait || compact ? 86 : 123;
            float bh = portrait ? 49 : compact ? 48 : 50;
            Symbol(canvas, "menu-sound", Options.Sound ? "sound" : "mute",
                W - inset - buttonW - bh - 6, (header - bh) / 2, bh, ToggleSound);
            Tap(canvas, "history", "历史牌局", W - inset - buttonW, (header - bh) / 2, buttonW, bh,
                compact || portrait ? 16 : 18, OpenHistory);

            if (portrait)
            {
                float formH = Mathf.Min(534, H * .625f);
                float artH = H - formH - header - 66;
                Hero(canvas, W / 2, header + artH * .5f, Mathf.Min(artH * .94f, W * .59f));
                float formW = Mathf.Min(W - 34, 536);
                Form((W - formW) / 2, header + artH, formW, formH);
                Tap(canvas, "rules", "玩法与牌型", W / 2 - 80, H - 60, 160, 52, 16, () => Open(Window.Ranks), "bare");
            }
            else
            {
                Hero(canvas, left / 2, H * .5f, Mathf.Min(left * .72f, H * .60f));
                float formW = Mathf.Min(W - left - (compact ? 42 : 130), compact ? 550 : 710);
                float formH = Mathf.Min(H - header - (compact ? 16 : 54), compact ? 395 : 556);
                Form(left + (W - left - formW) / 2, header + (H - header - formH) * .38f, formW, formH);
                Tap(canvas, "rules", "玩法与牌型", left / 2 - 95, H - (compact ? 61 : 94), 190, compact ? 50 : 54,
                    compact ? 16 : 18, () => Open(Window.Ranks), "bare");
            }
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
                Tap(form, "hints", "提示  " + (Options.Hints ? "开" : "关"), w * .51f, h * .568f, w * .49f, 49,
                    fs, ToggleHints, Options.Hints ? "selected" : "");
            }
            else
            {
                Box(form, 0, h * .52f, w, 1, Line);
                PaceRow(form, 0, h * .55f, w, Mathf.Max(48, h * .098f), fs);
                SwitchRow(form, "hints", "练习提示", Options.Hints, 0, h * .68f, w,
                    Mathf.Max(48, h * .10f), fs, ToggleHints);
            }
            float startH = Mathf.Max(54, h * .137f);
            float singleW = (w - 10) * .54f;
            Tap(form, "start", "开始练习", 0, h - startH, singleW, startH, fs + 2, StartPractice, "primary");
            Tap(form, "online", "好友联机", singleW + 10, h - startH, w - singleW - 10, startH, fs + 2,
                OpenOnline, "accent");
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

        void SwitchRow(VisualElement parent, string id, string title, bool on, float x, float y, float width, float height,
                       float font, System.Action action)
        {
            var b = Tap(parent, id, "", x, y, width, height, font, action, "bare");
            Left(b, title, 0, 0, width - 106, height, font, White);
            Right(b, on ? "开" : "关", width - 110, 0, 45, height, font - 2, on ? Mint : Muted);
            Box(b, width - 53, (height - 30) / 2, 52, 30, on ? Hex(0x228765) : Line, 15);
            Box(b, width - (on ? 30 : 49), (height - 22) / 2, 22, 22, White, 11);
        }
    }
}
