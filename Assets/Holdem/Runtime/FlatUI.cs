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
        static readonly Color[] SuitInk = { Hex(0x15232A), Hex(0xBE293F), Hex(0x087044), Hex(0x165BC0) };
        static readonly Color[] SuitOnDark = { Paper, Hex(0xFF8790), Hex(0x66E39B), Hex(0x7AB9FF) };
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

        // Rule examples have a dark background, so use light variants of the four suits.
        public static string SuitExample(string hand)
        {
            string[] cards = hand.Split(' ');
            for (int i = 0; i < cards.Length; i++)
            {
                int suit = Cards.Suits.IndexOf(cards[i][cards[i].Length - 1]);
                if (suit >= 0) cards[i] = "<color=#" + ColorUtility.ToHtmlStringRGB(SuitOnDark[suit]) + ">" + cards[i] + "</color>";
            }
            return string.Join(" ", cards);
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
            var token = new VisualElement { usageHints = UsageHints.DynamicTransform, pickingMode = PickingMode.Ignore };
            At(table, token, -diameter / 2, -diameter / 2, diameter, diameter);
            Box(token, 0, 2, diameter, diameter, Hex(0x392D20), diameter / 2);
            Chip(token, diameter / 2, diameter / 2, diameter, color);
            return token;
        }

        public static void Chip(VisualElement parent, float cx, float cy, float diameter, Color color, bool logo = false)
        {
            var v = Box(parent, cx - diameter / 2, cy - diameter / 2, diameter, diameter, color, diameter / 2);
            v.generateVisualContent += context =>
            {
                var p = context.painter2D;
                float d = v.contentRect.width, r = d * .5f;
                var center = new Vector2(r, r);
                p.strokeColor = logo ? Back : Paper;
                p.lineWidth = d * .13f;
                for (int i = 0; i < 8; i++)
                {
                    p.BeginPath();
                    p.Arc(center, r * .82f, new Angle(45 * i - 10), new Angle(45 * i + 10));
                    p.Stroke();
                }
                p.lineWidth = Mathf.Max(1, d * .024f);
                p.BeginPath();
                p.Arc(center, r * .61f, new Angle(0), new Angle(360));
                p.Stroke();
            };
            if (logo) Text(v, "♠", 0, 0, diameter, diameter, diameter * .48f, Back);
        }

        // Small line icons use vector paths instead of platform-specific symbol fonts.
        public static void Icon(VisualElement parent, string kind, float x, float y, float size, Color color)
        {
            var v = Box(parent, x, y, size, size, Clear);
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
                    case "pause": p.lineWidth = 3 * scale; path(new float[]{8,5,8,19}); path(new float[]{16,5,16,19}); break;
                    case "log":
                        for (int row = 5; row < 20; row += 7)
                        {
                            path(new float[]{3,row,4,row});
                            path(new float[]{9,row,21,row});
                        }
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
