using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        Texture2D menuFelt;

        // PIN applicants and seats skipped while offline have no table frame.
        // Link guests keep a public frame and therefore never visit this screen.
        bool WaitingForSeat => (!retrying || AwayNow) && room != null && room.Playing && !room.HasHand &&
            Array.Exists(room.Members, p => p.Visit == room.YouVisit && p.Waiting && !p.Seated && !p.Out && !p.Left);

        // Reuse a single felt texture and draw the rail for each screen's current safe area.
        VisualElement FeltBackdrop(string name)
        {
            if (menuFelt == null) menuFelt = CreateMenuFelt();
            var field = Box(canvas, 0, 0, W, H, Back);
            field.name = name;
            field.style.backgroundImage = new StyleBackground(menuFelt);
            field.generateVisualContent += DrawMenuRail;
            return field;
        }

        void NextHandScreen()
        {
            var field = FeltBackdrop("next-hand-wait");
            PingReadout(Margin, Header / 2);
            if (HeaderNotice)
            {
                float start = Margin + (portrait ? 116 : 150);
                roomNotice = new Rect(start, 2, W - start - Margin - (AwayNow ? AwayWidth + 5 : 0), Header - 4);
            }
            // A returning seat can be skipped while offline. A first-time guest has no away flag.
            if (AwayNow) AwayButton(W - Margin - AwayWidth, 8, AwayWidth, 45);

            // The illustration and text share one centre line, independent of the lobby header.
            float scale = portrait ? Mathf.Min(W / 390, H / 620) : Mathf.Min(W / 1280, H / 720);
            float mid = H * .5f, cx = W * .5f;
            float title = (portrait ? 60 : 112) * scale;
            float sub = (portrait ? 20 : 36) * scale;
            float titleY = mid - (portrait ? 23 : 26) * scale;
            float detailY = mid + (portrait ? 28 : 66) * scale;
            SeatAcceptedIcon(field, cx, mid - (portrait ? 121 : 184) * scale, (portrait ? 104 : 166) * scale);
            Text(field, "下一手入座", 0, titleY - title * .75f, W, title * 1.5f, title, Hex(0xFFD17D),
                TextAnchor.MiddleCenter, true).name = "next-hand-title";
            Text(field, AwayNow ? "已保留座位，点「我回来了」恢复手动参与" : "房主已同意，本手结束后自动入座", 0, detailY - sub, W, sub * 2, sub, Hex(0xDAF0E6));
            float w = (portrait ? 196 : 318) * scale, h = Mathf.Max(50, (portrait ? 48 : 78) * scale);
            Tap(field, "wait-exit", "退出", cx - w / 2, mid + (portrait ? 114 : 190) * scale - h / 2,
                w, h, (portrait ? 22 : 34) * scale, ExitOnline, "wait-exit");
        }

        static void SeatAcceptedIcon(VisualElement field, float cx, float cy, float size)
        {
            float w = size * .57f, h = size * .76f;
            Color gold = Hex(0xFFCD77);
            for (int i = 0; i < 2; i++)
            {
                var card = Box(field, cx + size * (i == 0 ? -.42f : -.17f),
                    cy + size * (i == 0 ? -.42f : -.35f), w, h, Hex(i == 0 ? 0x123D3B : 0x103635), w * .085f);
                card.style.rotate = new Rotate(new Angle(i == 0 ? -13 : 10, AngleUnit.Degree));
                float line = size * .023f;
                Border(card, gold, line);
                if (i == 1) Text(card, "♠", -line, -line, w, h, w * .43f, gold);
            }
            float d = size * .33f;
            var tick = Box(field, cx + size * .17f, cy + size * .15f, d, d, Hex(0x32BD7C), d / 2);
            Icon(tick, "check", d * .15f, d * .15f, d * .7f, FlatUI.Paper);
        }

        // One reusable, low-resolution felt texture, with no baked text or game state.
        static Texture2D CreateMenuFelt()
        {
            const int side = 384;
            var texture = new Texture2D(side, side, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[side * side];
            var grain = new System.Random(42);
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float dx = (x + .5f) * 2 / side - 1, dy = (y + .5f) * 2 / side - 1;
                float light = Mathf.Clamp01(1 - (dx * dx + dy * dy) * .68f);
                int shade = (int)(light * 37) + grain.Next(4);
                pixels[y * side + x] = new Color32(0, (byte)(29 + shade), (byte)(23 + shade * .79f), 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        static void DrawMenuRail(MeshGenerationContext context)
        {
            var rect = context.visualElement.contentRect;
            var pen = context.painter2D;
            pen.strokeColor = Hex(0x084438);
            pen.lineWidth = Mathf.Max(1, Mathf.Min(rect.width, rect.height) * .002f);
            for (int ring = 0; ring < 2; ring++)
            {
                var r = rect.size * .5f + Vector2.one * (ring * 2 - 1) * pen.lineWidth * 5;
                if (rect.width > rect.height) r.x *= 1.09f;
                else r.y *= .98f;
                pen.BeginPath();
                for (int i = 0; i <= 160; i++)
                {
                    float a = 2 * Mathf.PI * i / 160;
                    var pt = rect.center + new Vector2(r.x * Mathf.Cos(a), r.y * Mathf.Sin(a));
                    if (i == 0) pen.MoveTo(pt);
                    else pen.LineTo(pt);
                }
                pen.Stroke();
            }
        }
    }
}
