using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // A local-only cutout and curved flap. No face-up card is created behind
    // the back, so a cancelled gesture cannot briefly expose the whole hand.
    internal sealed class PocketCurl
    {
        readonly VisualElement body, flap, marks;
        readonly Label rank, suit;
        readonly float width;
        readonly bool folded;
        readonly int card;
        float progress = -1;
        bool readable;

        public PocketCurl(VisualElement parent, CardSpot spot, int value, int index, bool folded)
        {
            this.folded = folded;
            card = value;
            width = spot.Width;
            var r = spot.Bounds;
            body = Box(parent, r.x, r.y, r.width, r.height, Clear);
            body.name = "pocket-back-" + index;
            body.style.rotate = new Rotate(new Angle(spot.Angle, AngleUnit.Degree));
            body.generateVisualContent += PaintBack;
            Text(body, "♠", 0, 0, width, r.height, width * .60f, Hex(0xDCC891));
            flap = Box(body, 0, 0, width, r.height, Clear);
            flap.generateVisualContent += PaintFold;
            marks = Box(body, width * .165f, width * .35f, width * .75f, width * .728f, Clear);
            marks.name = "peek-value-" + index;
            marks.style.visibility = Visibility.Hidden;
            var ink = SuitInk[Cards.Suit(value)];
            if (folded) ink = Color.Lerp(ink, Hex(0x384F59), .35f);
            rank = Text(marks, "", 0, 0, width * .75f, width * .405f, width * (Cards.Rank(value) == 10 ? .345f : .37f),
                ink, TextAnchor.MiddleCenter, true);
            suit = Text(marks, "", 0, width * .358f, width * .75f, width * .35f, width * .36f, ink);
        }

        public void Pose(float fraction, bool show)
        {
            float t = Mathf.SmoothStep(0, 1, fraction);
            bool display = show && t > .48f;
            if (display != readable)
            {
                readable = display;
                rank.text = display ? Cards.Face(card) : "";
                suit.text = display ? Cards.Suits[Cards.Suit(card)].ToString() : "";
                marks.style.visibility = display ? Visibility.Visible : Visibility.Hidden;
            }
            if (Mathf.Approximately(progress, t)) return;
            progress = t;
            if (folded) body.style.opacity = Mathf.Clamp01(t * 4);
            marks.style.opacity = Mathf.InverseLerp(.48f, .73f, t);
            marks.transform.scale = Vector3.one * Mathf.Max(.01f, t);
            marks.transform.position = new Vector3(-width * .51f * (1 - t), width * .63f * (1 - t));
            marks.transform.rotation = Quaternion.Euler(0, 0, -14 - 15 * (1 - t));
            body.MarkDirtyRepaint();
            flap.MarkDirtyRepaint();
        }

        // Local coordinates have their origin at the upper-left. The blue
        // back and the exposed paper share the very same lower curved edge.
        void PaintBack(MeshGenerationContext context)
        {
            var pen = context.painter2D;
            float w = width, h = 1.36f * w, t = progress;
            void Shape(float inset, float radius, float stroke, Color line, bool fill)
            {
                float x = w - inset, y = h - inset;
                float bottomX = Mathf.Max(inset + radius, w * .91f * t);
                float cut = w * t * (.85f + .04f * (1 - t));
                float leftY = Mathf.Min(y - radius, h - cut);
                pen.BeginPath();
                pen.MoveTo(new Vector2(inset + radius, inset));
                pen.LineTo(new Vector2(x - radius, inset));
                pen.QuadraticCurveTo(new Vector2(x, inset), new Vector2(x, inset + radius));
                pen.LineTo(new Vector2(x, y - radius));
                pen.QuadraticCurveTo(new Vector2(x, y), new Vector2(x - radius, y));
                pen.LineTo(new Vector2(Mathf.Min(x - radius, bottomX), y));
                pen.QuadraticCurveTo(new Vector2(Mathf.Max(inset, .49f * w * .91f * t),
                    y - cut * .32f), new Vector2(inset, leftY));
                pen.LineTo(new Vector2(inset, inset + radius));
                pen.QuadraticCurveTo(new Vector2(inset, inset), new Vector2(inset + radius, inset));
                pen.ClosePath();
                if (fill) { pen.fillColor = Hex(0x2A526C); pen.Fill(); }
                pen.lineWidth = stroke;
                pen.strokeColor = line;
                pen.Stroke();
            }
            float border = Mathf.Clamp(w * .05f, 1, 2);
            Shape(border / 2, w * .094f, border, Hex(0xD8E9E4), true);
            Shape(w * .093f, w * .05f, Mathf.Max(1, w * .022f), Hex(0x74A2AB), false);
        }

        void PaintFold(MeshGenerationContext context)
        {
            float t = progress;
            if (t <= .001f) return;
            var pen = context.painter2D;
            float w = width, h = w * 1.36f;
            float lift = Mathf.Sin(t * Mathf.PI), a = w * t * (.85f + .04f * (1 - t)), b = w * .91f * t;
            float tipX = w * t * (.79f - .20f * (1 - t)), tipY = h - w * t * (1.02f + .055f * lift);
            Vector2 start = new Vector2(0, h - a), end = new Vector2(b, h);
            Vector2 bend = new Vector2(b * .49f, h - .32f * a);
            void Surface(Vector2 shift, Color color)
            {
                pen.BeginPath();
                pen.MoveTo(start + shift);
                pen.QuadraticCurveTo(new Vector2(tipX * .42f, h - a - w * (.16f * t + .045f * lift)) + shift,
                    new Vector2(tipX - .055f * t * w, tipY + .011f * t * w) + shift);
                pen.QuadraticCurveTo(new Vector2(tipX + .008f * w * t, tipY - .006f * w * t) + shift,
                    new Vector2(tipX + .017f * t * w, tipY + .05f * t * w) + shift);
                pen.BezierCurveTo(new Vector2(tipX + .05f * w * t, tipY + (h - tipY) * .41f) + shift,
                    new Vector2(b - .128f * w * t, h - .21f * w * t) + shift, end + shift);
                pen.QuadraticCurveTo(bend + shift, start + shift);
                pen.ClosePath();
                pen.fillColor = color;
                pen.Fill();
            }
            float shadow = w * (.023f * t + .034f * lift);
            // The curved silhouette and its shadow define the fold without an extra rim.
            Surface(new Vector2(shadow, -shadow), new Color(0, .08f, .06f, .32f * t + .18f * lift));
            Surface(Vector2.zero, folded ? Hex(0xCBD8DC) : FlatUI.Paper);
        }
    }
}
