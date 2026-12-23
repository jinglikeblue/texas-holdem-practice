#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // The list and details form one vertical scroller. Refreshes update the clock
    // in place, keeping keyboard focus, scroll position and confirmation input.
    public sealed partial class PracticeGame
    {
        float localScroll;

        void LocalButton(VisualElement parent, float x, float y, float w, float h, float font)
        {
            var button = Tap(parent, "local-services", "", x, y, w, h, font, OpenLocal);
            Text(button, "本地服务器", 0, 1, w - 3, h * .55f, font, White, TextAnchor.MiddleCenter, true);
            string count = ServiceCount();
            Text(button, count, 0, h * .53f, w - 3, h * .39f, font - 2, count == "0" ? Muted : Gold,
                TextAnchor.MiddleCenter, true).name = "local-count";
            button.tooltip = "查看本机房间服务及运行数量";
        }

        string OpState(WindowsService item)
        {
            if (Managing && targetService?.Port == item.Port)
            {
                if (CheckingStop) return "正在核对";
                if (Stopping) return "正在关闭";
                if (ManualStarting) return "正在启动";
            }
            return item.State;
        }

        void LocalPanel()
        {
            Dialog(860, 714, "本地服务器", Close);
            float width = pw - 2 * Pad;
            float w = width - 18;
            bool narrow = w < 495;
            float fs = narrow ? 14 : compact ? 15 : 17;
            float row = narrow ? 26 : 30;
            float refreshW = narrow ? 75 : 97;
            Tap(panel, "local-refresh", "刷新", pw - refreshW - 68, (TitleH - 41) / 2, refreshW, 41, fs,
                RefreshLocal).SetEnabled(!Managing);
            var scroll = Scroll(TitleH + 5, ph - TitleH - 15, width, out var content);
            scroll.name = "local-scroll";
            float previous = localScroll;
            scroll.verticalScroller.valueChanged += value => localScroll = value;
            if (previous > 0) scroll.schedule.Execute(() => scroll.scrollOffset = new Vector2(0, previous));
            float y = 0;
            Label LineOfText(string value, Color color, float height = 0, bool bold = false)
            {
                if (height == 0) height = row;
                var label = Left(content, value, 0, y, w, height, fs, color, bold);
                label.style.whiteSpace = WhiteSpace.Normal;
                y += height;
                return label;
            }
            var controller = BoardManager;
            var reader = BoardReader;
            var global = controller?.Info;
            bool waiting = uncertainId != null && uncertainBoard == global?.Board;
            bool writable = global?.DataPresent == true && !Managing && string.IsNullOrEmpty(global.BoardBlock);
            bool migration = global?.NeedsImport == true;
            string[] activePorts = global?.Ports?.Select(p => p.ToString()).ToArray() ??
                services?.Where(s => s.Running && s.BoardScope == "machine").Select(s => s.Port.ToString()).ToArray();
            string sourceText = LocalLeaderPort > 0 ? "当前查询端口 " + LocalLeaderPort :
                LeaderEndpoint == null ? "查询端口待确认" : "远程 " + LeaderEndpoint.Host + ":" + LeaderEndpoint.Port;
            var source = Left(content, sourceText, 0, y, narrow ? w : w - 195, row + 2, fs - 1, Muted);
            source.style.overflow = Overflow.Hidden;
            source.style.textOverflow = TextOverflow.Ellipsis;
            source.tooltip = sourceText;
            source.name = "local-source";
            if (narrow) y += row;
            var clockText = Left(content, "", narrow ? 0 : w - 195, y, narrow ? w : 195, row + 2, fs - 1, Muted);
            clockText.name = "local-check-time";
            if (!narrow) clockText.style.unityTextAlign = TextAnchor.MiddleRight;
            UpdateCheckLabel();
            y += row + 6;
            if (LocalLeaderPort == 0 && LeaderEndpoint != null)
                LineOfText("当前排行榜来自远程主机。这里仅管理本机数据。", Gold, narrow ? 45 : 29);
            if (!string.IsNullOrEmpty(serviceNote))
                LineOfText(serviceNote, Gold, narrow ? 54 : 32).name = "local-result";

            // The board is machine-wide. Its controls never follow a selected
            // process, and a read-only participant does not grant write access.
            float topBoard = y;
            var box = Box(content, 0, topBoard, w, 1, Back, 12);
            box.name = "machine-board";
            Border(box, Hex(0x357360));
            float bw = w - 26;
            y += 7;
            Left(content, "入座即玩共享榜", 13, y, bw * .58f, row + 5, fs + 2, Mint, true);
            string scope = services == null ? "检查中…" : activePorts?.Length > 0 ? activePorts.Length + " 个服务接入" : "未确认接入";
            Right(content, scope, 13 + bw * .46f, y, bw * .54f, row + 5, fs - 1, Muted);
            y += row + 5;
            void BoardLine(string text, Color ink, string key, float size = 0)
            {
                float fontSize = size > 0 ? size : fs - 1;
                float height = Mathf.Max(row - 3, Mathf.Ceil(text.Length * fontSize / bw) * (fontSize + 6));
                var line = Left(content, text, 13, y, bw, height, fontSize, ink);
                line.name = key;
                line.style.whiteSpace = WhiteSpace.Normal;
                y += height;
            }
            string totals = global == null || global.Total < 0 ? reader != null ? "只读 · 累计人数未知，管理需由内嵌服务授权" :
                services == null ? "正在核实接入服务…" : "请先启动已接入的服务，再查看共享排名" :
                $"上榜 {global.Ranked} 人    累计 {global.Total} 个昵称";
            BoardLine(totals, White, "local-totals", fs);
            if (activePorts?.Length > 0)
                BoardLine("接入端口  " + string.Join("、", activePorts), Muted, "board-ports");
            if (global != null)
            {
                BoardLine(global.FileState + (global.DataPresent ? $"   ·   代次 {global.Epoch}   版本 {global.Content}" : ""),
                    string.IsNullOrEmpty(global.BoardBlock) && !migration ? Muted : Gold, "board-status");
                if (!string.IsNullOrEmpty(global.Backup))
                {
                    string file = Path.GetFileName(global.Backup);
                    var link = Tap(content, "local-backup", "", 13, y, bw, 34, fs - 2,
                        () => CopyRoomValue(global.Backup), "bare");
                    var label = Left(link, "上次备份  " + file, 0, 0, bw - 65, 32, fs - 3, Muted);
                    label.style.overflow = Overflow.Hidden;
                    label.style.textOverflow = TextOverflow.Ellipsis;
                    Right(link, "复制路径", bw - 70, 0, 68, 32, fs - 2, Mint);
                    link.tooltip = global.Backup;
                    y += 34;
                }
                string note = migration ? global.ImportBlock : global.ClearBlock;
                if (!string.IsNullOrEmpty(note) && note != global.FileState)
                    BoardLine(note, Gold, "board-block");
            }
            y += 5;
            float buttonW = (bw - 14) / 3, bf = narrow ? 13 : fs - 1;
            Tap(content, "local-ranks", "查看排名", 13, y, buttonW, 43, bf, () => QueryRanks(reader.Port))
                .SetEnabled(!Managing && reader != null && !migration);
            Tap(content, "local-folder", "打开总榜目录", 20 + buttonW, y, buttonW, 43, bf,
                () => RunLocal("directory", controller)).SetEnabled(!Managing && global?.DataPresent == true);
            Tap(content, "local-clear", waiting ? "查询结果" : "清空共享榜", 27 + buttonW * 2, y, buttonW, 43, bf,
                () => { if (waiting) RunLocal("result", controller); else AskLocal("clearShared", controller); },
                waiting ? "" : "danger").SetEnabled(writable && (waiting || string.IsNullOrEmpty(global?.ClearBlock)));
            y += 50;
            if (migration && !waiting)
            {
                Tap(content, "local-preview", "预览旧榜合并", 13, y, bw, 43, bf, () => RunLocal("preview", controller), "primary")
                    .SetEnabled(writable && string.IsNullOrEmpty(global.ImportBlock));
                y += 49;
            }
            if (Managing && !ManualStarting && !Stopping && !CheckingStop)
                BoardLine(localOp == "preview" ? "正在核对旧流水…" : localOp == "result" ? "正在查询操作记录…" :
                    "正在核对共享榜，请稍候…", Gold, "board-progress");
            y += 5;
            box.style.height = y - topBoard;
            y += 6;
            LineOfText("本机房间服务", White, row + 6, true);
            if (services != null)
            {
                int columns = Math.Min(services.Length, narrow ? 2 : w < 685 ? 3 : 4);
                float gap = 9, cell = (w - (columns - 1) * gap) / columns;
                for (int i = 0; i < services.Length; i++)
                {
                    var item = services[i];
                    bool active = chosenPort == item.Port;
                    float top = y + (i / columns) * 73;
                    var tab = Tap(content, "local-port-" + item.Port, "", (i % columns) * (cell + gap), top, cell, 64,
                        fs, () => { chosenPort = item.Port; serviceNote = null; defaultSelection = false; dirty = true; });
                    if (active) { Border(tab, Mint, 2); tab.style.backgroundColor = Hex(0x205B49); }
                    string label = item.Port + (item.Port == LocalLeaderPort ? " · 当前榜单" : "");
                    Text(tab, label, 0, 3, cell - 4, 27, fs, active ? White : Muted, TextAnchor.MiddleCenter, true);
                    string state = OpState(item) + ((item.Running || item.Stopped) && !Managing ? " · " + item.Scope : "");
                    Text(tab, state, 0, 31, cell - 4, 24, fs - 2, item.Running ? Mint : item.Free ? Muted : Gold);
                }
                y += ((services.Length + columns - 1) / columns) * 73;
            }
            var s = selected;
            if (s == null) LineOfText("检查中…", Muted);
            else
            {
                var info = s.Info;
                bool manage = s.Managed && !Managing;
                bool start = (s.Stopped || s.Free && (s.Port == localPort || s.Port == PreviewPort)) && !Managing &&
                    (s.Port != localPort || !StartingWebShare && !OpeningLocalRoom);
                bool stop = manage && string.IsNullOrEmpty(info.StopBlock);
                string mode = s.Stopped ? "已停止 · 托盘保留" : s.CanMaintain ? "内嵌服务 · 可管理" :
                    s.Managed ? s.Port == 18763 ? "本机试玩 · 可启停" : "托盘服务 · 可启停" :
                    s.Free ? (s.Port == PreviewPort ? "本机试玩 · 未运行" : "可按需启动") : !s.Running ? "无法管理" : "只读 · 未获授权";
                LineOfText("端口 " + s.Port + "    " + mode, White, row + 10, true).name = "local-mode";
                float half = (w - 10) * .5f;
                bool activeTarget = targetService?.Port == s.Port;
                Tap(content, "local-start", ManualStarting && activeTarget ? "正在启动…" : "启动服务器",
                    0, y, half, 46, fs, () => AskLocal("start", s), start ? "primary" : "").SetEnabled(start);
                string stopText = CheckingStop && activeTarget ? "正在核对…" : Stopping && activeTarget ? "正在关闭…" :
                    info?.NeedsStopConfirmation == true ? "强制关闭" : "关闭服务器";
                Tap(content, "local-stop", stopText, half + 10, y, half, 46, fs,
                    () => RunLocal("checkStop", s), stop ? "danger" : "").SetEnabled(stop);
                y += 54;
                if (s.Managed && info.CanManageTables)
                {
                    Tap(content, "local-tables", "房间管理", 0, y, w, 46, fs,
                        () => OpenTableManager(s), "learn").SetEnabled(!Managing);
                    y += 54;
                }
                if (s.Managed && info.Rooms > 0)
                {
                    string presence = $"在线 {info.Online} 人  ·  离线 {info.Offline} 人";
                    string hint = info.NeedsStopConfirmation ? "强制关闭前需确认" : "停服取消保座，常驻桌配置保留";
                    LineOfText(presence + (narrow ? "\n" : "    ") + hint, Gold, narrow ? 50 : row).name = "local-presence";
                }
                if (!string.IsNullOrEmpty(info?.StopBlock)) LineOfText(info.StopBlock, Gold, narrow ? 46 : row);
                if (s.Stopped) LineOfText(s.Scope + "    PID " + s.Pid + "    原网页与数据配置保留", Muted, narrow ? 48 : row);
                if (s.Running)
                    LineOfText(s.BoardScope == "machine" ? "已接入本机共享榜" : s.BoardScope == "local" ? "独立榜" :
                        s.BoardScope == "unavailable" ? "共享榜不可用" :
                        s.Version != "未知" ? "旧版服务 · 请升级后查看新榜" : "榜单接入待确认", s.BoardScope == "machine" ? Mint : Gold);
                if (!s.Free && !s.Stopped)
                {
                    string Stamp() => s.Started <= 0 ? "未知" : DateTime.FromFileTime(s.Started).ToString("MM-dd HH:mm:ss");
                    string v = s.Version == null || s.Version == "未知" ? "未知" : "v" + s.Version;
                    string process = "PID " + (s.Pid > 0 ? s.Pid.ToString() : "未知") + "    启动 " + Stamp();
                    string app = "版本 " + v + "    协议 " + (s.Protocol > 0 ? s.Protocol.ToString() : "未知") +
                        "    网页 " + (info == null ? "未知" : info.WebReady ? "可用" : "缺失");
                    LineOfText(app + (narrow ? "\n" : "       ") + process, Muted, row * (narrow ? 2 : 1));
                    y += 8;
                    string Number(int? value) => value >= 0 ? value.Value.ToString("N0") : "未知";
                    var metrics = Box(content, 0, y, w, 66, Back, 9);
                    void Metric(int index, string caption, string value)
                    {
                        float cell = w / 4, x = cell * index;
                        if (index > 0) Box(metrics, x, 13, 1, 40, Line);
                        Text(metrics, caption, x, 4, cell, 25, fs - 2, Muted);
                        Text(metrics, value, x, 26, cell, 35, value == "未知" ? fs : fs + 4,
                            value == "未知" ? Muted : White, TextAnchor.MiddleCenter, true);
                    }
                    Metric(0, "房间", Number(info?.Rooms));
                    Metric(1, "共享 PC", Number(info?.Shares));
                    Metric(2, "手动保持", Number(info?.Holds));
                    Metric(3, "待写入", Number(info?.Pending));
                    y += 73;
                    if (s.Managed)
                    {
                        string why = (info.Rooms > 0 ? "房间或保留座位  " : "") + (info.Shares > 0 ? "网页共享  " : "") +
                            (info.Holds > 0 ? "手动保持" : "");
                        if (why.Length == 0) why = info.Pending > 0 || !string.IsNullOrEmpty(info.Message) ?
                            "等待数据处理" : info.AutoStop ? "空闲约 15 秒后退出" : "独立运行，托盘保持";
                        LineOfText("保活原因    " + why, Muted, narrow && why.Length > 16 ? row * 2 : row);
                    }
                    else if (s.Running) LineOfText("服务保活原因未知，启停请联系启动者。", Muted, narrow ? 47 : row);
                }
                if (!string.IsNullOrEmpty(s.Reason)) LineOfText(s.Reason, Gold, narrow ? 48 : 33);
                if (s.Free) LineOfText(s.Port == PreviewPort ? "独立试玩服务，仅本机访问。退出游戏后仍可由托盘管理。" :
                    "启动后本客户端将保持服务运行。请仅在可信局域网内使用。", Muted, narrow ? 49 : 36);
                y += 6;
                if (s.CanMaintain && (info.Pending > 0 || !string.IsNullOrEmpty(info.Message)))
                {
                    Tap(content, "local-retry", "重试数据检查", 0, y, w, 43, fs, () => RunLocal("retry", s)).SetEnabled(manage);
                    y += 51;
                }
            }
            Box(content, 0, y + 2, w, 1, Line);
            SwitchRow(content, "local-auto", "启动时自动共享网页版", !Options.DisableWebShare, 0, y + 6, w, 50,
                fs, ToggleWebShare).SetEnabled(!Managing);
            y += 56;
            string share = pausedPort == localPort ? "本次已暂停自动共享，刷新网页链接可恢复。" :
                "关闭只释放本机网页共享，已有房间和手动保持不受影响。";
            LineOfText(share, Muted, narrow ? 49 : 33);
            content.style.height = y + 6;
        }

        // The server rechecks the instance and membership after confirmation.
        void LocalConfirmation()
        {
            var item = targetService;
            bool clear = confirmOp == "clearShared", merge = confirmOp == "merge", start = confirmOp == "start";
            bool force = confirmOp == "stop";
            string title = clear ? "清空入座即玩共享榜？" : merge ? "核对旧榜合并" : start ? "启动服务器" : "强制关闭服务器？";
            void Cancel() => Open(Window.LocalServices);
            float forceHeight = compact ? 272 : portrait ? 306 : 320;
            Dialog(clear || merge ? 650 : 530, clear || merge ? 505 : force ? forceHeight : 315, title, Cancel);
            float w = pw - Pad * 2, h = compact ? 43 : 50, bottom = ph - h - (compact ? 12 : 21);
            float y = TitleH + 5, bw = (w - 12) / 2;
            var cancel = Tap(panel, "local-cancel", "取消", Pad, bottom, bw, h, Font, Cancel);
            var yes = Tap(panel, "local-accept", clear ? "备份并清空" : merge ? "确认合并" : force ? "强制关闭" : title, Pad + bw + 12, bottom, bw, h,
                Font, SubmitLocal, start || merge ? "primary" : "danger");
            if (!clear && !merge)
            {
                cancel.Focus();
                string scope = item.Free ? item.Port == PreviewPort ? "仅本机" : "局域网" : item.Scope;
                string target = "端口 " + item.Port + "    " + scope + (item.Pid == 0 ? "" : "    PID " + item.Pid);
                Left(panel, target, Pad, y, w, 38, portrait ? 14 : Font, Gold, true);
                if (force)
                {
                    string counts = $"{item.Info.Rooms} 个房间  ·  {item.Info.Online} 人在线  ·  {item.Info.Offline} 人离线";
                    Left(panel, counts, Pad, y + 36, w, 32, Font - 1, Loss, true).name = "local-stop-counts";
                    var warning = Left(panel, "玩家将断开连接，取消断线保座。\n好友房解散，常驻桌配置和积分保留。\n未结算手不计分，已入账成绩保留。",
                        Pad, y + 70, w, bottom - y - 76, Font - 1, White);
                    warning.name = "local-stop-warning";
                    warning.style.whiteSpace = WhiteSpace.Normal;
                    return;
                }
                string text = item.Stopped ?
                    "将从原托盘恢复该端口的联机和网页服务，沿用原访问范围和网页目录。" +
                    (item.Info.Lan ? "请仅在可信局域网开放。" : "仅本机可访问。") :
                    item.Port == PreviewPort ? "将提供仅本机可访问的试玩网页，使用本机共享榜。独立运行，退出游戏后可通过托盘关闭。" :
                    "将启动随包的内嵌服务并接入本机共享榜。请仅在可信局域网开放。手动保持持续到退出游戏或主动关闭。";
                var tip = Left(panel, text, Pad, y + 39, w, bottom - y - 52, Font - 1, White);
                tip.style.whiteSpace = WhiteSpace.Normal;
                return;
            }

            var state = item.Info;
            string phrase = clear ? "清空共享榜" : state.Exclusions ? "确认排除并合并" : null;
            float editH = compact ? 43 : 51;
            float edge = bottom - (phrase == null ? 7 : editH + 14);
            Scroll(y, edge - y - 4, w, out var copy);
            float width = w - 18, font = compact ? 15 : portrait ? 16 : 18;
            float top = 3;
            void Paragraph(string message, Color color, bool bold = false)
            {
                if (string.IsNullOrWhiteSpace(message)) return;
                float height = 0;
                foreach (string part in message.Split('\n'))
                    height += Mathf.Max(1, Mathf.Ceil((part.Length + 1) * font / width)) * (font + 7);
                var label = Left(copy, message, 0, top, width, height, font, color, bold);
                label.style.whiteSpace = WhiteSpace.Normal;
                top += height + 8;
            }
            Paragraph("接入端口  " + string.Join("、", state.Ports ?? Array.Empty<int>()), Gold, true);
            if (clear)
            {
                Paragraph($"将清空本机入座即玩的全部 {state.Total} 个昵称的累计盈亏，包括已停服端口的成绩、亏损、持平和未上榜记录。所有接入服务将从 0 开始记分。", White);
                Paragraph("先保存并校验入座即玩榜备份。旧好友房榜、每桌积分、其他主机的榜单和已导出的文件保留。", Muted);
            }
            else
            {
                Paragraph(state.Preview, White);
                Paragraph(state.ImportBlock, Red, true);
                Paragraph(state.Exclusions ? "排除项不会计入总榜。确认后保留原件并记录未合并原因。" :
                    "确认后将先备份总榜和原始流水，再导入可核实的新记录。已导入或已清除的手牌不会回流。", Gold);
            }
            copy.style.height = top;
            bool allowed = clear || string.IsNullOrEmpty(state.ImportBlock);
            yes.SetEnabled(allowed && (phrase == null || portText == phrase));
            if (phrase == null) return;
            float prompt = Mathf.Min(w * .55f, 210);
            Left(panel, "输入「" + phrase + "」", Pad, edge, prompt, editH, portrait ? 14 : Font - 2, Muted);
            var input = At(panel, new TextField { value = portText }, Pad + prompt, edge, w - prompt, editH);
            input.name = "local-confirm-text";
            input.AddToClassList("room-input");
            input.style.fontSize = Font;
            input.RegisterValueChangedCallback(evt => {
                portText = evt.newValue;
                yes.SetEnabled(allowed && portText == phrase);
            });
            input.schedule.Execute(() => input.Focus());
        }
    }
}
#endif
