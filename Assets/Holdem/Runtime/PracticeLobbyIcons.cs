using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        // Reuse the 24-unit stroke grid for the hall and both friend dialogs.
        // Non-interactive artwork lets the parent button own the full hit area.
        static void LobbyIcon(VisualElement parent, string kind, float x, float y, float size, Color color)
        {
            if (kind == "bet" || kind == "eye-off")
            {
                Icon(parent, kind == "bet" ? "bet" : "privacy", x, y, size, color);
                return;
            }
            var node = Box(parent, x, y, size, size, Clear);
            node.name = "icon-" + kind;
            node.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D;
                float scale = node.contentRect.width / 24f;
                p.strokeColor = color;
                p.lineWidth = 1.8f * scale;
                p.lineCap = LineCap.Round;
                p.lineJoin = LineJoin.Round;
                Vector2 Pt(float a, float b) => new Vector2(a, b) * scale;
                void Stroke(params float[] pts)
                {
                    p.BeginPath();
                    p.MoveTo(Pt(pts[0], pts[1]));
                    for (int i = 2; i < pts.Length; i += 2) p.LineTo(Pt(pts[i], pts[i + 1]));
                    p.Stroke();
                }
                void Ring(float a, float b, float r)
                {
                    p.BeginPath();
                    p.Arc(Pt(a, b), r * scale, new Angle(0), new Angle(360));
                    p.Stroke();
                }
                void Frame(float l, float t, float r, float b)
                {
                    Stroke(l + 1.5f,t, r - 1.5f,t, r,t + 1.5f, r,b - 1.5f,
                        r - 1.5f,b, l + 1.5f,b, l,b - 1.5f, l,t + 1.5f, l + 1.5f,t);
                }
                switch (kind)
                {
                    case "lock":
                        Frame(4,10,20,22);
                        p.BeginPath();
                        p.MoveTo(Pt(7,10));
                        p.LineTo(Pt(7,7));
                        p.Arc(Pt(12,7), 5 * scale, new Angle(180), new Angle(360));
                        p.LineTo(Pt(17,10));
                        p.Stroke();
                        Ring(12,15,1);
                        Stroke(12,16,12,18);
                        break;
                    case "enter":
                        Stroke(14,3,19,3,21,5,21,19,19,21,14,21);
                        Stroke(2,12,15,12);
                        Stroke(10,7,15,12,10,17);
                        break;
                    case "server":
                        Frame(3,3,21,10);
                        Frame(3,14,21,21);
                        Stroke(6.5f,6.5f,7.5f,6.5f);
                        Stroke(6.5f,17.5f,7.5f,17.5f);
                        break;
                    case "filter":
                        Stroke(4,7,8,7);
                        Stroke(13,7,20,7);
                        Stroke(4,17,11,17);
                        Stroke(16,17,20,17);
                        Ring(10.5f,7,2.5f);
                        Ring(13.5f,17,2.5f);
                        break;
                    case "copy":
                        Frame(8,8,21,21);
                        Stroke(5,16,3,14,3,5,5,3,14,3,16,5);
                        break;
                    case "eye":
                        p.BeginPath();
                        p.MoveTo(Pt(2,12));
                        p.BezierCurveTo(Pt(8,2), Pt(16,2), Pt(22,12));
                        p.BezierCurveTo(Pt(16,22), Pt(8,22), Pt(2,12));
                        p.Stroke();
                        Ring(12,12,3);
                        break;
                    case "shuffle":
                        p.BeginPath();
                        p.MoveTo(Pt(3,6));
                        p.BezierCurveTo(Pt(12,6), Pt(12,18), Pt(20,18));
                        p.Stroke();
                        Stroke(17,15,20,18,17,21);
                        Stroke(3,18,6,18,9,15);
                        Stroke(15,8,17,6,20,6);
                        Stroke(17,3,20,6,17,9);
                        break;
                }
            };
        }
    }
}
