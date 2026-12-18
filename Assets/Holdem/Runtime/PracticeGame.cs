using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Scene entry point. No sockets, accounts or network initialization in single-player mode.
    [RequireComponent(typeof(UIDocument), typeof(AudioSource))]
    public sealed partial class PracticeGame : MonoBehaviour
    {
        enum Window { None, Pause, Leave, Actions, Ranks, History, Erase, ReviewDetails, Audio, AllIn, Keypad, Credits,
            Invite, RoomLeave, RoomPin }

        UIDocument document;
        PanelSettings runtimePanel;
        VisualElement root, canvas;
        PracticeStorage storage;
        PracticeOptions Options => storage.Options;
        Practice session;
        TableAudio audioCues;
        HandRecord replay;
        int frame;
        Window modal;
        float untilNext;
        bool showRaise, dirty, fastForward;
        readonly DecisionClock clock = new DecisionClock();
        Label elapsedLabel, dealLabel;
        int lastClockValue = -1, lastDealValue = -1;
        PayoutFlight payout, reviewPayout;
        PayoutFlight Paying => Reviewing ? reviewPayout : payout;
        bool Revealing => Paying != null && Paying.Revealing;
        bool DealLocked => !Reviewing && payout != null && payout.Locked;
        bool TableOver => !Reviewing && payout != null && payout.TableOver;
        RoundSweep liveSweep, reviewSweep;
        RoundSweep Collecting => Reviewing ? reviewSweep : liveSweep;
        TableMotion liveMotion, reviewMotion;
        TableMotion Motion => Reviewing ? reviewMotion : liveMotion;
        bool Dealing => Motion != null && Motion.IsDeal;
        bool Opening => Motion != null && Motion.Opening;
        bool ShowRaise => showRaise && !Reviewing;
        bool Timing => !Reviewing && Motion == null && View != null && View.Actor >= 0 &&
            (OnlineTable || modal == Window.None || modal == Window.Keypad || modal == Window.AllIn);
        int target;
        Decision pending;
        string digits;
        int historyPage;
        bool markedFilter;
        string notice;
        float noticeLife;
        Label toast;
        float W, H, density;
        Rect safeArea;
        int lastW, lastH;
        bool portrait, compact;
        float Margin => portrait ? 14 : compact ? 12 : 32;
        float Header => portrait ? 66 : compact ? 51 : 76;
        bool Reviewing => replay != null;
        HandRecord LiveRecord => remoteHand ?? session?.Record;
        TableView View => Reviewing ? replay.Frames[frame] : LiveRecord?.Last;
        bool CanActNow => !Reviewing && Motion == null && View != null && View.YourTurn &&
            (!OnlineTable || CanSendMove);

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        static extern float HoldemPixelRatio();
#endif

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr parent, IntPtr previous, string className, string title);
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool SetWindowText(IntPtr window, string text);

        // Set only our own player window, even if another copy has focus. Renaming
        // the Unity product instead would change the path of existing hand histories.
        static void UpdateWindowTitle()
        {
            if (Application.isBatchMode) return;
            using (var process = System.Diagnostics.Process.GetCurrentProcess())
            {
                var window = IntPtr.Zero;
                while ((window = FindWindowEx(IntPtr.Zero, window, "UnityWndClass", null)) != IntPtr.Zero)
                {
                    GetWindowThreadProcessId(window, out uint id);
                    if (id != process.Id) continue;
                    SetWindowText(window, Application.productName + " v" + Application.version);
                    break;
                }
            }
        }
