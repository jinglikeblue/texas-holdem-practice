using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        // A separate layer preserves the previous dialog and its input
        // without turning an OS close request into a room command.
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        bool askingExit, leavingGame, allowQuit;
        bool ExitOverlay => askingExit || leavingGame;

        bool ConfirmWindowQuit()
        {
            if (allowQuit) return true;
            if (ExitOverlay) return false;
            InterruptPeek();
            CloseReactionPicker();
            HidePoolDetail();
            clock.Sample(Now, Timing);
            askingExit = true;
            noticeLife = 0;
            dirty = true;
            return false;
        }

        void CancelWindowQuit()
        {
            if (!askingExit || leavingGame) return;
            clock.Sample(Now, Timing);
            askingExit = false;
            dirty = true;
        }

        void AcceptWindowQuit()
        {
            if (!askingExit || leavingGame) return;
            leavingGame = true;
            askingExit = false;
            dirty = true;
            var closing = wire;
            if (OnlinePage || room != null) LeaveRoom();
            StartCoroutine(QuitAfterSend(closing));
        }

        System.Collections.IEnumerator QuitAfterSend(RoomSocket closing)
        {
            // Avoid re-entering wantsToQuit or submitting Leave twice on a
            // double click. Give a live room a short chance to hear the exit.
            double until = Now + 1.6;
            yield return null;
            while (closing != null && !closing.Closed && Now < until) yield return null;
            allowQuit = true;
            Application.Quit();
        }

        void DrawWindowQuit()
        {
            var shield = Box(canvas, 0, 0, W, H, new Color(.014f, .065f, .057f, .79f));
            shield.pickingMode = PickingMode.Position;
            shield.name = "quit-overlay";
            string message = room != null ?
                (room.Watching ? "退出后将结束观战并离开房间。" :
                retrying ? "当前正在重连。退出后将按掉线规则处理。" :
                OnlineTable && !View.Settled && !View.Seats[0].Folded ?
                    (QuickRoom ? "退出将立即弃牌，已匹配投入留在底池。" : "将离开房间并退出游戏。已投入的筹码不会退回。") : "将离开当前房间并退出游戏。") :
                awaitingApproval ? "退出将取消正在等待的入座申请。" :
                session != null && !session.View.Settled ? "当前练习尚未结束，本手进度不会保存。已结算的牌谱会保留。" :
                "确定退出德州扑克练习室吗？";
            if (!string.IsNullOrEmpty(webAddress) || leases.Count > 0)
                message += "\n将释放本客户端的网页共享与手动保持。";
            Confirm("退出游戏", message, leavingGame ? "正在退出…" : "确认退出",
                AcceptWindowQuit, CancelWindowQuit, true);
            panel.name = "quit-dialog";
            if (leavingGame) panel.SetEnabled(false);
            else panel.Q<Button>("cancel").Focus();
        }
#else
        // WebGL uses the browser's native beforeunload confirmation.
        bool ExitOverlay => false;
        void DrawWindowQuit() { }
        void CancelWindowQuit() { }
#endif
    }
}
