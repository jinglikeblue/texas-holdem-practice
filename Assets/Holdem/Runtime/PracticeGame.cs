using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Scene entry point. Local practice can run independently of the optional desktop web host.
    [RequireComponent(typeof(UIDocument), typeof(AudioSource))]
    public sealed partial class PracticeGame : MonoBehaviour
    {
        enum Window { None, Pause, Leave, Actions, Ranks, History, Erase, ReviewDetails, Audio, AllIn, Keypad, Credits,
            Invite, RoomLeave, FriendCreate, RoomPin, FriendList, HandRanks, Tutorial, WebShare, Scores, ReleaseNotes,
            Members, Applications, KickMember, ForceAway, Settings, Nickname, Leaders, Trips, LocalServices, LocalConfirm,
            QuickFilter, QuickBuy, QuickManage, QuickEdit, QuickClose, QuickReport, Announcement }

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
        bool Timing => (!ExitOverlay || OnlineTable) && !Reviewing && Motion == null && View != null && View.Actor >= 0 &&
            (OnlineTable || modal == Window.None || modal == Window.Keypad || modal == Window.AllIn ||
             modal == Window.Settings || modal == Window.Actions || modal == Window.HandRanks);
        int target;
        RaisePreset selectedPreset;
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
        float Header => TableLayout.Header(portrait, compact);
        bool Reviewing => replay != null;
        HandRecord LiveRecord => remoteHand ?? session?.Record;
        TableView View => Reviewing ? replay.Frames[frame] : LiveRecord?.Last;
        bool CanActNow => !Reviewing && Motion == null && View != null && View.YourTurn &&
            (!OnlineTable || (CanSendMove && !AwayNow && !awayRequest && CurrentTurnReady && !ActionExpired));

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        static extern float HoldemPixelRatio();
#endif

        void OnApplicationFocus(bool focused)
        {
            ResetLatencyOnVisibility(focused);
            if (focused) nextNameCheck = 0;
            // A rotation or a brief app switch must not restart or cancel a
            // confirmed reaction. Its real-time clock keeps running offscreen.
            if (!focused) { InterruptPeek(); CloseReactionPicker(); }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            else
            {
                FlashTaskbar(false);
                UpdateWindowTitle();
                nextLocalCheck = 0;
            }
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
            // Return is handled by the number pad. Never submit a focused control underneath it.
            root.RegisterCallback<NavigationSubmitEvent>(evt => {
                if (!ExitOverlay && (modal == Window.Keypad || amountUsedFrame == Time.frameCount))
                {
                    evt.StopImmediatePropagation();
                    evt.PreventDefault();
                }
            }, TrickleDown.TrickleDown);
            storage = new PracticeStorage();
            SyncDeviceName(migrate:true);
            audioCues = new TableAudio(GetComponent<AudioSource>(), Options);
            UpdateTurnAlerts();
            InitOnline();
            ResetWebShare();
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
            DisposeManagement();
            CloseWebShare();
#endif
            menuPage = MenuPage.Home;
            StopNoticeRead();
            directoryWire?.Close(false);
            CloseLeaders();
            DisconnectRoom(false);
            SyncBrowserFields();
            audioCues?.Release();
            ClearReactions();
            ReleaseGrayArtwork();
            if (menuFelt != null) Destroy(menuFelt);
            if (tableWeave != null) Destroy(tableWeave);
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
            density = TableLayout.Scale(width, height, ratio, out portrait, out compact);
            W = width / density;
            H = height / density;
            document.panelSettings.scale = density;
            dirty = true;
        }

        void Update()
        {
            if (Application.isFocused && View == null && room == null && Now >= nextNameCheck)
                SyncDeviceName();
            // Some browsers report a zero-sized surface while restoring a minimized window.
            // Keep the last valid layout and continue pumping the socket.
            if (Screen.width > 0 && Screen.height > 0 &&
                (lastW != Screen.width || lastH != Screen.height || safeArea != Screen.safeArea)) Layout();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            PumpWebShare();
            PumpManagement();
#endif
            PumpAnnouncement();
            if (modal == Window.Leaders) PumpLeaders();
            if (OnlinePage)
            {
                if (BrowsingRooms) PumpDirectory();
                else PumpRoom();
                ShowPendingTableSummary();
            }
            if (ExitOverlay)
            {
                // The room keeps its own clock. Solo play, hotkeys and private cards
                // are suspended, including during the non-interactive payout phase.
                if (Input.GetKeyDown(KeyCode.Escape)) CancelWindowQuit();
                clock.Sample(Now, Timing);
                if (dirty) Draw();
                return;
            }
            UpdatePocketInput();
            if (modal == Window.Keypad) ReadAmountKeyboard();
            else if ((!DealLocked || OnlineTable) && Input.GetKeyDown(KeyCode.Escape)) BackAction();
            else if (Application.isFocused && modal == Window.None && CanActNow &&
                string.IsNullOrEmpty(Input.compositionString) &&
                !Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift) &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                !Input.GetKey(KeyCode.LeftCommand) && !Input.GetKey(KeyCode.RightCommand))
            {
                if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) SelectPreset(RaisePreset.TwoBlinds);
                else if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3)) SelectPreset(RaisePreset.ThreeBlinds);
                else if (!View.BlindPresets)
                {
                    int slot = Input.GetKeyDown(KeyCode.Q) ? 0 : Input.GetKeyDown(KeyCode.W) ? 1 :
                        Input.GetKeyDown(KeyCode.E) ? 2 : Input.GetKeyDown(KeyCode.R) ? 3 : -1;
                    if (slot >= 0)
                    {
                        var row = View.RaiseChoices();
                        if (slot < row.Length) SelectPreset(row[slot]);
                    }
                }
            }
            if (noticeLife > 0 && (!JoinRequestVisible || toast != null) && (noticeLife -= Time.unscaledDeltaTime) <= 0)
            {
                toast?.RemoveFromHierarchy();
                toast = null;
                if (roomNotice.width > 0) dirty = true;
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
                        clock.Reset(Now, OnlineTable ? CurrentTurnMs : 0);
                        if (View.YourTurn && !AwayNow && !awayRequest) audioCues.PlayerTurn();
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
                        if (OnlineTable) { remoteSwept = true; dirty = true; }
                        else AdvanceTable();
                    }
                }
            }
            else if (advancing && Paying != null)
            {
                // Let the cards turn over before announcing the winner. Replays hold the final faces.
                bool showing = Revealing;
                bool paid = Paying.FullyPaid;
                bool holding = Paying.SecondsLeft > 0;
                bool waiting = Paying.AwaitingServer;
                int focus = Paying.Winners.Focus;
                float dt = OnlineTable ? Paying.ServerDelta(room.AgeMs, ElapsedSinceRoom) :
                    DealLocked ? Time.unscaledDeltaTime : FrameDelta();
                bool done = Paying.Advance(dt, audioCues);
                if (!Reviewing && Paying.Celebrate && !Watching) TryCelebrate();
                if (showing != Revealing || paid != Paying.FullyPaid || focus != Paying.Winners.Focus) dirty = true;
                if (waiting != Paying.AwaitingServer) dirty = true;
                if (holding && Paying.SecondsLeft == 0)
                {
                    ClearPreviews();
                    CloseReactionPicker();
                    dirty = true;
                }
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
                        liveSweep = new RoundSweep(1, fastForward);
                        dirty = true;
                    }
                    else AdvanceTable();
                }
            }
            UpdateMemberActions();
            UpdateAwayDisplay();
            UpdateTurnAlerts();
            if (dirty) Draw();
            AnimatePocket(Time.unscaledDeltaTime);
            AnimatePreviews();
            TickShownCards();
            UpdateTableEffects();
            UpdateReactions();
            UpdateScoreTime();
            if (dealLabel != null && lastDealValue != payout.SecondsLeft)
            {
                lastDealValue = payout.SecondsLeft;
                string label = AfterPayout(false);
                dealLabel.text = lastDealValue > 0 ? label + " · " + lastDealValue + " 秒" :
                    label == "下一手发牌" ? "准备发牌" : label;
            }
            // Keep the paused value visible even when the overlay rebuilds the table underneath.
            RefreshActionBadge();
            RefreshPing();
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
            RememberQuickScroll();
            directoryRoot = hall = null;
            if (View == null) { pocketRecord = null; peekFolded = false; }
            ResetEffectBindings();
            ReleaseSeatBindings();
            ResetPingHeader();
            toast = null;
            ReleasePocketBindings();
            Array.Clear(previewCurls, 0, previewCurls.Length);
            if (View == null && previewHand != null) ClearPreviews();
            root.Clear();
            elapsedLabel = dealLabel = null;
            awayDetail = turnWarning = null;
            warningPainted = false;
            lastClockValue = lastDealValue = -1;
            canvas = Box(root, safeArea.x / density, (lastH - safeArea.yMax) / density, W, H, Back);
            if (View != null)
            {
                canvas.pickingMode = PickingMode.Position;
                canvas.RegisterCallback<PointerDownEvent>(CancelPickerOutside, TrickleDown.TrickleDown);
            }
            if (View == null) Menu();
            else Table(View);
            // Keyboard navigation cannot bypass a modal through a menu
            // button underneath it. Only controls inside the dialog get focus.
            if (modal != Window.None || ExitOverlay)
                canvas.Query<Button>().ForEach(b => b.focusable = false);
            if (ExitOverlay)
            {
                DrawWindowQuit();
                return;
            }
            SyncBrowserFields();
            if (JoinRequestVisible) AdmissionBanner();
            if (modal != Window.None) Overlay();
            else if (AwayNow) DrawAwayPrompt();
            if (noticeLife > 0 && !JoinRequestVisible) DrawToast();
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
            if (roomNotice.width > 0 && modal == Window.None)
            {
                float area = Mathf.Min(roomNotice.width, Mathf.Max(w, portrait ? 150 : 320));
                toast = Text(canvas, notice, roomNotice.x, roomNotice.y, area, roomNotice.height,
                    portrait ? 12 : compact ? 14 : 16, Ink);
                toast.style.whiteSpace = WhiteSpace.Normal;
            }
            else
            {
                // Narrow phones need two lines for an administrative closure
                // or a changed buy-in range. Keep all text inside the banner.
                bool wrap = notice.Length * 16 > w - 14;
                float height = wrap ? 52 : 42;
                toast = Text(canvas, notice, (W - w) / 2, Mathf.Max(0,(Header-height)/2), w, height, wrap ? 14 : 16, Ink);
                if (wrap) toast.style.whiteSpace = WhiteSpace.Normal;
            }
            toast.style.backgroundColor = Gold;
            Round(toast, 12);
        }

        void Open(Window next)
        {
            if (DealLocked && next != Window.None && !OnlineTable) return;
            if (modal == Window.Leaders && next != modal) CloseLeaders();
            if (next != Window.None) { EndPeek(); CloseReactionPicker(); HidePoolDetail(); }
            if (next == Window.Keypad) digits = "";
            if (modal == Window.Keypad && next != Window.Keypad) digits = null;
            clock.Sample(Time.realtimeSinceStartupAsDouble, Timing);
            if (next == Window.Pause || next == Window.History || modal == Window.Audio) audioCues.Stop();
            modal = next;
            noticeLife = 0;
            dirty = true;
        }

        void Close()
        {
            if ((modal == Window.Scores || modal == Window.QuickReport) && showExportIssue) { DismissExportIssue(); return; }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (modal == Window.QuickReport || modal == Window.QuickManage ||
                modal == Window.QuickClose || modal == Window.QuickEdit) { BackFromTables(); return; }
#endif
            if (modal == Window.Leaders && managerRankPort > 0) { Open(Window.LocalServices); return; }
            Open(Window.None);
        }

        void BackAction()
        {
            if (ExitOverlay) { CancelWindowQuit(); return; }
            if (waitingForQuickExit) return;
            if (modal == Window.Scores && showExportIssue) { DismissExportIssue(); return; }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (modal == Window.LocalConfirm) { Open(Window.LocalServices); return; }
#endif
            if (ConfirmingName) { CancelName(); return; }
            if (modal == Window.Trips) { LessonStep(3); return; }
            if (pickedVisit != 0) { CloseReactionPicker(); return; }
            if (poolDetail != null) { HidePoolDetail(); return; }
            if (DealLocked && !OnlineTable) return;
            if (OnlinePage && modal != Window.History && modal != Window.Erase)
            {
                if (modal == Window.FriendList) BackToFriendJoin();
                else if (FriendFormOpen) CancelFriend();
                else if (modal == Window.Scores && scoreDetail != null) ShowScoreSummary();
                else if (modal == Window.KickMember || modal == Window.ForceAway) CancelManagement();
                else if (modal != Window.None) Close();
                else if (showRaise) { showRaise = false; dirty = true; }
                else ExitOnline();
                return;
            }
            if (modal == Window.Erase) Open(Window.History);
            else if (modal == Window.History) LeaveHistory();
            else if (modal == Window.Audio) Open(Window.Pause);
            else if (modal == Window.Credits) Open(Window.Ranks);
            else if (modal == Window.Ranks) CloseRules();
            else if (modal == Window.Leave) Open(Window.Pause);
            else if (modal != Window.None) Close();
            else if (Reviewing) EndReplay();
            else if (showRaise) { showRaise = false; dirty = true; }
            else if (TableOver) ToMenu();
            else if (session != null) Open(Window.Pause);
            else if (menuPage == MenuPage.Solo) BackToModes();
        }

        void StartPractice()
        {
            SyncDeviceName();
            if (TableOver) ToMenu();
            menuPage = MenuPage.Solo;
            storage.SaveOptions();
            session = new Practice(Options.Count, Guid.NewGuid().GetHashCode(), watchAfterBust:true, playerName:Options.LastNickname);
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
            StopCelebration();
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
            liveMotion = TableMotion.Create(view, cue, 1, skipping);
            if (view.Settled)
            {
                payout = new PayoutFlight(view, 1, skipping, watchNext:session.WillWatch);
                if (!view.Spectating) storage.Remember(session.Record);
                if (storage.Temporary) Notify("牌谱暂存于本次游戏");
            }
            else
            {
                float spoken = skipping ? 0 : audioCues.Cue(cue, view.YourTurn && liveMotion == null);
                float pace = Options.Pace == 0 ? 1.18f : Options.Pace == 1 ? .66f : .24f;
                // Wagers travel during the previous player's announcement, not as an extra wait.
                float delay = cue.Deal ? pace * .54f : Mathf.Max(spoken + .025f, pace);
                if (liveMotion != null && !cue.Deal) delay -= liveMotion.Duration;
                // AI speed changes the decision wait, never an automatic runout.
                if (view.Actor < 0)
                    delay = (cue.AdvanceMs(view) - (view.CollectBets ? HandCue.SweepMs : 0)) * .001f -
                        (liveMotion?.Duration ?? 0);
                untilNext = skipping ? .085f : Mathf.Max(.025f, delay);
            }
            clock.Reset(Time.realtimeSinceStartupAsDouble);
            dirty = true;
        }

        void NextHand()
        {
            var paid = session.View;
            if (!session.NextHand()) return;
            StopCelebration();
            payout = null;
            fastForward = false;
            showRaise = false;
            Close();
            Changed(paid);
        }

        // Prefill only. The same decision remains active and its timer keeps running.
        void SelectPreset(RaisePreset preset)
        {
            if (!CanActNow || modal != Window.None || pickedVisit != 0 ||
                View.RaisePresetTotal(preset, out int amount) != PresetState.Ready) return;
            selectedPreset = preset;
            target = amount;
            showRaise = true;
            dirty = true;
        }

        void Submit(Decision move, bool confirmed = false)
        {
            if (!CanActNow || (confirmed && modal != Window.AllIn)) return;
            if (move.Move == Move.Raise || move.Move == Move.Bet)
            {
                if (!View.CanRaise || View.ClampTo(move.Target) != move.Target ||
                    (move.Move == Move.Bet) != (View.Price == 0)) return;
            }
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
            if (OnlinePage) StopDirectory();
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
            audioCues.ApplySettings();
        }

        static string Delta(int value) => value > 0 ? "+" + value.ToString("N0") : value.ToString("N0");
        static Color DeltaColor(int value) => value > 0 ? Profit : value < 0 ? Loss : White;
    }
}
