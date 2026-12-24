using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // The home screen uses one short, read-only connection per request.
    // No room, player session or local archive is needed to view the list.
    public sealed partial class PracticeGame
    {
        RoomSocket leaderWire;
        ProfitEntry[] leaderRows;
        string leaderError;
        string leaderSource, leaderScope, leaderQuery;
        int managerRankPort;
        long leaderEpoch, leaderVersion;
        double leaderDeadline, nextLeaders;
        float rankScroll;
        bool fetchingLeaders, leadersOnRoom, sentLeaders, refreshAfterLeaders;
        Texture2D trophyTexture;

        // Use only the actual socket authority. Never echo invitation fragments,
        // user input, PINs or path/query components into an administrative screen.
        Uri LeaderEndpoint => RoomProtocol.ParseAddress(leadersOnRoom ? endpoint : serverAddress, out var source, out _) &&
            Uri.TryCreate(source, UriKind.Absolute, out var uri) ? uri : null;
        int LocalLeaderPort => LeaderEndpoint is Uri address &&
            (address.Host == "127.0.0.1" || address.Host == "localhost") ? address.Port : 0;
        string QueryAddress => managerRankPort > 0 ? "127.0.0.1:" + managerRankPort : leadersOnRoom ? endpoint : serverAddress;
        string LeaderTitle
        {
            get
            {
                var uri = LeaderEndpoint;
                int port = managerRankPort > 0 ? managerRankPort : uri?.Port ?? 0;
                bool local = managerRankPort > 0 || LocalLeaderPort > 0;
                string scope = leaderScope == "machine" ? local ? "本机共享榜" : "远程主机共享榜" :
                    leaderScope == "independent" ? "旧版独立榜 · 未接入" : leaderScope == "local" ? "独立榜" : "范围待确认";
                if (port == 0) return "来源待确认";
                string host = local ? "" : uri.Host + " · ";
                return scope + "  ·  " + host + "查询端口 " + port;
            }
        }

        void Trophy(VisualElement parent, float x, float y, float d)
        {
            if (trophyTexture == null) trophyTexture = Resources.Load<Texture2D>("TableArt/Trophy");
            var icon = Box(parent, x, y, d, d, Clear);
            icon.name = "spade-trophy";
            icon.style.backgroundImage = new StyleBackground(trophyTexture);
        }

        void CloseLeaders()
        {
            leaderWire?.Close(false);
            leaderWire = null;
            leaderRows = null;
            leaderError = leaderScope = leaderQuery = null;
            fetchingLeaders = leadersOnRoom = sentLeaders = refreshAfterLeaders = false;
            managerRankPort = 0;
            rankScroll = 0;
            leaderVersion = leaderEpoch = 0;
        }

        void OpenLeaders() => QueryRanks(0);

        void QueryRanks(int fromPanel)
        {
            CloseLeaders();
            managerRankPort = fromPanel;
            leadersOnRoom = OnlineTable && room != null;
            leaderSource = QueryAddress;
            Open(Window.Leaders);
            RefreshRanks();
        }

        void RefreshRanks()
        {
            if (fetchingLeaders) return;
            leaderDeadline = Now + 10;
            leaderQuery = Guid.NewGuid().ToString("N");
            fetchingLeaders = true;
            sentLeaders = false;
            if (leaderError != null) { leaderError = null; dirty = true; }
        }

        void RefreshSettledRanks()
        {
            if (modal != Window.Leaders || !leadersOnRoom) return;
            // Only a query already sent can predate settlement. Coalesce any
            // hands received while it is in flight into one fresh snapshot.
            if (fetchingLeaders && sentLeaders) { refreshAfterLeaders = true; return; }
            nextLeaders = 0;
            PumpLeaders();
        }

        void EndQuery()
        {
            leaderWire?.Close(false);
            leaderWire = null;
            fetchingLeaders = false;
            nextLeaders = refreshAfterLeaders ? 0 : Now + 5;
            refreshAfterLeaders = false;
        }

        void PumpLeaders()
        {
            if (leaderSource != QueryAddress) { QueryRanks(managerRankPort); return; }
            if (!Application.isFocused || ExitOverlay)
            {
                if (fetchingLeaders) EndQuery();
                nextLeaders = 0;
                return;
            }
            // A superseded request timing out must not clear the visible list.
            if (refreshAfterLeaders && Now >= leaderDeadline) EndQuery();
            if (!fetchingLeaders)
            {
                if (Now < nextLeaders) return;
                RefreshRanks();
            }
            if (Now >= leaderDeadline) { LeadersFailed(); return; }
            if (leadersOnRoom)
            {
                if (room == null || retrying || connecting || wire == null || wire.Closed) { LeadersFailed(); return; }
                if (!sentLeaders)
                {
                    sentLeaders = true;
                    SendRoom(new RoomCommand { Op = "leaders", Id = leaderQuery });
                }
                return;
            }
            if (leaderWire == null)
            {
                if (!RoomProtocol.ParseAddress(leaderSource, out var address, out _))
                {
                    LeadersFailed();
                    return;
                }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                if (IsDesktopEndpoint(address) && StartingWebShare) return;
#endif
                leaderWire = new RoomSocket(address, Pack(new RoomCommand { Op = "leaders", Id = leaderQuery }));
                return;
            }
            string raw = leaderWire.Read();
            if (string.IsNullOrEmpty(raw))
            {
                if (leaderWire.Closed) LeadersFailed();
                return;
            }
            try
            {
                var response = JsonUtility.FromJson<RoomMessage>(raw);
                if (response == null) { LeadersFailed(); return; }
                if (managerRankPort == 0 && TryParallelSite(response)) { QueryRanks(0); return; }
                ReceiveLeaders(response);
            }
            catch (ArgumentException) { LeadersFailed(); }
        }

        void ReceiveLeaders(RoomMessage response)
        {
            if (!string.IsNullOrEmpty(response.RequestId) && response.RequestId != leaderQuery) return;
            // Discard pre-settlement results and errors before updating the UI.
            if (refreshAfterLeaders) { EndQuery(); PumpLeaders(); return; }
            // Legacy protocol-6 servers return a friend-room ranking on this
            // command. An old list must never be presented as quick play.
            if (!response.QuickRanks)
            {
                leaderScope = null;
                leaderEpoch = leaderVersion = 0;
                LeadersFailed();
                leaderError = "当前服务不支持入座即玩盈利榜，请升级房间服务";
                return;
            }
            if (response.Type == "error")
            {
                leaderScope = response.BoardScope;
                LeadersFailed();
                if (response.Message == "本机旧成绩待核对，请先完成合并预览" ||
                    response.Message == "总榜暂时不可用，请核查共享数据或稍后刷新")
                    leaderError = response.Message;
                return;
            }
            if (response.Protocol != RoomProtocol.Version || response.Type != "leaders" ||
                response.Leaders == null || response.Leaders.Length > RoomProtocol.RankingLimit ||
                Array.Exists(response.Leaders, r => r == null || !RoomProtocol.ValidName(r.Nick) || r.Profit <= 0))
            {
                LeadersFailed();
                return;
            }
            EndQuery();
            // Older servers return just the original array. Never infer sharing
            // from a matching version number, port or a coincidentally equal list.
            bool shared = response.BoardScope == "machine" && response.BoardEpoch > 0;
            if (shared && (response.BoardEpoch < leaderEpoch ||
                (response.BoardEpoch == leaderEpoch && response.BoardVersion < leaderVersion))) return;
            if (shared && leaderRows != null && leaderScope == "machine" &&
                response.BoardEpoch == leaderEpoch && response.BoardVersion == leaderVersion) return;
            if (response.BoardEpoch != leaderEpoch) rankScroll = 0;
            leaderScope = shared ? "machine" : response.BoardScope == "local" ? "local" :
                string.IsNullOrEmpty(response.BoardScope) ? "independent" : null;
            leaderEpoch = response.BoardEpoch;
            leaderVersion = response.BoardVersion;
            leaderRows = response.Leaders;
            dirty = true;
        }

        void LeadersFailed()
        {
            EndQuery();
            leaderRows = null;
            leaderError = "暂时无法读取盈利榜，请检查房间服务后重试";
            dirty = true;
        }

        void LeaderPanel()
        {
            Dialog(608, 745, "入座即玩盈利榜", Close, 47);
            Trophy(panel, Pad - 2, (TitleH - 43) / 2, 43);
            float w = pw - 2 * Pad, extra = compact ? 52 : 66;
            if (pw > 535) Right(panel, "TOP 100", pw - 272, 0, 96, TitleH, 15, Gold, true);
            float refreshW = pw < 420 ? 63 : 80;
            var refresh = Tap(panel, "refresh-leaders", "刷新", pw - 65 - refreshW, (TitleH - 40) / 2, refreshW, 40, Font - 2, RefreshRanks);
            refresh.tooltip = leadersOnRoom ? "本桌每手结算时刷新，每 5 秒自动刷新" : "自动刷新间隔 5 秒";
            Left(panel, "仅统计入座即玩的已结算牌局", Pad, TitleH + 2, w, extra / 2, Font - 2, Mint, true);
            var origin = Left(panel, LeaderTitle, Pad, TitleH + extra / 2 - 2, w, extra / 2, Font - 2, Muted);
            origin.name = "leaders-source";
            origin.style.overflow = Overflow.Hidden;
            origin.style.textOverflow = TextOverflow.Ellipsis;
            origin.tooltip = LeaderTitle;
            float y = TitleH + extra;
            float head = compact ? 32 : 41, row = compact ? 45 : portrait ? 51 : 56;
            float width = w - 18, rankW = portrait ? 49 : 64, amountW = portrait ? 105 : 151;
            float nickW = width - rankW - amountW;
            var header = Box(panel, Pad, y, w, head, Hex(0x20463C), 7);
            Text(header, "名次", 0, 0, rankW, head, Font - 2, Mint);
            Left(header, "玩家昵称", rankW + 4, 0, nickW, head, Font - 2, Mint);
            Right(header, "累计净盈利", rankW + nickW, 0, amountW, head, Font - 2, Mint);
            y += head;
            float remaining = ph - y - 13;
            if (leaderRows == null || leaderRows.Length == 0)
            {
                bool failed = leaderError != null;
                string message = leaderError ?? (leaderRows == null ? "正在读取排名…" : "暂无盈利玩家\n参与入座即玩，结算后计入排行");
                var status = Text(panel, message, Pad + 8, y + remaining * .30f - 25, w - 16, 60,
                    Font, failed ? Loss : Muted);
                status.name = failed ? "leaders-error" : leaderRows == null ? "leaders-loading" : "leaders-empty";
                status.style.whiteSpace = WhiteSpace.Normal;
                if (failed) Tap(panel, "retry-leaders", "重试", pw / 2 - 70, y + remaining * .59f, 140, 47,
                    Font, RefreshRanks, "primary");
                return;
            }

            // Keep the headings outside the scrollable content and start at rank one.
            var scroll = Scroll(y + 1, remaining - 36, w, out var list);
            scroll.name = "leaders-list";
            list.style.height = leaderRows.Length * row;
            float offset = rankScroll;
            scroll.verticalScroller.valueChanged += value => rankScroll = value;
            if (offset > 0) scroll.schedule.Execute(() => scroll.scrollOffset = new Vector2(0, offset));
            for (int i = 0; i < leaderRows.Length; i++)
            {
                var item = leaderRows[i];
                float top = i * row;
                if (i % 2 == 0) Box(list, 0, top, width, row, Hex(0x123630));
                var number = Text(list, (i + 1).ToString(), (rankW - 32) / 2, top + (row - 32) / 2, 32, 32,
                    Font - 1, i < 3 ? Ink : Muted, TextAnchor.MiddleCenter, true);
                if (i < 3)
                {
                    number.style.backgroundColor = i == 0 ? Gold : i == 1 ? Hex(0xC3DED8) : Hex(0xE9A780);
                    Round(number, 16);
                }
                var nick = Left(list, item.Nick, rankW + 4, top, nickW - 10, row, Font, White, true);
                nick.name = "leader-nick-" + (i + 1);
                FitNickname(nick, item.Nick, nickW - 10, Font, false, inspect:true);
                string total = "+" + item.Profit.ToString("N0");
                Right(list, total, rankW + nickW, top, amountW, row, Mathf.Min(Font, amountW / (.64f * total.Length)),
                    i == 0 ? Gold : Mint, true).name = "leader-total-" + (i + 1);
            }
            Left(panel, "共 " + leaderRows.Length + " 名玩家", Pad, ph - 44, w * .46f, 36, Font - 3, Muted);
            Right(panel, "点按昵称查看全名", Pad + w * .46f, ph - 44, w * .54f, 36, Font - 3, Muted);
        }
    }
}
