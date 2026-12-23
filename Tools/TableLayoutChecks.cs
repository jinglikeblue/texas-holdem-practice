// Exercise live Unity TableLayout maths with a matrix of safe aspect ratios.
using System;
using UnityEngine;
using Holdem;

static class TableLayoutChecks
{
    static int failures, total;
    static string scope;
    static void Check(bool valid, string what)
    {
        total++;
        if (valid) return;
        if (failures++ < 40) Console.WriteLine("ISSUE " + scope + " " + what);
    }
    static Rect Box(Vector2 c, float w, float h) { return new Rect(c.x - w * .5f, c.y - h * .5f, w, h); }
    static bool Fits(Rect box, float w, float h) => box.xMin >= -.501f && box.xMax <= w + .501f && box.yMin >= -.501f && box.yMax <= h + .501f;
    static void Screen(float width, float height, int pools)
    {
        bool p, compact;
        float scale = TableLayout.Scale(width, height, 1, out p, out compact);
        var field = TableLayout.Field(width / scale, height / scale, p, compact, out float lane);
        float h = field.height, w = field.width;
        bool small = p || compact;
        Check(field.xMin >= -.001f && field.xMax + lane <= width / scale + .01f, "action lane");
        scope = width + "x" + height + " / " + pools;
        var t = new TableLayout(w, h, p, compact, pools, scale);
        var pocket = Box(t.Hand, t.Pocket * 2.276f, t.Pocket * 1.436f);
        var head = Box(t.Points[0], t.Hero * 1.08f, t.Hero * 1.08f);
        var stake = Box(t.Wager, t.MaxWagerWidth, t.WagerHeight);
        var board = Box(t.Board, t.Card * 5 + 4 * Mathf.Clamp(t.Card * .095f, 3, 12), t.Card * 1.36f);
        var ranks = Box(t.Hand + new Vector2(0, t.Pocket * .73f + 2 + t.RankHeight * .5f), t.Pocket * 2.21f, t.RankHeight);
        var tools = new Rect(w - (small ? 52 : 72), small ? 5 : 10, small ? 44 : 48, small ? 94 : 102);
        var score = new Rect(small ? 8 : 24, small ? 5 : 10, small ? 46 : 74, small ? 44 : 48);
        Check(Math.Abs((t.Points[1].x + t.Points[8].x) - (head.xMin + pocket.xMax)) < .01, "centering");
        Check(!stake.Overlaps(head) && !stake.Overlaps(pocket) && Fits(ranks, w, h), "hero stack or ranks");
        Check(!pocket.Overlaps(head) && Fits(head, w, h) && Fits(pocket, w, h), "own cards");
        // The maximum countdown is wider than the old elapsed-time arrow.
        Check(t.CountdownWidth(9) < t.CountdownWidth(10) && t.CountdownWidth(10) == t.CountdownWidth(99)
            && t.CountdownWidth(99) < t.CountdownWidth(100) && t.CountdownWidth(100) < t.CountdownWidth(3600),
            "countdown grows by digit count");
        var pool = t.PoolBounds;
        Check(!pool.Overlaps(board) && !pool.Overlaps(stake) && !pool.Overlaps(pocket) && Fits(pool, w, h), "pot touches cards");
        foreach (var amount in new[] { "15", "155", "1,250", "12,345", "123,456" })
        {
            var badge = new TableLayout.PotBadge(t, p, amount);
            var rect = badge.Bounds;
            Check(Math.Abs(rect.center.x - board.center.x) < .01f && Fits(rect,w,h) &&
                rect.yMax <= board.yMin - 2.99f, "pot centre and gap " + amount);
            Check(rect.width - badge.Split >= (amount.Length - .5f) * badge.Size * .56f, "pot digits");
            for (int k = 1; k < t.Points.Length; k++)
            {
                var pos = t.Points[k];
                var back = Box(pos + new Vector2(.5f * t.Diameter, .24f * t.Diameter), .406f * t.Diameter, .318f * t.Diameter);
                var timer = Box(pos - new Vector2(0, .45f * t.Diameter + t.ClockHeight / 2), t.CountdownWidth(QuickTable.MaxAwaySeconds), t.ClockHeight);
                Check(!rect.Overlaps(Box(pos,t.Diameter,t.Diameter)) && !rect.Overlaps(back) && !rect.Overlaps(timer),
                    "pot/seat " + k + " " + amount);
            }
        }
        if (pools > 0) CheckPiles(t, pools, small, scale);
        for (int i = 0; i < pools; i++)
        {
            var tile = t.PoolAt(i);
            Check(tile.width > 46 && tile.height > 23, "pool size " + i);
            for (int j = 0; j < i; j++) Check(!tile.Overlaps(t.PoolAt(j)), "merged stacks");
        }
        for (int i = 0; i < 9; i++)
        {
            var c = t.Points[i]; float d = i == 0 ? t.Hero : t.Diameter;
            var clock = Box(c - new Vector2(0, .45f * d + t.ClockHeight / 2), t.CountdownWidth(QuickTable.MaxAwaySeconds), t.ClockHeight);
            var seat = Box(c, d, d);
            var shown = i == 0 ? seat : Box(c - new Vector2(0, d * .1f), 1.24f * d, .82f * d);
            var backs = Box(c + new Vector2(.5f * d, .24f * d), .406f * d, .318f * d);
            Check(!clock.Overlaps(pool) && !seat.Overlaps(pool) && !shown.Overlaps(pool) && (i == 0 || !backs.Overlaps(pool)), "pool/seat " + i);
            Check(Fits(clock, w, h) && !clock.Overlaps(score) && !clock.Overlaps(tools) && !clock.Overlaps(stake) && !clock.Overlaps(board), "clock " + i);
            Check(Fits(shown, w, h) && !shown.Overlaps(board) && !shown.Overlaps(score) && !shown.Overlaps(tools), "open " + i);
            if (i != 0) Check(!shown.Overlaps(pocket) && !shown.Overlaps(head) && !seat.Overlaps(pocket) && !seat.Overlaps(stake), "hero/rival " + i);
            if (i != 0) Check(Fits(backs, w, h) && !backs.Overlaps(board) && !backs.Overlaps(tools) && !backs.Overlaps(pocket) && !backs.Overlaps(head), "backs " + i);
            for (int j = 0; j < 9; j++) if (j != i)
            {
                float otherD = j == 0 ? t.Hero : t.Diameter;
                var other = Box(t.Points[j], otherD, otherD);
                var exposed = j == 0 ? other : Box(t.Points[j] - new Vector2(0, otherD * .1f), 1.24f * otherD, .82f * otherD);
                var otherBacks = Box(t.Points[j] + new Vector2(.5f * otherD, .24f * otherD), .406f * otherD, .318f * otherD);
                Check(!seat.Overlaps(other) && !shown.Overlaps(exposed), "seats " + i + "/" + j);
                Check(!clock.Overlaps(other) && (j == 0 || !clock.Overlaps(otherBacks)), "clock/seat " + i + "/" + j);
            }
        }
    }
    // The 20 → 60 transition used to enlarge every chip. Exercise all
    // tiers against the same one-chip reference, including narrow side pots.
    static void CheckPiles(TableLayout layout, int pools, bool small, float scale)
    {
        var tile = layout.PoolAt(0);
        var area = pools == 1 ? new Rect(0, 0, Mathf.Min(tile.width, tile.height * 2.2f) * .90f, tile.height * .89f)
            : layout.SidePotGraphic(tile);
        Check(Fits(area, tile.width, tile.height), "chip area inside pot");
        if (pools > 1 && tile.width < 84)
            Check(tile.height - area.yMax >= 8, "room for amount below chips");
        float expectedPixels = Mathf.Round((small ? 13 : 19) * scale);
        foreach (int amount in new[] { 20, 60, 100, 250, 500, 1000, 2000 })
        {
            var pile = new TableLayout.ChipPile(amount, layout.ChipDiameter, area.width, area.height);
            Check(Math.Abs(pile.Diameter * scale - expectedPixels) < .001f, "fixed chip diameter");
            Check(pile.Count == PotLayer.ChipCount(amount), "pot tier");
            for (int j = 0; j < pile.Count; j++)
            {
                var offset = pile.Offset(j);
                Check(Mathf.Abs(offset.x) * 2 + pile.Diameter <= area.width + .001f &&
                      Mathf.Abs(offset.y) * 2 + pile.Diameter <= area.height + .001f, "chip fits");
                if (j % pile.Columns != 0) Check(offset.x > pile.Offset(j - 1).x, "distinct columns");
                if (j >= pile.Columns) Check(offset.y > pile.Offset(j - pile.Columns).y, "distinct rows");
                if (j == 0) Check(Mathf.Abs(offset.x + pile.Offset(pile.Columns - 1).x) < .001f, "centred first row");
            }
        }
    }