#endif

        void OnApplicationFocus(bool focused)
        {
            if (!focused) EndPeek();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            else UpdateWindowTitle();
#endif
        }

        void Start()
        {
            // Focus changes must never open a dialog or make a decision for the player.
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            document = GetComponent<UIDocument>();
            // Changes in orientation must not write a device-specific scale back into the project asset.
            runtimePanel = Instantiate(document.panelSettings);
            document.panelSettings = runtimePanel;
            root = document.rootVisualElement;
            root.AddToClassList("holdem");
            root.styleSheets.Add(Resources.Load<StyleSheet>("Practice"));
            root.style.flexGrow = 1;
            storage = new PracticeStorage();
            audioCues = new TableAudio(GetComponent<AudioSource>(), Options);
            InitOnline();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            UpdateWindowTitle();
            if (!Application.isBatchMode) Application.wantsToQuit += ConfirmWindowQuit;
#endif
            Layout();
            Draw();
            if (storage.Temporary) Notify("存储受限，牌谱可能只在本次有效");
        }

        void OnDestroy()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            Application.wantsToQuit -= ConfirmWindowQuit;
#endif
            onlinePage = false;
            directoryWire?.Close(false);
            DisconnectRoom(false);
            SyncBrowserFields();
            audioCues?.Release();
            if (runtimePanel != null) Destroy(runtimePanel);
        }

        // Called by the WebGL storage bridge when the browser rejects IndexedDB writes.
        [UnityEngine.Scripting.Preserve]
        public void StorageFailed(string reason)
        {
            if (storage == null) return;
            storage.ReportFault(new Exception(reason));
            Notify("浏览器存储受限，牌谱可能只在本次有效");
        }

        void Layout()
        {
            EndPeek();
            lastW = Screen.width;
            lastH = Screen.height;
            safeArea = Screen.safeArea;
            if (safeArea.width < 1 || safeArea.height < 1) safeArea = new Rect(0, 0, lastW, lastH);
            float width = safeArea.width, height = safeArea.height;
            float ratio = 1;
#if UNITY_WEBGL && !UNITY_EDITOR
            ratio = Mathf.Max(1, HoldemPixelRatio());
#endif
            portrait = width / height < 1.18f;
            compact = !portrait && (height / ratio < 550 || width / ratio < 940);
            float baseWidth = portrait ? 390 : compact ? 682 : 1200;
            float baseHeight = portrait ? 680 : compact ? 375 : 720;
            density = Mathf.Max(.1f, Mathf.Min(width / baseWidth, height / baseHeight));
            W = width / density;
            H = height / density;
            document.panelSettings.scale = density;
            dirty = true;
        }

        void Update()
        {
            if (lastW != Screen.width || lastH != Screen.height || safeArea != Screen.safeArea) Layout();
            if (onlinePage)
            {
                if (BrowsingRooms) PumpDirectory();
                else PumpRoom();
            }
            UpdatePocketInput();
            if ((!DealLocked || OnlineTable) && Input.GetKeyDown(KeyCode.Escape)) BackAction();
            else if (Application.isFocused && modal == Window.None && CanActNow &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                !Input.GetKey(KeyCode.LeftCommand) && !Input.GetKey(KeyCode.RightCommand))
            {
                if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) SelectRaiseMultiple(2);
                else if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3)) SelectRaiseMultiple(3);
            }
            if (noticeLife > 0 && (noticeLife -= Time.unscaledDeltaTime) <= 0)
            {
                toast?.RemoveFromHierarchy();
                toast = null;
            }

            clock.Sample(Time.realtimeSinceStartupAsDouble, Timing);
            bool advancing = modal == Window.None || OnlineTable;
            if (advancing && Motion != null)
            {
                // Start a fresh clock only once the cards or the preceding wager have landed.
                if (Motion.Advance(FrameDelta(), audioCues))
                {
                    if (Reviewing) reviewMotion = null;
                    else
                    {
                        liveMotion = null;
                        clock.Reset(Time.realtimeSinceStartupAsDouble);
                        if (View.YourTurn) audioCues.PlayerTurn();
                    }
                    dirty = true;
                }
            }
            else if (advancing && Collecting != null)
            {
                // Never deal ahead of the chips. Manual pause / replay freezes the live sweep.
                if (Collecting.Advance(FrameDelta(), audioCues))
                {
                    if (Reviewing)
                    {
                        reviewSweep = null;
                        ShowFrame(frame + 1);
                    }
                    else
                    {
                        liveSweep = null;
                        if (OnlineTable) remoteSwept = true;
                        else AdvanceTable();
                    }
                }
            }
            else if (advancing && Paying != null)
            {
                // Let the cards turn over before announcing the winner. Replays hold the final faces.
                bool showing = Revealing;
                bool paid = Paying.FullyPaid;
                bool waiting = Paying.AwaitingServer;
                int focus = Paying.Winners.Focus;
                float dt = DealLocked ? Time.unscaledDeltaTime : FrameDelta();
                bool done = Paying.Advance(dt, audioCues);
                if (showing != Revealing || paid != Paying.FullyPaid || focus != Paying.Winners.Focus) dirty = true;
                if (waiting != Paying.AwaitingServer) dirty = true;
                if (done && !Reviewing && !OnlineTable) NextHand();
            }
            else if (OnlineTable)
            {
                // Only the service can reveal a street. Collect locally before showing its next frame.
                if (View.CollectBets && !remoteSwept && (untilNext -= FrameDelta()) <= 0)
                {
                    liveSweep = new RoundSweep(1, false);
                    dirty = true;
                }
            }
            else if (!Reviewing && session != null && modal == Window.None)
            {
                if (!View.YourTurn && (untilNext -= FrameDelta()) <= 0)
                {
                    if (View.CollectBets)
                    {
                        liveSweep = new RoundSweep(Options.Pace, fastForward);
                        dirty = true;
                    }
                    else AdvanceTable();
                }
            }
            if (dirty) Draw();
            if (dealLabel != null && lastDealValue != payout.SecondsLeft)
            {
                lastDealValue = payout.SecondsLeft;
                string label = AfterPayout(false);
                dealLabel.text = lastDealValue > 0 ? label + " · " + lastDealValue + " 秒" :
                    label == "下一手发牌" ? "准备发牌" : label;
            }
            // Keep the paused value visible even when the overlay rebuilds the table underneath.
            if (elapsedLabel != null)
            {
                int visible = clock.Milliseconds / 1000;
                if (lastClockValue == visible) return;
                lastClockValue = visible;
                elapsedLabel.text = DecisionClock.Format(clock.Milliseconds);
            }
        }

        // Hidden browser tabs may deliver frames infrequently. Don't stretch the AI wait by 10x.
        static float FrameDelta() => Application.isFocused ? Mathf.Min(.1f, Time.unscaledDeltaTime) :
            Mathf.Max(0, Time.unscaledDeltaTime);

        void AdvanceTable()
        {
            bool streetChange = session.View.Actor < 0;
            if (streetChange) session.Tick();
            else session.Tick(clock.Milliseconds);
            if (fastForward && !streetChange)
            {
                // Omit AI thinking, but keep every action in history and collect each street separately.
                while (session.View.Actor > 0) session.Tick();
            }
            Changed(skipping:fastForward);
        }

        void Draw()
        {
            dirty = false;
            directoryRoot = null;
            if (View == null) { pocketRecord = null; peekFolded = false; }
            root.Clear();
            elapsedLabel = dealLabel = null;
            lastClockValue = lastDealValue = -1;
            canvas = Box(root, safeArea.x / density, (lastH - safeArea.yMax) / density, W, H, Back);
            if (onlinePage && View == null) OnlineScreen();
            else if (View == null) Menu();
            else Table(View);
            SyncBrowserFields();
            if (JoinRequestVisible) AdmissionBanner();
            if (modal != Window.None) Overlay();
            if (noticeLife > 0) DrawToast();
        }

        void Notify(string text)
        {
            notice = text;
            noticeLife = 2.4f;
            dirty = true;
        }

        void DrawToast()
        {
            float w = Mathf.Min(W - 20, Mathf.Max(245, notice.Length * 17 + 32));
            toast = Text(canvas, notice, (W - w) / 2, (Header - 42) / 2, w, 42, 16, Ink);
            toast.style.backgroundColor = Gold;
            Round(toast, 12);
        }

        void Open(Window next)
        {
            if (DealLocked && next != Window.None && !(OnlineTable && next == Window.RoomLeave)) return;
            if (next != Window.None) EndPeek();
            clock.Sample(Time.realtimeSinceStartupAsDouble, Timing);
            if (next == Window.Pause || next == Window.History || modal == Window.Audio) audioCues.Stop();
            modal = next;
            noticeLife = 0;
            dirty = true;
        }

        void Close()
        {
            if (modal == Window.RoomLeave) quitAfterLeave = false;
            Open(Window.None);
        }

        void BackAction()
        {
            if (DealLocked && !OnlineTable) return;
            if (onlinePage)
            {
                if (modal == Window.RoomPin) CancelPin();
                else if (modal != Window.None) Close();
                else if (showRaise) { showRaise = false; dirty = true; }
                else ExitOnline();
                return;
            }
            if (modal == Window.Erase) Open(Window.History);
            else if (modal == Window.History) LeaveHistory();
            else if (modal == Window.Audio) Open(Window.Pause);
            else if (modal == Window.Credits) Open(Window.Ranks);
            else if (modal == Window.Ranks && session != null) Open(Window.Pause);
            else if (modal == Window.Leave) Open(Window.Pause);
            else if (modal != Window.None) Close();
            else if (Reviewing) EndReplay();
            else if (showRaise) { showRaise = false; dirty = true; }
            else if (TableOver) ToMenu();
            else if (session != null) Open(Window.Pause);
        }

        void StartPractice()
        {
            if (TableOver) ToMenu();
            storage.SaveOptions();
            session = new Practice(Options.Count, Guid.NewGuid().GetHashCode());
            fastForward = false;
            showRaise = false;
            Close();
            Changed();
        }

        void ToMenu()
        {
            audioCues.Stop();
            payout = reviewPayout = null;
            liveSweep = reviewSweep = null;
            liveMotion = reviewMotion = null;
            fastForward = false;
            session = null;
            replay = null;
            showRaise = false;
            Close();
        }

        void Changed(TableView previousHand = null, bool skipping = false)
        {
            var view = session.View;
            var frames = session.Record.Frames;
            var before = frames.Count == 1 ? previousHand : frames[frames.Count - 2];
            var cue = HandCue.From(before, view);
            liveMotion = TableMotion.Create(view, cue, Options.Pace, skipping);
            if (view.Settled)
            {
                payout = new PayoutFlight(view, Options.Pace, skipping);
                storage.Remember(session.Record);
                if (storage.Temporary) Notify("牌谱暂存于本次游戏");
            }
            else
            {
                float spoken = skipping ? 0 : audioCues.Cue(cue, view.YourTurn && liveMotion == null);
                float pace = Options.Pace == 0 ? 1.18f : Options.Pace == 1 ? .66f : .24f;
                // Wagers travel during the previous player's announcement, not as an extra wait.
                float delay = cue.Deal ? pace * .54f : Mathf.Max(spoken + .025f, pace);
                if (liveMotion != null && !cue.Deal) delay -= liveMotion.Duration;
                // Even on fast tables, leave the exposed cards visible before the next street.
                untilNext = skipping ? .085f : Mathf.Max(cue.Reveal ? .24f : .025f, delay);
            }
            clock.Reset(Time.realtimeSinceStartupAsDouble);
            dirty = true;
        }

        void NextHand()
        {
            var paid = session.View;
            if (!session.NextHand()) return;
            payout = null;
            fastForward = false;
            showRaise = false;
            Close();
            Changed(paid);
        }

        // Prefill only. The same decision remains active and its timer keeps running.
        void SelectRaiseMultiple(int multiple)
        {
            if (!CanActNow || modal != Window.None ||
                View.MinTo == View.MaxTo || !View.TryRaiseMultiple(multiple, out int amount)) return;
            target = amount;
            showRaise = true;
            dirty = true;
        }

        void Submit(Decision move, bool confirmed = false)
        {
            if (!CanActNow) return;
            bool allIn = move.Move == Move.Call ? View.AllInCall :
                         (move.Move == Move.Raise || move.Move == Move.Bet) && move.Target == View.MaxTo;
            if (!confirmed && allIn)
            {
                pending = move;
                Open(Window.AllIn);
                return;
            }
            clock.Sample(Time.realtimeSinceStartupAsDouble, Timing);
            if (OnlineTable)
            {
                root.Q("controls")?.SetEnabled(false);
                showRaise = false;
                Close();
                SendMove(move);
                return;
            }
            if (!session.Play(move, clock.Milliseconds)) { Notify("请选择有效金额"); return; }
            // A second touch can arrive between the committed move and the next UI rebuild.
            root.Q("controls")?.SetEnabled(false);
            showRaise = false;
            Close();
            Changed();
        }

        void ToggleMark()
        {
            if (session == null || Reviewing || Motion != null || !View.YourTurn) return;
            session.ToggleMark();
            Notify(session.Marked ? "已标记，结算后可回看" : "已取消标记");
        }

        void FastForward()
        {
            if (Reviewing || session == null || View.YourTurn || View.Settled || fastForward) return;
            audioCues.Stop();
            fastForward = true;
            untilNext = 0;
            dirty = true;
        }

        void OpenHistory()
        {
            historyPage = 0;
            markedFilter = false;
            Open(Window.History);
        }

        void LeaveHistory() => Open(session == null || TableOver ? Window.None : Window.Pause);

        void StartReplay(HandSummary summary)
        {
            var record = storage.Load(summary);
            if (record == null) { Notify("无法读取这手牌，其他记录仍可查看"); return; }
            replay = record;
            reviewPayout = null;
            reviewSweep = null;
            reviewMotion = null;
            frame = record.NextMark(-1);
            Close();
        }

        void EndReplay()
        {
            Open(Window.History);
            replay = null;
            reviewPayout = null;
            reviewSweep = null;
            reviewMotion = null;
        }

        void Jump(int to)
        {
            int next = Mathf.Clamp(to, 0, replay.Frames.Count - 1);
            reviewPayout = null;
            reviewMotion = null;
            if (next == frame + 1 && View.CollectBets)
            {
                if (reviewSweep == null) reviewSweep = new RoundSweep(Options.Pace, false);
                Close();
                return;
            }
            reviewSweep = null;
            ShowFrame(next);
        }

        void ShowFrame(int next)
        {
            reviewMotion = null;
            if (next == frame + 1)
            {
                if (replay.Frames[next].Settled)
                    reviewPayout = new PayoutFlight(replay.Frames[next], Options.Pace, false, replay:true);
                else
                {
                    var cue = HandCue.From(View, replay.Frames[next]);
                    reviewMotion = TableMotion.Create(replay.Frames[next], cue, Options.Pace, false);
                    audioCues.Cue(cue);
                }
            }
            else audioCues.Stop();
            frame = next;
            Close();
        }

        void SetOptions(Action update)
        {
            update();
            storage.SaveOptions();
            dirty = true;
            if (storage.Temporary) Notify("设置可能只在本次有效");
        }

        void ToggleSound()
        {
            SetOptions(() => Options.Sound = !Options.Sound);
            audioCues.Stop();
        }

        static string Delta(int value) => value > 0 ? "+" + value.ToString("N0") : value.ToString("N0");
        static Color DeltaColor(int value) => value > 0 ? Profit : value < 0 ? Loss : White;
    }
}
