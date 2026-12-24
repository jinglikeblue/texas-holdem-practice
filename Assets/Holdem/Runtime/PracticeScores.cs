using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Holdem
{
    // The scrollable report and both exports share one completed server snapshot.
    public sealed partial class PracticeGame
    {
        RoomScores scores;
        readonly List<RoomBuyIn> scoreParts = new List<RoomBuyIn>();
        // Selection follows a visit, not a row index. Joining or leaving can reorder the list.
        int? scoreDetail;
        ScorePosition summaryPosition, detailPosition;
        bool fetchingScores, refreshAfterScores;
        bool pendingTableSummary, automaticTableSummary;
        double scoresDeadline;
        string scoreRequestId;
        Label scoreTime;
        long shownSecond;
        bool buildingImage;

        // Keep a row and its fractional offset across redraws and screen rotation.
        // Summary rows can reorder. Personal entries are numbered oldest first
        // in the ledger but displayed newest first.
        struct ScorePosition
        {
            int anchor;
            float row;

            public void Remember(RoomScores snapshot, PlayerScore person, float offset)
            {
                row = offset;
                int first = Mathf.FloorToInt(row);
                anchor = person == null ? snapshot.Players[first].Visit : person.Entries.Count - first;
            }

            public float Restore(RoomScores snapshot, PlayerScore person)
            {
                if (row <= 0) return 0;
                int key = anchor;
                int first = person == null ? snapshot.Players.FindIndex(p => p.Visit == key) : person.Entries.Count - key;
                return first < 0 ? row : first + (row - Mathf.Floor(row));
            }
        }

        // The room clock belongs only to the live panel, never the exported rows.
        void UpdateScoreTime()
        {
            if (scoreTime == null || room == null || modal != Window.Scores) return;
            long ms = RoomPlayMs;
            if (shownSecond == ms / 1000) return;
            shownSecond = ms / 1000;
            scoreTime.text = "累计牌局时长  " + RoomProtocol.Duration(ms);
        }

        void ClearScores(bool keepExport = false)
        {
            pendingTableSummary = automaticTableSummary = false;
            scoreRequestId = null;
            scoreDetail = null;
            summaryPosition = detailPosition = default;
            scores = null;
            scoreParts.Clear();
            fetchingScores = refreshAfterScores = false;
            if (!keepExport) ResetScoreDelivery();
        }

        // Only a live table returning to its lobby schedules a summary. Never
        // re-open it on roster updates or after dismissing it and reconnecting.
        void TrackTableSummary(RoomMessage previous, RoomMessage next)
        {
            if (next.Playing || !next.CanScore) pendingTableSummary = false;
            else if (previous?.Playing == true && previous.CanScore)
                pendingTableSummary = modal != Window.Scores;

            // Give a new deal the screen back, without closing a manually
            // requested report or interrupting an export or error dialog.
            if (next.Playing && automaticTableSummary)
            {
                automaticTableSummary = false;
                if (modal == Window.Scores && !buildingImage && !showExportIssue && scoreDetail == null)
                {
                    ClearScores(keepExport:true);
                    Close();
                }
            }
        }

        void ShowPendingTableSummary()
        {
            if (!pendingTableSummary || modal != Window.None || ExitOverlay || retrying || connecting ||
                room == null || room.Playing || !room.CanScore || wire == null || wire.Closed) return;
            OpenScores();
            automaticTableSummary = true;
        }

        void OpenScores()
        {
            if (room == null || !room.CanScore || retrying || WaitingForSeat) return;
            ClearScores(keepExport:true);
            Open(Window.Scores);
            RefreshScores();
        }

        void RefreshScores()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (modal == Window.QuickReport) { ReadTableReport(); return; }
#endif
            if (modal != Window.Scores || room == null || retrying) return;
            if (fetchingScores) { refreshAfterScores = true; return; }
            fetchingScores = true;
            scoresDeadline = Now + 8;
            scoreParts.Clear();
            dirty = true;
            scoreRequestId = Guid.NewGuid().ToString("N");
            SendRoom(new RoomCommand { Op = "scores", Id = scoreRequestId });
        }

        void ReceiveScores(RoomMessage packet)
        {
            if (modal != Window.Scores || !fetchingScores || room == null || packet.Code != room.Code || packet.RequestId != scoreRequestId) return;
            if (packet.BuyIns != null) scoreParts.AddRange(packet.BuyIns);
            if (packet.MoreScores) return;
            fetchingScores = false;
            scores = new RoomScores(packet.Code, packet.Hand, scoreParts.ToArray(), room.Members, room.Observers);
            scoreParts.Clear();
            dirty = true;
            if (refreshAfterScores)
            {
                refreshAfterScores = false;
                RefreshScores();
            }
        }

        void ShowScoreSummary()
        {
            scoreDetail = null;
            dirty = true;
        }

        void ScoreRequestFailed()
        {
            fetchingScores = refreshAfterScores = false;
            scoreParts.Clear();
            scores = null;
            dirty = true;
        }

        static string SignedScore(long value) => (value > 0 ? "+" : "") + value.ToString("N0");
        static Color ScoreColor(long value) => value > 0 ? Profit : value < 0 ? Loss : White;

        void ScorePanel()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (showExportIssue) { ExportIssuePanel(); return; }
#endif
            bool small = portrait || compact;
            var selected = scoreDetail.HasValue ? scores?.Players.Find(p => p.Visit == scoreDetail.Value) : null;
            bool details = selected != null;
            if (!details) scoreDetail = null;
            PlayerScore totals = selected ?? scores?.Total;
            bool quick = QuickRoom || modal == Window.QuickReport;
            string code = room?.Code ?? scores?.Code;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (modal == Window.QuickReport) code = editingTable.Code;
#endif
            string title = details ? totals.DisplayName + " · 带入明细" :
                (modal == Window.QuickReport ? "房间统计 · " : "房间积分 · ") + code;
            Dialog(portrait ? 552 : compact ? 866 : 1030, portrait ? 798 : compact ? 470 : 682, "", Close);
            float titleWidth = portrait ? pw - 2 * Pad - 49 : pw * .55f;
            var heading = Left(panel, title, Pad, portrait ? 1 : 0, titleWidth, portrait ? 34 : TitleH,
                portrait ? 18 : Font + 4, White, true);
            FitNickname(heading, title, titleWidth, portrait ? 18 : Font + 4, true, inspect:details);
            scoreTime = portrait ? Left(panel, "", Pad, 31, titleWidth, 27, 14, Mint) :
                Right(panel, "", pw * .51f, 0, pw * .49f - 71, TitleH, compact ? 14 : 17, Mint);
            scoreTime.name = "room-duration";
            shownSecond = -1;
            UpdateScoreTime();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (modal == Window.QuickReport)
                scoreTime.text = editingTable.Name + (editingTable.Closed ? " · 已归档" : " · 入座即玩");
#endif
            float w = pw - 2 * Pad, fs = compact ? 14 : portrait ? 15 : 18;
            if (scores == null)
            {
                Text(panel, fetchingScores ? "正在读取房间积分…" : "积分读取失败，请检查服务版本或重试",
                    Pad, ph / 2 - 43, w, 50, Font, Muted);
                if (!fetchingScores)
                    Tap(panel, "score-retry", "重试", pw / 2 - 72, ph / 2 + 24, 144, 47, Font, RefreshScores);
                return;
            }

            float bandH = compact ? 53 : portrait ? 67 : 82;
            float headH = compact ? 29 : portrait ? 38 : 44;
            float bandY = TitleH + (compact ? 6 : 10);
            var band = Box(panel, Pad, bandY, w, bandH, Back, 10);
            string[] labels = { "累计带入", "已带出", "在桌余额", "本手已投" };
            long[] counts = { totals.BuyIn, totals.CashOut, totals.Balance, totals.Pending };
            float part = w / labels.Length;
            for (int k = 0; k < counts.Length; k++)
            {
                if (k > 0) Box(band, k * part, bandH * .19f, 1, bandH * .62f, Line);
                Text(band, labels[k], part * k, 1, part, bandH * .46f, fs - 2, Muted);
                string value = counts[k].ToString("N0");
                Text(band, value, part * k, bandH * .43f, part, bandH * .49f,
                    Mathf.Min(fs + 4, (part - 6) / value.Length * 1.54f),
                    k == 0 ? Gold : White, TextAnchor.MiddleCenter, true);
            }

            float btnH = compact ? 43 : portrait ? 49 : 53;
            float bottomY = ph - btnH - (compact ? 10 : 18);
            float noteH = compact ? 40 : portrait ? 59 : 48;
            float top = bandY + bandH + 4;
            float rowY = top + headH, areaH = bottomY - noteH - rowY;
            int count = details ? totals.Entries.Count : scores.Players.Count;
            // Fit whole rows at the top and bottom, including two-line entries on small screens.
            float minRow = quick && details ? (portrait ? 70 : 48) : portrait ? 52 : 37;
            int capacity = Mathf.Max(1, Mathf.FloorToInt(areaH / minRow));
            float rowWidth = count > capacity ? w - 18 : w;
            string[] columns = portrait ?
                new[] { details ? "带入明细" : "玩家 #序号", "带入", "带出", "净盈亏" } :
                new[] { details ? "时间 · 座位" : "玩家 #序号", details ? "参与手次" : "状态",
                    details ? "类型" : "笔数", "手数", "带入", "带出", "余额", "已投", "净盈亏" };
            if (quick && portrait && !details) columns[0] = "玩家 #身份";
            if (quick && !portrait)
            {
                columns[0] = details ? "第几次 · 座位" : "玩家 #身份";
                columns[1] = details ? "状态或原因" : "状态";
                columns[2] = details ? "类型" : "次数";
            }
            ScoreCells(panel, Pad, top, rowWidth, headH, columns, 0, fs - 1, true);
            Box(panel, Pad, rowY - 1, w, 1, Line);
            if (count == 0)
            {
                summaryPosition = default;
                Text(panel, "还没有玩家带入筹码", Pad, rowY + areaH * .32f, w, 32, fs + 2, White, TextAnchor.MiddleCenter, true);
                Text(panel, "首次发牌时记入带入金额", Pad, rowY + areaH * .32f + 32, w, 27, fs, Muted);
            }
            else ScoreList(scores, selected, quick, rowY, areaH, w, rowWidth, capacity, fs);

            string summary = details ? totals.Entries.Count + " 笔 · 净盈亏 " + SignedScore(totals.Net) :
                count + (quick ? " 人 · " : " 人次 · ") + totals.Entries.Count + " 笔 · 点玩家看明细";
            string hint = OnlineTable && View.YourTurn ? "轮到你行动" : quick ? "全房净额 " + SignedScore(scores.Total.Net) : "第 " + scores.Hand + " 手";
            Text(panel, summary + (portrait ? "\n" : "    ") + (scores.Hand == 0 ? "尚未发牌" : hint) + " · 只计已结算盈亏",
                Pad, bottomY - noteH, w, portrait ? 55 : noteH, small ? 13 : 16, OnlineTable && View.YourTurn ? Gold : Muted);

            float backW = portrait ? w * .28f : compact ? 96 : 132;
            float csvW = portrait ? w * .28f : compact ? 98 : 120;
            float pngW = portrait ? w - backW - csvW - 12 : compact ? 116 : 164;
            string leftTitle = details ? "返回汇总" : locatingScore ? "正在打开…" : lastScoreFile != null ? "打开目录" : "刷新";
            var leftAction = Tap(panel, "score-left", leftTitle, Pad, bottomY, backW, btnH, fs, () => {
                if (details) ShowScoreSummary();
                else if (lastScoreFile != null) LocateScore();
                else RefreshScores();
            });
            leftAction.SetEnabled(details || !locatingScore);
            if (!details && lastScoreFile != null) leftAction.tooltip = lastScoreFile;
            bool canExport = scores.Players.Count > 0 && !fetchingScores && !buildingImage && !locatingScore;
            Tap(panel, "score-export", "导出 CSV", pw - Pad - csvW - pngW - (portrait ? 6 : 8),
                bottomY, csvW, btnH, fs, ExportScores).SetEnabled(canExport);
            var image = Tap(panel, "score-png", buildingImage ? "生成中…" : "导出图片", pw - Pad - pngW,
                bottomY, pngW, btnH, fs, ExportImage, "primary");
            image.tooltip = details ? "导出该玩家全部带入明细" : "导出全房间所有玩家的汇总长图";
            image.SetEnabled(canExport && !buildingImage);
        }

        void ScoreList(RoomScores snapshot, PlayerScore selected, bool quick, float top, float height,
                       float width, float rowWidth, int capacity, float fs)
        {
            int count = selected?.Entries.Count ?? snapshot.Players.Count;
            float step = height / capacity;
            var scroll = Scroll(top, height, width, out var list);
            scroll.name = "score-scroll";
            list.style.width = rowWidth;
            list.style.height = count * step;
            float limit = Mathf.Max(0, count - capacity) * step;
            if (count <= capacity) scroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            var position = selected == null ? summaryPosition : detailPosition;
            float offset = Mathf.Clamp(position.Restore(snapshot, selected) * step, 0, limit);

            // A gesture can finish on the original button after dragging back to it.
            // Let ScrollView handle movement and suppress that button's click.
            Vector2 down = default;
            bool moved = false;
            scroll.RegisterCallback<PointerDownEvent>(e => {
                down = e.position;
                moved = false;
            }, TrickleDown.TrickleDown);
            scroll.RegisterCallback<PointerMoveEvent>(e => {
                if (e.pressedButtons != 0 && ((Vector2)e.position - down).sqrMagnitude > 64) moved = true;
            }, TrickleDown.TrickleDown);
            void Select(int visit)
            {
                if (moved) return;
                scoreDetail = visit;
                detailPosition = default;
                dirty = true;
            }

            // Persistent rooms have no fixed history length. Keep only the visible
            // rows and one viewport of extra rows on either side in the visual tree.
            int from = 0, to = 0;
            void ShowRows(float y)
            {
                y = Mathf.Clamp(y, 0, limit);
                if (selected == null) summaryPosition.Remember(snapshot, null, y / step);
                else detailPosition.Remember(snapshot, selected, y / step);
                int first = Mathf.FloorToInt(y / step);
                int end = Mathf.Min(count, Mathf.CeilToInt((y + height) / step));
                if (first >= from && end <= to) return;
                from = Mathf.Max(0, first - capacity);
                to = Mathf.Min(count, end + capacity);
                list.Clear();
                for (int i = from; i < to; i++)
                    ScoreRow(list, snapshot, selected, quick, i, rowWidth, step, fs, Select);
            }

            // Apply the saved position once the scroller knows its bounds, before
            // the first repaint. A live score update must not flash the first row.
            void Restore(GeometryChangedEvent change)
            {
                if (change.newRect.height <= 0) return;
                list.UnregisterCallback<GeometryChangedEvent>(Restore);
                scroll.scrollOffset = new Vector2(0, offset);
            }
            ShowRows(offset);
            if (offset > 0) list.RegisterCallback<GeometryChangedEvent>(Restore);
            scroll.verticalScroller.valueChanged += ShowRows;
        }

        void ScoreRow(VisualElement list, RoomScores snapshot, PlayerScore totals, bool quick, int index,
                      float w, float step, float fs, Action<int> select)
        {
            bool details = totals != null;
            float y = index * step;
            VisualElement row;
            string name, status, info, countLabel;
            long amount, outflow, balance, pendingBet, profit;
            int hands;
            if (details)
            {
                int ordinal = totals.Entries.Count - index;
                var entry = totals.Entries[ordinal - 1];
                row = Box(list, 0, y, w, step, Clear);
                row.name = "score-entry-" + index;
                string time = RoomScores.LocalTime(entry.StartedAt, "HH:mm");
                string range = entry.FirstHand == entry.LastHand ? "第 " + entry.FirstHand + " 手" :
                    entry.FirstHand + "–" + entry.LastHand + " 手";
                name = time + " · " + entry.Seat + "号";
                status = range;
                countLabel = entry.Late ? "中途" : "开桌";
                info = range + " · " + countLabel + " · " + entry.StatusText;
                if (quick)
                {
                    // Preserve both timestamps and the original exit reason
                    // even when another visit now owns the same seat.
                    name = "第" + ordinal + (portrait ? "次·" : "次 · ") + entry.Seat + "号";
                    status = entry.StatusText;
                    info = "入 " + RoomScores.LocalTime(entry.StartedAt, "MM-dd HH:mm:ss") + "    " +
                        (entry.ClosedAt == 0 ? "尚未离桌" : "出 " + RoomScores.LocalTime(entry.ClosedAt, "MM-dd HH:mm:ss"));
                    if (portrait) info += "  " + status;
                }
                amount = entry.Amount; outflow = entry.CashOut; balance = entry.Balance;
                pendingBet = entry.Pending; profit = entry.Net; hands = entry.Hands;
            }
            else
            {
                var person = snapshot.Players[index];
                row = Tap(list, "score-player-" + index, "", 0, y, w, step, 1, () => select(person.Visit), "bare");
                name = person.DisplayName;
                status = person.Status;
                countLabel = person.Entries.Count.ToString();
                hands = person.Hands;
                info = status + " · " + countLabel + " 笔 · " + hands + " 手";
                amount = person.BuyIn; outflow = person.CashOut; balance = person.Balance;
                pendingBet = person.Pending; profit = person.Net;
                Icon(row, "forward", w - (portrait || compact ? 16 : 20), (step - 16) / 2, 16, Muted);
            }
            string[] cells = portrait ? new[] { name, amount.ToString("N0"), outflow.ToString("N0"), SignedScore(profit) } :
                new[] { name, status, countLabel, hands.ToString(), amount.ToString("N0"), outflow.ToString("N0"),
                    balance.ToString("N0"), pendingBet.ToString("N0"), SignedScore(profit) };
            bool timed = quick && details;
            ScoreCells(row, 0, 0, w, portrait || timed ? step * .54f : step, cells, profit, fs, false);
            if (portrait || timed)
            {
                string sub = timed ? info : info + " · 余额 " + balance + " · 已投 " + pendingBet;
                Left(row, sub, 4, step * .49f, w - 15, step * .47f, portrait ? 12 : 13, Muted).style.whiteSpace = WhiteSpace.Normal;
            }
            Box(row, 0, step - 1, w, 1, Line);
        }

        void ScoreCells(VisualElement parent, float x, float y, float width, float h, string[] cells, long net, float fs, bool heading)
        {
            float[] sizes = portrait ? new[] { .30f, .22f, .22f, .26f } :
                new[] { .165f, .145f, .08f, .075f, .11f, .11f, .105f, .09f, .12f };
            width -= portrait || compact ? 18 : 23;
            for (int i = 0; i < cells.Length; i++)
            {
                float col = width * sizes[i];
                bool last = i == cells.Length - 1;
                Color color = heading ? Muted : last ? ScoreColor(net) : i == 1 && !portrait ?
                    (cells[i] == "在桌" ? Mint : cells[i] == "掉线" ? Gold : Muted) : White;
                float units = 0;
                foreach (char glyph in cells[i]) units += glyph > 255 ? 1f : glyph == ' ' ? .3f : .63f;
                float maxSize = (col - 6) / Mathf.Max(1, units);
                var cell = Text(parent, cells[i], x + 3, y, col - 6, h, Mathf.Min(fs, maxSize), color,
                    i == 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight, !heading && (last || i == 0));
                if (!heading && i == 0)
                {
                    // A detail label contains an ordinal or a timestamp. Scale the
                    // actual bold text instead of abbreviating or losing digits.
                    if (scoreDetail.HasValue) FitScoreIdentifier(cell);
                    else FitNickname(cell, cells[i], col - 6, fs, true);
                }
                x += col;
            }
        }

        static void FitScoreIdentifier(Label label)
        {
            label.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                float available = label.contentRect.width - 3;
                if (label.panel == null || available <= 0) return;
                float measured = label.MeasureTextSize(label.text, 0, VisualElement.MeasureMode.Undefined,
                    0, VisualElement.MeasureMode.Undefined).x;
                if (measured > available) label.style.fontSize = label.resolvedStyle.fontSize * available / measured;
            });
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int HoldemDownloadScores(string name, string csv);
#endif
        string ScoresDirectory()
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return Path.Combine(string.IsNullOrEmpty(docs) ? Application.persistentDataPath : docs, "德州扑克练习室", "积分");
        }

        void ExportScores()
        {
            if (scores == null || fetchingScores || scores.Players.Count == 0) return;
            if (buildingImage || locatingScore) return;
            ResetScoreDelivery();
            try
            {
                int? visit = scoreDetail;
                string name = "Holdem-" + scores.Code + (visit.HasValue ? "-P" + visit.Value : "") +
                    "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".csv";
                string csv = scores.ToCsv(visit);
#if UNITY_WEBGL && !UNITY_EDITOR
                Notify(HoldemDownloadScores(name, csv) == 1 ? "积分表已提交下载" : "下载失败，请检查浏览器权限");
#else
                string path = Path.GetFullPath(Path.Combine(ScoresDirectory(), name));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(true))) writer.Write(csv);
                lastScoreFile = path;
                Notify(visit.HasValue ? "已导出该玩家积分，可从汇总页打开目录" : "已导出房间积分，可打开目录查看");
#endif
            }
            catch (Exception)
            {
                lastScoreFile = null;
                Notify("导出失败，请检查文件写入权限");
            }
        }
    }
}
