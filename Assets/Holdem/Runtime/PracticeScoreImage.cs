using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        static extern void HoldemBeginScoreCopy();
        [System.Runtime.InteropServices.DllImport("__Internal")]
        static extern void HoldemCancelScoreCopy();
        [System.Runtime.InteropServices.DllImport("__Internal")]
        static extern int HoldemDownloadPng(string filename, byte[] bytes, int count);
#endif

        // The score model is replaced, never amended, when the next snapshot arrives.
        // Retain this model and selection while the live table continues to run.
        void ExportImage()
        {
            if (buildingImage || locatingScore || scores == null || fetchingScores || scores.Players.Count == 0) return;
            PlayerScore person = scoreDetail.HasValue ? scores.Players.Find(p => p.Visit == scoreDetail.Value) : null;
            if (scoreDetail.HasValue && person == null) return;
            ResetScoreDelivery();
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemBeginScoreCopy();
#endif
            buildingImage = true;
            dirty = true;
            StartCoroutine(WriteScoreImage(scores, person, DateTime.Now));
        }

        IEnumerator WriteScoreImage(RoomScores snapshot, PlayerScore person, DateTime timestamp)
        {
            byte[] data = null, dib = null;
            try
            {
                foreach (int width in new[] { 1080, 864, 720 })
                {
                    if (width > SystemInfo.maxTextureSize) continue;
                    var work = RenderReport(snapshot, person, timestamp, width, (bytes, bitmap) => { data = bytes; dib = bitmap; });
                    try
                    {
                        while (true)
                        {
                            bool next;
                            try { next = work.MoveNext(); }
                            catch (Exception e)
                            {
                                Debug.LogWarning("积分图片绘制失败 " + width + " " + e.GetType().Name);
                                break;
                            }
                            if (!next) break;
                            yield return work.Current;
                        }
                    }
                    finally { (work as IDisposable)?.Dispose(); }
                    if (data != null) break;
                    yield return null;
                }
                if (data == null) { Notify("无法生成完整图片，请重试或导出 CSV"); yield break; }
                string file = "Holdem-" + snapshot.Code + (person == null ? "" : "-P" + person.Visit) +
                    "-" + timestamp.ToString("yyyyMMdd-HHmmss-fff") + ".png";
#if UNITY_WEBGL && !UNITY_EDITOR
                if (HoldemDownloadPng(file, data, data.Length) == 0) Notify("预览失败，请重试或导出 CSV");
#elif UNITY_STANDALONE_WIN && !UNITY_EDITOR
                pendingImage = new PendingImage { Name = file, Png = data, Dib = dib };
                yield return DeliverScoreImage(pendingImage, true, true);
#else
                try
                {
                    string folder = ScoresDirectory();
                    Directory.CreateDirectory(folder);
                    using (var stream = new FileStream(Path.Combine(folder, file), FileMode.CreateNew, FileAccess.Write))
                        stream.Write(data, 0, data.Length);
                    lastScoreFile = Path.Combine(folder, file);
                    Notify("已保存完整积分长图，可从汇总页打开目录");
                }
                catch (Exception) { Notify("图片保存失败，请检查权限或导出 CSV"); }
#endif
            }
            finally
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                HoldemCancelScoreCopy();
#endif
                buildingImage = false;
                dirty = true;
            }
        }

        // A dedicated, non-interactive document reuses the bundled Chinese font.
        // No menu, pagination, timer, invitation or card can enter the export.
        IEnumerator RenderReport(RoomScores snapshot, PlayerScore person, DateTime time, int width, Action<byte[], byte[]> complete)
        {
            float scale = width / 1080f;
            int count = person == null ? snapshot.Players.Count : person.Entries.Count;
            int bandRows = 6;
            int head = Mathf.RoundToInt(374 * scale), tail = Mathf.RoundToInt(126 * scale);
            int body = Mathf.RoundToInt(112 * scale), bandHeight = body * bandRows;
            int height = checked(head + body * count + tail);
            var target = new RenderTexture(width, bandHeight, 24, RenderTextureFormat.ARGB32);
            PanelSettings settings = null;
            GameObject sheet = null;
            Texture2D pixels = null;
            try
            {
                if (!target.Create()) throw new IOException("Score render texture");
                pixels = new Texture2D(width, bandHeight, TextureFormat.RGB24, false);
                settings = Instantiate(runtimePanel);
                settings.targetTexture = target;
                settings.scaleMode = PanelScaleMode.ConstantPixelSize;
                settings.scale = scale;
                settings.clearColor = true;
                settings.colorClearValue = Back;
                settings.SetScreenToPanelSpaceFunction(_ => new Vector2(-10000, -10000));
                sheet = new GameObject("ScoreExport") { hideFlags = HideFlags.HideAndDontSave };
                sheet.SetActive(false);
                var doc = sheet.AddComponent<UIDocument>();
                doc.panelSettings = settings;
                sheet.SetActive(true);
                var surface = doc.rootVisualElement;
                surface.pickingMode = PickingMode.Ignore;
                surface.AddToClassList("holdem");
                surface.styleSheets.Add(Resources.Load<StyleSheet>("Practice"));
                surface.style.flexGrow = 1;
                var total = person ?? snapshot.Total;
                using (var png = new ScorePng(width, height))
                {
                    for (int offset = -1; offset <= count;)
                    {
                        surface.Clear();
                        int rows;
                        if (offset < 0)
                        {
                            SheetHeading(surface, snapshot, person, total, time);
                            rows = head;
                            offset = 0;
                        }
                        else if (offset < count)
                        {
                            int take = Math.Min(bandRows, count - offset);
                            for (int i = 0; i < take; i++)
                                SheetEntry(surface, snapshot, person, i * body / scale, offset + i);
                            rows = body * take;
                            offset += take;
                        }
                        else
                        {
                            SheetFooter(surface, total);
                            rows = tail;
                            offset++;
                        }
                        // A complete layout and repaint must precede GPU readback on both players.
                        yield return null;
                        yield return null;
                        var old = RenderTexture.active;
                        try
                        {
                            RenderTexture.active = target;
                            pixels.ReadPixels(new Rect(0, bandHeight - rows, width, rows), 0, 0, false);
                        }
                        finally { RenderTexture.active = old; }
                        png.AppendBand(pixels.GetRawTextureData(), rows);
                    }
                    complete(png.Finish(), png.ClipboardDib);
                }
            }
            finally
            {
                if (sheet != null) { sheet.SetActive(false); Destroy(sheet); }
                if (settings != null) { settings.targetTexture = null; Destroy(settings); }
                if (pixels != null) Destroy(pixels);
                target.Release();
                Destroy(target);
            }
        }

        static void SheetHeading(VisualElement root, RoomScores report, PlayerScore person, PlayerScore totals, DateTime time)
        {
            Box(root, 0, 0, 1080, 9, Gold);
            Left(root, "德州扑克练习室", 42, 29, 520, 47, 26, Muted, true);
            Right(root, "房间 " + report.Code, 540, 29, 498, 47, 26, Muted);
            string title = person == null ? "房间积分汇总" : person.DisplayName + " · 带入明细";
            Left(root, title, 42, 79, 699, 71, title.Length > 16 ? 34 : 42, White, true);
            string count = (person == null ? report.Players.Count + (report.Grouped ? " 人 · " : " 人次 · ") : "") + totals.Entries.Count + " 笔";
            Right(root, count, 749, 80, 288, 70, 27, Gold, true);
            Left(root, "截至第 " + report.Hand + " 手", 42, 151, 451, 43, 24, Muted);
            Right(root, time.ToString("yyyy-MM-dd HH:mm"), 540, 151, 498, 43, 24, Muted);
            var band = Box(root, 40, 207, 1000, 102, Panel, 10);
            string[] labels = { "累计带入", "已带出", "在桌余额", "本手已投" };
            long[] numbers = { totals.BuyIn, totals.CashOut, totals.Balance, totals.Pending };
            for (int i = 0; i < 4; i++)
            {
                if (i > 0) Box(band, 250 * i, 18, 2, 66, Line);
                Text(band, labels[i], 250 * i, 5, 250, 42, 23, Muted);
                string number = numbers[i].ToString("N0");
                Text(band, number, 250 * i, 42, 250, 53, Mathf.Min(35, 346f / number.Length), i == 0 ? Gold : White,
                    TextAnchor.MiddleCenter, true);
            }
            Left(root, person == null ? report.Grouped ? "玩家 / 身份编号" : "玩家 / 入座序号" : "带入记录", 44, 316, 302, 55, 24, Muted);
            SheetMoney(root, 316, new[] {"带入", "带出", "余额", "已投", "净盈亏"}, 0, true);
        }

        static void SheetEntry(VisualElement root, RoomScores report, PlayerScore person, float y, int n)
        {
            var row = Box(root, 28, y, 1024, 112, n % 2 == 0 ? Hex(0x0E322D) : Hex(0x10382F));
            Box(row, 0, 0, 1024, 1, Line);
            string title, status, subtitle;
            long amount, cash, balance, pendingBet, net;
            if (person == null)
            {
                var p = report.Players[n];
                title = p.DisplayName;
                status = p.Status;
                subtitle = p.Entries.Count + " 笔 · " + p.Hands + " 手";
                amount = p.BuyIn; cash = p.CashOut; balance = p.Balance; pendingBet = p.Pending; net = p.Net;
            }
            else
            {
                int ordinal = person.Entries.Count - n;
                var e = person.Entries[ordinal - 1];
                title = "第 " + ordinal + " 笔";
                status = e.StatusText;
                subtitle = RoomScores.LocalTime(e.StartedAt, "MM-dd HH:mm") + " · " + e.Seat + " 号座 · " +
                    (e.Late ? "中途入座" : "开桌") + " · " + e.FirstHand + "–" + e.LastHand + " 手";
                if (e.Owner != 0)
                    subtitle = "入 " + RoomScores.LocalTime(e.StartedAt,"MM-dd HH:mm:ss") + "    " +
                        (e.ClosedAt == 0 ? "尚未离桌" : "出 " + RoomScores.LocalTime(e.ClosedAt,"MM-dd HH:mm:ss")) + "    " + e.Seat + " 号座";
                amount = e.Amount; cash = e.CashOut; balance = e.Balance; pendingBet = e.Pending; net = e.Net;
            }
            Left(root, title, 44, y + 8, 311, 52, Mathf.Min(32, 300f / title.Length), White, true);
            Left(root, status, 44, y + 59, 169, 40, 23, status == "在桌" ? Mint : Muted);
            Left(root, subtitle, 222, y + 59, 806, 40, 23, Muted);
            SheetMoney(root, y + 8, new[] {amount.ToString("N0"),cash.ToString("N0"),balance.ToString("N0"),
                pendingBet.ToString("N0"),SignedScore(net)}, net, false);
        }

        static void SheetMoney(VisualElement root, float y, string[] cells, long net, bool heading)
        {
            int[] end = { 488, 620, 751, 865, 1036 };
            int x = 359;
            for (int i = 0; i < end.Length; i++)
            {
                int w = end[i] - x;
                float fs = Mathf.Min(heading ? 24 : i == 4 ? 31 : 29, w * 1.48f / cells[i].Length);
                Right(root, cells[i], x, y, w, 52, fs, heading ? Muted : i == 4 ? ScoreColor(net) : White, !heading && i == 4);
                x = end[i] + 8;
            }
        }

        static void SheetFooter(VisualElement root, PlayerScore total)
        {
            Box(root, 36, 0, 1008, 2, Line);
            Left(root, "仅统计已结算盈亏", 43, 13, 489, 51, 25, Muted);
            Right(root, "净盈亏合计   " + SignedScore(total.Net), 529, 12, 509, 52, 31, total.Net == 0 ? Gold : ScoreColor(total.Net), true);
            Left(root, "本手已投暂不计输赢  ·  虚拟筹码", 43, 66, 994, 47, 23, Muted);
        }
    }
}