    // A straight projection must always advance, including vertical sends.
    static void CheckPaths()
    {
        var layout = new TableLayout(646, 339, false, true, 2);
        scope = "reaction paths";
        foreach (var a in layout.Points)
            foreach (var b in layout.Points)
            {
                if (a == b) continue;
                float last = 0;
                for (int i = 0; i <= 24; i++)
                {
                    var point = TableLayout.ReactionPoint(a, b, i / 24f, 646, 339, 32);
                    var v = b - a;
                    float distance = Vector2.Dot(point - a, v.normalized);
                    Check(distance >= last - .001f && distance <= v.magnitude + .001f, "monotone flight");
                    Check((point - a - v.normalized * distance).magnitude <= Mathf.Min(48, v.magnitude * .1f) + .001f, "shallow arc");
                    if (i == 0 || i == 24) Check(Vector2.Distance(point, i == 0 ? a : b) < .001f, "avatar endpoints");
                    last = distance;
                }
            }

        // The same physical seat retains its position in private and public views.
        scope = "sparse table";
        foreach (var set in new[] { new[] { 4, 6, 0 }, new[] { 4, 5, 6, 0 }, new[] { 4, 5, 6, 7, 8, 0, 1, 2, 3 } })
        {
            var view = new TableView { Seats = new Seat[set.Length] };
            var hand = new HandRecord { Online = true, StartingSeats = set };
            hand.Frames.Add(view);
            Check(hand.RestoreNames(), "roster");
            int seat = Array.IndexOf(set, 6);
            Check(layout.Position(view, 0) == layout.Points[0], "own group");
            Check(layout.Position(view, seat) == layout.Points[2], "seat 7 from 5");
            view.Spectating = true;
            Check(layout.Position(view, seat) == layout.Points[6], "public seat 7");
        }
    }
    // A wide mixed nickname used to be placed under the neighbouring
    // empty seat, with its tail far from the intended recipient.
    static void CheckReactionBubbles()
    {
        scope = "reaction bubbles";
        var table = new TableLayout(1362, 516, false, false, 1);
        var face = Box(table.Points[4], table.Diameter, table.Diameter);
        var vacant = Box(table.Points[3], table.Diameter * .8f, table.Diameter * .8f);
        var right = Box(table.Points[5], table.Diameter * .8f, table.Diameter * .8f);
        var backs = new Rect(face.xMax - 14, face.center.y + 7, 32, 24);
        Func<Rect, bool> clear = r => !r.Overlaps(vacant) && !r.Overlaps(right) &&
            !r.Overlaps(backs) && r.yMax < face.yMax + 1;
        Check(TableLayout.AttachedReaction(face, 219, 45, 1362, 516, clear).width == 0,
            "retry smaller before moving far away");
        var bubble = TableLayout.AttachedReaction(face, 161, 45, 1362, 516, clear);
        Check(bubble.width == 161 && clear(bubble) && Mathf.Abs(bubble.y - (face.center.y - 22.5f)) < .01f &&
            Mathf.Abs(bubble.xMax + 9 - face.xMin) < .01f, "mixed nickname beside recipient");

        // Both sides can be blocked. Slide along the top or bottom edge
        // while keeping the tail over the face and avoiding the wager.
        var top = new Rect(106, 25, 71, 71);
        var wager = new Rect(169, 100, 20, 28);
        var below = TableLayout.AttachedReaction(top, 83, 40, 390, 578,
            r => r.yMin >= top.yMax && !r.Overlaps(wager));
        Check(below.width > 0 && below.xMax < top.center.x + 41.5f &&
            below.xMax >= top.center.x + 9 && below.yMin == top.yMax + 9, "tail remains aligned after a slide");
        Check(TableLayout.AttachedReaction(top, 44, 40, 390, 578, r => false).width == 0, "respect full obstruction");
    }
    static void Main()
    {
        CheckPaths();
        CheckReactionBubbles();
        foreach (float w in new[] { 320, 340, 360, 375, 390, 414, 430, 480, 540, 568, 600, 640, 667, 720, 768, 800, 812, 844, 896, 912, 940, 1024, 1080, 1280, 1366, 1600, 1920, 2560 })
            foreach (float h in new[] { 320, 360, 375, 390, 414, 480, 540, 550, 568, 620, 640, 667, 720, 768, 800, 844, 896, 932, 1024, 1080, 1280, 1366, 1920 })
                if (w / h > .39 && w / h < 2.65)
                    foreach (int layers in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 }) Screen(w, h, layers);
        Console.WriteLine("Tested " + total + " checks. Failures " + failures);
        Environment.ExitCode = failures == 0 ? 0 : 1;
    }
}
