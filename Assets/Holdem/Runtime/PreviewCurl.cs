using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // A private post-hand card. Geometry is in 100 x 136 card units, independent
    // of the viewport. The game keeps the authoritative value and reveal clock.
    internal sealed class PreviewCurl
    {
        public const float Seconds = .320f;

        // Eight quadratic arcs around the edge, each stored as start/control.
        // The first half uses the same lower-left crease as PocketCurl. The
        // release poses below follow the approved motion study up to a flat card.
        readonly struct Edge
        {
            public readonly float At;
            public readonly Vector2[] Points;

            public Edge(float at, params float[] xy)
            {
                At = at;
                Points = new Vector2[16];
                for (int i = 0; i < Points.Length; i++) Points[i] = new Vector2(xy[i * 2], xy[i * 2 + 1]);
            }
        }

        static readonly Edge[] Face = {
            new Edge(50, 0,51, 33.18f,35, 73.5f,35.1f, 79.8f,33.4f, 80.7f,39, 82,90.1f, 88,129, 89.5f,134, 91,136, 67.795f,122.4f, 45.045f,101.15f, 45.045f,101.15f, 45.045f,101.15f, 22.295f,79.9f, 0,51, 0,51),
            new Edge(56, 5,40, 37,26, 79,20, 86,19, 86,26, 84,74, 91,119, 93,130, 88,132, 66,124, 46,106, 42,102, 38,98, 16,76, 5,44, 4,41),
            new Edge(62.5f, 12,27, 45,14, 80,8, 89,7, 88,16, 82,60, 91,113, 94,129, 84,127, 55,122, 33,107, 26,103, 23,94, 13,68, 8,35, 7,29),
            new Edge(70, 15,16, 49,1, 85,3, 94,3, 92,13, 83,64, 91,113, 94,126, 83,125, 54,124, 27,114, 19,111, 17,102, 15,63, 9,25, 8,19),
            new Edge(78, 12,7, 46,-2, 87,2, 96,3, 95,13, 90,59, 94,117, 95,128, 84,127, 46,125, 16,126, 7,126, 8,115, 12,61, 5,17, 4,9),
            new Edge(86, 10,2, 48,-1, 88,2, 98,3, 98,13, 94,62, 98,121, 99,132, 88,131, 52,126, 13,133, 2,135, 3,123, 8,58, 1,13, 0,3),
            new Edge(93, 10,0, 47,1, 89,0, 99,0, 99,10, 99,69, 100,124, 100,135, 90,135, 52,131, 10,135, 0,136, 0,126, 2,71, 0,11, 0,0),
            new Edge(100, 10,0, 50,0, 90,0, 100,0, 100,10, 100,68, 100,126, 100,136, 90,136, 50,136, 10,136, 0,136, 0,126, 0,68, 0,10, 0,0),
        };
        static readonly Edge[] Back = {
            new Edge(50, 10,0, 50,0, 90,0, 100,0, 100,10, 100,68, 100,126, 100,136, 91,136, 91,136, 91,136, 44.59f,108.8f, 0,51, 0,25.5f, 0,10, 0,0),
            new Edge(56, 13,0, 51,0, 89,1, 99,1, 99,10, 101,67, 94,120, 93,131, 88,132, 79,130, 67,124, 25,99, 5,44, 1,20, 4,9, 5,0),
            new Edge(62.5f, 20,1, 49,2, 88,3, 98,3, 98,14, 100,66, 94,113, 93,124, 87,126, 83,125, 67,121, 26,89, 13,50, 3,20, 10,10, 12,2),
            new Edge(70, 26,2, 52,5, 87,4, 97,4, 97,13, 99,64, 92,105, 89,118, 81,119, 67,116, 51,110, 24,78, 17,45, 11,20, 16,12, 19,4),
            new Edge(78, 29,4, 59,4, 85,5, 95,5, 95,14, 97,61, 90,103, 87,116, 79,118, 65,115, 48,108, 23,77, 20,44, 14,20, 19,12, 20,7),
        };
        // Separate axes for the printed rank and suit let the paper bend between
        // them. No negative scales or mirrored glyphs are needed.
        readonly struct Print
        {
            public readonly float At;
            public readonly Vector3 Rank, Suit, RankScale, SuitScale;
            public Print(float time, float x, float y, float angle, float w, float h, float opacity,
                float px, float py, float tilt, float pw, float ph, float alpha)
            {
                At = time;
                Rank = new Vector3(x, y, angle);
                RankScale = new Vector3(w, h, opacity);
                Suit = new Vector3(px, py, tilt);
                SuitScale = new Vector3(pw, ph, alpha);
            }
        }
        static readonly Print[] Ink = {
            new Print(0, 3, 131, -34, 0.015f, 0.015f, 0, 3, 131, -34, 0.015f, 0.015f, 0),
            new Print(12, 9, 119, -31, 0.12f, 0.11f, 0, 11, 126, -27, 0.1f, 0.1f, 0),
            new Print(20, 15, 106, -27, 0.23f, 0.2f, 0, 23, 119, -25, 0.23f, 0.19f, 0),
            new Print(25, 22, 96, -24, 0.32f, 0.29f, 0.35f, 32, 111, -22, 0.29f, 0.27f, 0.25f),
            new Print(30, 29, 85, -22, 0.41f, 0.39f, 0.9f, 39, 104, -20, 0.39f, 0.38f, 0.8f),
            new Print(37.5f, 38, 73, -18, 0.54f, 0.51f, 1, 51, 99, -16, 0.47f, 0.49f, 1),
            new Print(45, 47, 62, -15, 0.65f, 0.61f, 1, 58, 94, -14, 0.57f, 0.58f, 1),
            new Print(50, 49, 58, -14, 0.67f, 0.64f, 1, 60, 90, -12, 0.61f, 0.61f, 1),
            new Print(56, 51, 50, -16, 0.7f, 0.69f, 1, 59, 82, -9, 0.66f, 0.64f, 1),
            new Print(62.5f, 52, 40, -15, 0.73f, 0.74f, 1, 55, 74, -5, 0.69f, 0.67f, 1),
            new Print(70, 51, 32, -10, 0.79f, 0.83f, 1, 50, 72, -1, 0.75f, 0.73f, 1),
            new Print(78, 49, 27, -4, 0.9f, 0.95f, 1, 49, 76, 2, 0.88f, 0.89f, 1),
            new Print(86, 49, 28, 1, 0.98f, 0.99f, 1, 49, 78, 2, 0.95f, 0.94f, 1),
            new Print(93, 50, 28, 0, 1, 1, 1, 50, 80, 0.6f, 1, 0.98f, 1),
            new Print(100, 50, 28, 0, 1, 1, 1, 50, 81, 0, 1, 1, 1),
        };

        readonly VisualElement reverse, front;
        readonly Label spade, rank, suit, badge;
        readonly Vector2[] blue = new Vector2[16], white = new Vector2[16];
        readonly float unit;
        float progress = -1;
        public PreviewCurl(VisualElement table, CardSpot spot, int slot, int card)
        {
            var area = spot.Bounds;
            float w = area.width, h = area.height;
            unit = w / 100;
            var box = Box(table, area.x, area.y, w, h, Clear);
            box.name = "preview-card-" + slot;
            box.style.overflow = Overflow.Hidden;
            reverse = Box(box, 0, 0, w, h, Clear);
            reverse.generateVisualContent += PaintBack;
            spade = Text(reverse, "♠", 0, 0, w, h, .60f * w, Hex(0xDCC891));
            front = Box(box, 0, 0, w, h, Clear);
            front.generateVisualContent += PaintFace;
            var ink = SuitInk[Cards.Suit(card)];
            rank = Text(box, Cards.Face(card), -w * .5f, -w * .31f, w, .62f * w, .48f * w, ink, TextAnchor.MiddleCenter, true);
            suit = Text(box, Cards.Suits[Cards.Suit(card)].ToString(), -w * .5f, -w * .34f, w, .68f * w, .53f * w, ink);
            rank.name = "preview-rank-" + slot;
            suit.name = "preview-suit-" + slot;
            float band = Mathf.Clamp(w * .31f, 11, 21);
            badge = Text(box, "预览", 0, h - band, w, band, band * .78f, Gold, TextAnchor.MiddleCenter, true);
            badge.name = "preview-mark-" + slot;
            badge.style.backgroundColor = Hex(0x123D38);
            Round(badge, band * .24f);
        }

        public void Pose(float fraction)
        {
            float t = Mathf.Clamp01(fraction) * 100;
            if (progress == t) return;
            progress = t;
            if (t < 50) Fold(t);
            else
            {
                Interpolate(Face, white, t);
                if (t < 78) Interpolate(Back, blue, t);
            }
            reverse.style.opacity = 1 - Mathf.InverseLerp(70, 78, t);
            float drift = Mathf.InverseLerp(28, 74, t);
            spade.transform.position = new Vector3(8 * unit * drift, -9 * unit * drift);
            spade.transform.rotation = Quaternion.Euler(0, 0, drift * 7);
            spade.style.opacity = 1 - Mathf.InverseLerp(44, 61, t);
            int i = 1;
            while (i < Ink.Length - 1 && t > Ink[i].At) i++;
            Print from = Ink[i - 1], to = Ink[i];
            float f = Mathf.InverseLerp(from.At, to.At, t);
            Letter(rank, Vector3.Lerp(from.Rank, to.Rank, f), Vector3.Lerp(from.RankScale, to.RankScale, f));
            Letter(suit, Vector3.Lerp(from.Suit, to.Suit, f), Vector3.Lerp(from.SuitScale, to.SuitScale, f));
            badge.style.opacity = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(81, 100, t));
            reverse.MarkDirtyRepaint();
            front.MarkDirtyRepaint();
        }

        void Letter(Label mark, Vector3 pose, Vector3 size)
        {
            mark.transform.position = new Vector3(pose.x * unit, pose.y * unit);
            mark.transform.rotation = Quaternion.Euler(0, 0, pose.z);
            mark.transform.scale = new Vector3(size.x, size.y, 1);
            mark.style.opacity = size.z;
        }

        static void Interpolate(Edge[] keys, Vector2[] dst, float t)
        {
            int i = 1;
            while (i < keys.Length - 1 && t > keys[i].At) i++;
            Edge a = keys[i - 1], b = keys[i];
            float f = Mathf.InverseLerp(a.At, b.At, t);
            for (int k = 0; k < 16; k++) dst[k] = Vector2.Lerp(a.Points[k], b.Points[k], f);
        }

        void Fold(float time)
        {
            float t = Mathf.SmoothStep(0, 1, time / 50);
            float rise = Mathf.Sin(t * Mathf.PI);
            float a = 100 * t * (.85f + .04f * (1 - t)), b = 91 * t;
            float x = 100 * t * (.59f + .2f * t), y = 136 - 100 * t * (1.02f + .055f * rise);
            var left = new Vector2(0, 136 - a);
            var bottom = new Vector2(b, 136);
            var bend = new Vector2(.49f * b, 136 - .32f * a);
            System.Array.Copy(Face[Face.Length - 1].Points, blue, blue.Length);
            blue[8].x = Mathf.Max(b, 90);
            blue[10] = new Vector2(Mathf.Max(10, b), 136);
            blue[9] = (blue[8] + blue[10]) * .5f;
            blue[11] = bend;
            blue[12] = new Vector2(0, Mathf.Min(126, left.y));
            blue[13] = new Vector2(0, left.y * .5f);
            white[0] = white[14] = white[15] = left;
            white[1] = new Vector2(x * .42f, left.y - 16 * t - 4.5f * rise);
            white[2] = new Vector2(x - 5.5f * t, y + 1.1f * t);
            white[3] = new Vector2(x + .8f * t, y - .6f * t);
            white[4] = new Vector2(x + 1.7f * t, y + 5 * t);
            white[5] = new Vector2(x + 3 * t, y + .55f * (136 - y));
            white[6] = new Vector2(b - 3 * t, 136 - 7 * t);
            white[7] = new Vector2(b - 1.5f * t, 136 - 2 * t);
            white[8] = bottom;
            // Split the same quadratic at its midpoint to preserve the fold line.
            white[9] = (bottom + bend) * .5f;
            white[13] = (left + bend) * .5f;
            white[10] = white[11] = white[12] = (white[9] + white[13]) * .5f;
        }

        void Trace(Painter2D pen, Vector2[] shape, Vector2 offset, float inset = 0)
        {
            Vector2 P(int i) => (shape[i & 15] * (1 - inset * .02f) + new Vector2(inset, inset * 1.36f) + offset) * unit;
            pen.BeginPath();
            pen.MoveTo(P(0));
            for (int i = 0; i < 16; i += 2)
            {
                Vector2 from = P(i), corner = P(i + 1), to = P(i + 2);
                if ((from - to).sqrMagnitude < .00001f) continue;
                Vector2 a = corner - from, b = to - from;
                if (Mathf.Abs(a.x * b.y - a.y * b.x) < .001f) pen.LineTo(to);
                else pen.QuadraticCurveTo(corner, to);
            }
            pen.ClosePath();
        }
        void PaintBack(MeshGenerationContext ctx)
        {
            if (progress >= 78) return;
            var pen = ctx.painter2D;
            pen.lineJoin = LineJoin.Round;
            Trace(pen, blue, Vector2.zero, 1.1f);
            pen.fillColor = Hex(0x2A526C);
            pen.Fill();
            pen.lineWidth = Mathf.Min(2, unit * 5);
            pen.strokeColor = Hex(0xD8E9E4);
            pen.Stroke();
            Trace(pen, blue, Vector2.zero, 9);
            pen.lineWidth = Mathf.Max(1, unit * 2.2f);
            pen.strokeColor = Hex(0x74A2AB);
            pen.Stroke();
        }

        void PaintFace(MeshGenerationContext ctx)
        {
            if (progress <= 0) return;
            var pen = ctx.painter2D;
            if (progress < 81)
            {
                float lift = Mathf.Sin(progress * Mathf.PI / 81);
                Trace(pen, white, new Vector2(4, -3) * lift);
                pen.fillColor = new Color(.02f, .09f, .08f, .42f * lift);
                pen.Fill();
            }
            if (progress >= 100)
            {
                Trace(pen, white, Vector2.zero);
                pen.fillColor = FlatUI.Paper;
                pen.Fill();
                return;
            }

            // Shade the actual curved surface, not a rectangular overlay. Two
            // opposing chains of four Beziers meet at both ends of the mesh.
            const int rows = 24, cols = 12;
            var mesh = ctx.Allocate((rows + 1) * (cols + 1), rows * cols * 6);
            float light = Mathf.Sin(progress * .01f * Mathf.PI);
            float line = Mathf.Lerp(123, 38, progress / 100);
            for (int row = 0; row <= rows; row++)
            {
                float v = row * (4f / rows);
                Vector2 outer = Sample(v, 1), inner = Sample(v, -1);
                for (int col = 0; col <= cols; col++)
                {
                    Vector2 point = Vector2.Lerp(outer, inner, col / (float)cols);
                    float crease = (point.y * .67f - point.x * .58f - line + 46) / 16;
                    float shade = light * Mathf.Exp(-crease * crease);
                    Color tint = Color.Lerp(FlatUI.Paper, Hex(0xD3CDBB), shade);
                    mesh.SetNextVertex(new Vertex { position = new Vector3(point.x * unit, point.y * unit, Vertex.nearZ), tint = tint });
                    if (row == 0 || col == 0) continue;
                    int d = row * (cols + 1) + col, a = d - cols - 2;
                    mesh.SetNextIndex((ushort)a); mesh.SetNextIndex((ushort)d); mesh.SetNextIndex((ushort)(a + 1));
                    mesh.SetNextIndex((ushort)a); mesh.SetNextIndex((ushort)(d - 1)); mesh.SetNextIndex((ushort)d);
                }
            }
        }

        Vector2 Sample(float value, int direction)
        {
            int i = Mathf.Min(3, (int)value);
            float t = value - i, r = 1 - t;
            int k = direction * 2 * i;
            return white[k & 15] * (r * r) + white[(k + direction) & 15] * (2 * r * t) +
                white[(k + direction * 2) & 15] * (t * t);
        }
    }
}
