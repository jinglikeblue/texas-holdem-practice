using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Holdem
{
    // Non-winning cards are intentionally neutral during the result hold.
    internal enum CardTone { Normal, Best, Gray, Folded }

    // All positions use logical panel units. Each local box owns its children's coordinates.
    internal static class FlatUI
    {
        public static readonly Color Ink = Hex(0x112D27), Back = Hex(0x0C2724), Panel = Hex(0x143830);
        public static readonly Color Line = Hex(0x365C51), Gold = Hex(0xF2D292), White = Hex(0xF6FAF6);
        public static readonly Color Mint = Hex(0x88E3BA), Muted = Hex(0xAEC9BF), Red = Hex(0xFFAC94);
        public static readonly Color Profit = Hex(0x76F29F), Loss = Hex(0xFF8B8B);
        public static readonly Color Paper = Hex(0xFFFDF5);
        // Same order as Cards.Suits: spades, hearts, clubs, diamonds.
        internal static readonly Color[] SuitInk = { Hex(0x15232A), Hex(0xBE293F), Hex(0x087044), Hex(0x165BC0) };
        public static readonly Color Felt = Hex(0x12654F), Clear = Color.clear;

        public static Color Hex(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        public static T At<T>(VisualElement parent, T node, float x, float y, float width, float height) where T : VisualElement
        {
            var s = node.style;
            s.position = Position.Absolute;
            s.left = x;
            s.top = y;
            s.width = Mathf.Max(0, width);
            s.height = Mathf.Max(0, height);
            parent.Add(node);
            return node;
        }

        public static void Border(VisualElement node, Color color, float size = 1)
        {
            var s = node.style;
            s.borderLeftColor = s.borderTopColor = s.borderRightColor = s.borderBottomColor = color;
            s.borderLeftWidth = s.borderTopWidth = s.borderRightWidth = s.borderBottomWidth = size;
        }

        public static void Round(VisualElement node, float radius)
        {
            var s = node.style;
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = radius;
        }

        public static VisualElement Box(VisualElement parent, float x, float y, float width, float height, Color color, float radius = 0)
        {
            var v = At(parent, new VisualElement(), x, y, width, height);
            v.style.backgroundColor = color;
            v.pickingMode = PickingMode.Ignore;
            if (radius > 0) Round(v, radius);
            return v;
        }

        public static Label Text(VisualElement parent, string text, float x, float y, float w, float h, float size,
                                 Color color, TextAnchor align = TextAnchor.MiddleCenter, bool bold = false)
        {
            var l = At(parent, new Label(text), x, y, w, h);
            l.pickingMode = PickingMode.Ignore;
            l.enableRichText = false;
            l.style.color = color;
            l.style.fontSize = size;
            l.style.unityTextAlign = align;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            return l;
        }

        public static Label Left(VisualElement parent, string text, float x, float y, float w, float h, float size,
                                 Color color, bool bold = false) =>
            Text(parent, text, x, y, w, h, size, color, TextAnchor.MiddleLeft, bold);

        public static Label Right(VisualElement parent, string text, float x, float y, float w, float h, float size,
                                  Color color, bool bold = false) =>
            Text(parent, text, x, y, w, h, size, color, TextAnchor.MiddleRight, bold);

        public static Button Tap(VisualElement parent, string name, string title, float x, float y, float w, float h,
                                 float size, Action invoke, string style = "")
        {
            var b = At(parent, new Button(invoke) { name = name, text = title }, x, y, w, h);
            if (style.Length > 0) b.AddToClassList(style);
            b.style.fontSize = size;
            return b;
        }

        // Rank and suit are separate labels so a small board is legible in narrow portrait mode.
        public static VisualElement Card(VisualElement parent, int card, float x, float y, float w, float angle = 0,
                                         CardTone tone = CardTone.Normal, bool large = false)
        {
            float h = w * 1.36f;
            bool best = tone == CardTone.Best, gray = tone == CardTone.Gray;
            bool folded = tone == CardTone.Folded;
            var paper = folded ? Hex(0xB8CBCB) : gray ? Hex(0xAAAAAA) : best ? Hex(0xFFFAE7) : Paper;
            var v = Box(parent, x, y, w, h, paper, w * .105f);
            if (angle != 0) v.style.rotate = new Rotate(new Angle(angle, AngleUnit.Degree));
            if (card == Cards.Hidden)
            {
                // Keep the tiny pocket backs readable and give larger moving cards a double keyline.
                v.style.backgroundColor = Hex(0x2A526C);
                float border = Mathf.Clamp(w * .05f, 1, 2);
                Border(v, Hex(0xD8E9E4), border);
                if (w >= 28)
                {
                    float inset = w * .093f;
                    var line = Box(v, inset - border, inset - border, w - 2 * inset, h - 2 * inset, Clear, .06f * w);
                    Border(line, Hex(0x74A2AB), Mathf.Max(1, w * .022f));
                }
                Text(v, "♠", -border, -border, w, h, w * .6f, Hex(0xDCC891));
            }
            else
            {
                int suit = Cards.Suit(card);
                v.name = "card-" + card;
                var ink = gray ? Hex(0x525252) : SuitInk[suit];
                if (folded)
                {
                    v.AddToClassList("folded-card");
                    ink = Color.Lerp(ink, Hex(0x374B55), .42f);
                }
                if (gray) v.AddToClassList("gray-card");
                if (best)
                {
                    // The keyline is a separate layer so a tiny opponent card never loses text space.
                    v.AddToClassList("best-card");
                    float line = Mathf.Clamp(w * .055f, 1.5f, 3.4f);
                    float inset = Mathf.Min(.85f, w * .02f);
                    var rim = Box(v, -inset, -inset, w + inset * 2, h + inset * 2, Clear, w * .105f + inset);
                    Border(rim, Hex(0xFFCC4A), line);
                }
                string pip = Cards.Suits[suit].ToString();
                if (large)
                {
                    Left(v, Cards.Face(card), .115f * w, .035f * h, w * .76f, .28f * h, .31f * w, ink, true);
                    Text(v, pip, .04f * w, .275f * h, .92f * w, .45f * h, w * .54f, ink);
                    var corner = Right(v, Cards.Face(card), .12f * w, .685f * h, .76f * w, .28f * h, .31f * w, ink, true);
                    corner.style.rotate = new Rotate(new Angle(180, AngleUnit.Degree));
                    corner.style.unityTextAlign = TextAnchor.MiddleLeft;
                }
                else
                {
                    Text(v, Cards.Face(card), 0, -.01f * h, w, h * .51f, .51f * w, ink, TextAnchor.MiddleCenter, true);
                    Text(v, pip, 0, h * .43f, w, h * .56f, w * .62f, ink);
                }
            }
            return v;
        }


        public static void Slot(VisualElement parent, float x, float y, float w)
        {
            var slot = Box(parent, x, y, w, w * 1.36f, new Color(0, .12f, .09f, .10f), w * .105f);
            Border(slot, new Color(.65f, .86f, .76f, .26f), 1.1f);
        }

        public static Color BetColor(int amount) => amount >= 100 ? Hex(0xD4A453) : Hex(0xCC6854);

        // Use the same tokens in both directions; the parent translates without forcing layout.
        public static VisualElement FlyingChip(VisualElement table, float diameter, Color color)
        {
            var token = new VisualElement { name = "flying-chip", usageHints = UsageHints.DynamicTransform, pickingMode = PickingMode.Ignore };
            At(table, token, -diameter / 2, -diameter / 2, diameter, diameter);
            Chip(token, diameter / 2, diameter / 2, diameter, color);
            return token;
        }

        public static void Chip(VisualElement parent, float cx, float cy, float diameter, Color color, bool logo = false)
        {
            // Strict top view. Every contour has the same centre, even while
            // moving. UI Toolkit retains this geometry when only the token moves.
            var v = Box(parent, cx - diameter / 2, cy - diameter / 2, diameter, diameter, Clear);
            v.name = "chip-face";
            v.generateVisualContent += context =>
            {
                var p = context.painter2D;
                float d = v.contentRect.width, r = d * .5f;
                if (r < 1) return;
                var center = new Vector2(r, r);
                bool tiny = d <= 15;
                void Disc(float scale, Color fill)
                {
                    p.fillColor = fill;
                    p.BeginPath();
                    p.Arc(center, r * scale, new Angle(0), new Angle(360));
                    p.Fill();
                }
                Disc(1.065f, new Color(.015f, .06f, .05f, .29f));
                Disc(1, Hex(0x071F1A));
                Disc(tiny ? .83f : .90f, Hex(0xFFF0BD));
                Disc(tiny ? .76f : .846f, color);
                int count = tiny ? 6 : 8;
                p.strokeColor = logo ? Back : Hex(0xFFF6DF);
                p.lineWidth = d * (tiny ? .106f : .112f);
                for (int i = 0; i < count; i++)
                {
                    float angle = i * 360f / count;
                    p.BeginPath();
                    p.Arc(center, r * (tiny ? .66f : .716f), new Angle(angle - 11), new Angle(angle + 11));
                    p.Stroke();
                }
                Disc(.552f, Color.Lerp(color, Ink, .42f));
                Disc(.516f, logo ? Back : Hex(0xFFF1C8));
                Disc(tiny ? .41f : .444f, Color.Lerp(color, Paper, .12f));
            };
            if (logo) Text(v, "♠", 0, 0, diameter, diameter, diameter * .48f, Back);
        }

        // Small line icons use vector paths instead of platform-specific symbol fonts.
        public static void Icon(VisualElement parent, string kind, float x, float y, float size, Color color)
        {
            var v = Box(parent, x, y, size, size, Clear);
            v.name = "icon-" + kind;
            v.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D;
                float scale = v.contentRect.width / 24f;
                p.lineWidth = 1.85f * scale;
                p.strokeColor = color;
                p.lineCap = LineCap.Round;
                p.lineJoin = LineJoin.Round;
                Action<float[]> path = pts =>
                {
                    p.BeginPath();
                    p.MoveTo(new Vector2(pts[0], pts[1]) * scale);
                    for (int i = 2; i < pts.Length; i += 2)
                        p.LineTo(new Vector2(pts[i], pts[i + 1]) * scale);
                    p.Stroke();
                };
                switch (kind)
                {
                    case "scores":
                        // Two small stacks of counters read as points at 26 px.
                        p.lineWidth = 1.65f * scale;
                        void Coin(float x, float y, float r)
                        {
                            p.BeginPath();
                            p.MoveTo(new Vector2(x - r, y) * scale);
                            p.BezierCurveTo(new Vector2(x-r,y-3.4f)*scale,new Vector2(x+r,y-3.4f)*scale,new Vector2(x+r,y)*scale);
                            p.BezierCurveTo(new Vector2(x+r,y+3.4f)*scale,new Vector2(x-r,y+3.4f)*scale,new Vector2(x-r,y)*scale);
                            p.Stroke();
                        }
                        Coin(9,5.5f,6.7f);
                        path(new float[]{2.3f,5.5f,2.3f,16.8f,4,18.1f,7.6f,18.8f});
                        path(new float[]{15.7f,5.5f,15.7f,8.3f});
                        path(new float[]{2.3f,9,4.3f,10.5f,8.2f,11.1f});
                        path(new float[]{2.3f,12.7f,4.3f,14.2f,7.5f,14.7f});
                        Coin(16,13,5.7f);
                        path(new float[]{10.3f,13,10.3f,18.7f,12.2f,20.3f,16,21,19.8f,20.3f,21.7f,18.7f,21.7f,13});
                        break;
                    case "cup":
                        path(new float[]{6,3,18,3,17.4f,9.5f,16,12.5f,14,14.3f,12,15,10,14.3f,8,12.5f,6.6f,9.5f,6,3});
                        path(new float[]{6,5,2,5,2.5f,8.5f,4.5f,11,7,11.5f});
                        path(new float[]{18,5,22,5,21.5f,8.5f,19.5f,11,17,11.5f});
                        path(new float[]{12,15,12,18.5f});
                        path(new float[]{6,21,8,18.5f,16,18.5f,18,21,6,21});
                        break;
                    case "download":
                        path(new float[] { 12, 2, 12, 15 });
                        path(new float[] { 6, 10, 12, 16, 18, 10 });
                        path(new float[] { 3, 16, 3, 21, 21, 21, 21, 16 });
                        break;
                    case "settings":
                        // Eight teeth, one continuous outline and a centred hole.
                        p.BeginPath();
                        for (int i = 0; i < 32; i++)
                        {
                            float a = (i - .5f) * Mathf.PI / 16;
                            float radius = i % 4 < 2 ? 10.6f : 8.1f;
                            var point = new Vector2(12 + radius * Mathf.Cos(a), 12 + radius * Mathf.Sin(a)) * scale;
                            if (i == 0) p.MoveTo(point); else p.LineTo(point);
                        }
                        p.ClosePath(); p.Stroke();
                        p.BeginPath(); p.Arc(new Vector2(12, 12) * scale, 3.55f * scale, new Angle(0), new Angle(360)); p.Stroke();
                        break;
                    case "history":
                        path(new float[]{5,4,19,4,20,5,20,20,19,21,5,21,4,20,4,5,5,4});
                        path(new float[]{8,2,8,6}); path(new float[]{16,2,16,6});
                        path(new float[]{8,10,16,10}); path(new float[]{8,14,16,14}); path(new float[]{8,18,13,18});
                        break;
                    case "countdown":
                        // Static hands stay legible at seat scale and do not compete with the digits.
                        p.lineWidth = 2.25f * scale;
                        p.BeginPath();
                        p.Arc(new Vector2(12,12) * scale, 9.85f * scale, new Angle(0), new Angle(360));
                        p.Stroke();
                        p.lineWidth = 2.4f * scale;
                        path(new float[]{12,5.65f,12,12,16.25f,14.65f});
                        break;
                    case "sit-out":
                        p.BeginPath(); p.Arc(new Vector2(12,12) * scale, 9.4f * scale, new Angle(0), new Angle(360)); p.Stroke();
                        p.lineWidth = 2.4f * scale;
                        path(new float[]{9.4f,8.5f,9.4f,15.5f}); path(new float[]{14.6f,8.5f,14.6f,15.5f});
                        break;
                    case "rest":
                        // The ember and two small smoke trails distinguish this from the pause symbol.
                        path(new float[]{14,3,13,5,16,8,15,10});
                        path(new float[]{19,2,18,4,21,7,20,10});
                        p.lineCap = LineCap.Butt;
                        p.lineWidth = 5 * scale;
                        path(new float[]{1,16,17,16});
                        p.strokeColor = Hex(0xA8642F); path(new float[]{1,16,6,16});
                        p.strokeColor = Hex(0xAC4424); path(new float[]{18,16,21,16});
                        p.strokeColor = Hex(0xFF5E24); path(new float[]{21,16,23,16});
                        break;
                    case "privacy":
                        path(new float[]{3,3,21,21});
                        path(new float[]{10,6,14,6,18,8,22,12,19,16});
                        path(new float[]{6,7,2,12,6,16,10,18,15,18});
                        path(new float[]{9,10,9,13,11,15,14,15});
                        break;
                    case "player":
                    case "players":
                        // One or two silhouettes identify the modes even at compact sizes.
                        bool pair = kind == "players";
                        p.lineWidth = 2.1f * scale;
                        p.BeginPath();
                        p.Arc(new Vector2(pair ? 9 : 12, 7.5f) * scale, 4 * scale, new Angle(0), new Angle(360));
                        p.Stroke();
                        p.BeginPath();
                        p.MoveTo(new Vector2(pair ? 2 : 5, 20) * scale);
                        p.Arc(new Vector2(pair ? 9 : 12, 21) * scale, 7 * scale, new Angle(180), new Angle(360));
                        p.Stroke();
                        if (pair)
                        {
                            p.BeginPath();
                            p.Arc(new Vector2(15, 7.5f) * scale, 4 * scale, new Angle(-75), new Angle(75));
                            p.Stroke();
                            p.BeginPath();
                            p.Arc(new Vector2(15, 21) * scale, 7 * scale, new Angle(-73), new Angle(0));
                            p.Stroke();
                        }
                        break;
                    // Seat medallions repeat the meaning of the text even without colour.
                    case "check": path(new float[]{4,12,10,18,20,6}); break;
                    case "call": path(new float[]{5,5,5,14,19,14}); path(new float[]{13,8,19,14,13,20}); break;
                    case "bet": path(new float[]{4,12,20,12}); path(new float[]{12,4,12,20}); break;
                    case "raise": path(new float[]{5,12,12,5,19,12}); path(new float[]{5,19,12,12,19,19}); break;
                    case "shove": path(new float[]{14,2,5,14,11,14,10,22,19,10,13,10,14,2}); break;
                    case "winner": path(new float[]{3,7,7,17,17,17,21,7,16,11,12,4,8,11,3,7}); break;
                    case "active": path(new float[]{6,5,19,12,6,19,6,5}); break;
                    case "back": path(new float[]{14,5,7,12,14,19}); break;
                    case "close": path(new float[]{5,5,19,19}); path(new float[]{19,5,5,19}); break;
                    case "mark": path(new float[]{5,3,19,3,19,21,12,16,5,21,5,3}); break;
                    case "room":
                        path(new float[]{2,3,9,3,9,10,2,10,2,3});
                        path(new float[]{15,3,22,3,22,10,15,10,15,3});
                        path(new float[]{2,15,9,15,9,22,2,22,2,15});
                        path(new float[]{15,15,19,15,19,19,22,19,22,22});
                        path(new float[]{15,20,15,22}); break;
                    case "web":
                        p.BeginPath();
                        p.Arc(new Vector2(12,12) * scale, 10 * scale, new Angle(0), new Angle(360));
                        p.Stroke();
                        path(new float[]{2,12,22,12});
                        path(new float[]{12,2,9,6,8,12,9,18,12,22,15,18,16,12,15,6,12,2});
                        break;
                    case "pause": p.lineWidth = 3 * scale; path(new float[]{8,5,8,19}); path(new float[]{16,5,16,19}); break;
                    case "log":
                        for (int row = 5; row < 20; row += 7)
                        {
                            path(new float[]{3,row,4,row});
                            path(new float[]{9,row,21,row});
                        }
                        break;
                    case "bell":
                        path(new float[]{12,2,12,4});
                        path(new float[]{4,17,6,14,6,10,7,7,9,5,12,4,15,5,17,7,18,10,18,14,20,17,4,17});
                        path(new float[]{10,20,11,21,13,21,14,20});
                        break;
                    case "sound":
                    case "mute":
                        path(new float[]{3,9,7,9,12,5,12,19,7,15,3,15,3,9});
                        if (kind == "mute") { path(new float[]{16,9,22,15}); path(new float[]{22,9,16,15}); }
                        else
                        {
                            for (int r = 5; r <= 9; r += 4)
                            {
                                p.BeginPath();
                                p.Arc(new Vector2(12,12) * scale, r * scale, new Angle(-42), new Angle(42));
                                p.Stroke();
                            }
                        }
                        break;
                    default: path(new float[]{3,12,21,12}); path(new float[]{14,5,21,12,14,19}); break;
                }
            };
        }

        public static Button Symbol(VisualElement parent, string id, string kind, float x, float y, float size,
                                    Action click, bool active = false)
        {
            var b = Tap(parent, id, "", x, y, size, size, 1, click, active ? "selected" : "bare");
            Icon(b, kind, size * .25f, size * .25f, size * .5f, active ? Gold : White);
            return b;
        }
    }
}
