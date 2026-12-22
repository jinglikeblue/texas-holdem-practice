using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Confirmation is local. Keep the invitation only in memory until an
    // admission succeeds, so a name conflict can resume the same request.
    public sealed partial class PracticeGame
    {
        string inviteAttempt, nameIssue, nameDraft;
        bool editingName, changedNameDraft;
        bool ConfirmingName => modal == Window.Nickname;
        bool NameForInvite => inviteAttempt != null;
        double nextNameCheck;
#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern string HoldemDeviceName();
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern void HoldemStoreName(string name, int seed);
#endif

        // Only explicit name confirmation replaces the shared preference. Reading
        // a stale profile or changing sound settings must never roll it back.
        void SyncDeviceName(bool migrate = false)
        {
            nextNameCheck = Now + 1.5;
            if (storage == null || room != null || retrying || connecting ||
                ConfirmingName && (editingName || changedNameDraft || nameIssue != null)) return;
            string name = null;
#if UNITY_WEBGL && !UNITY_EDITOR
            name = HoldemDeviceName();
            if (migrate && string.IsNullOrEmpty(name) && Options.HasNickname)
                HoldemStoreName(Options.LastNickname, 1);
#elif UNITY_STANDALONE_WIN && !UNITY_EDITOR
            try
            {
                name = storage.SharedName.Read();
                if (migrate && string.IsNullOrEmpty(name) && Options.HasNickname)
                    name = storage.SharedName.Save(Options.LastNickname, true);
            }
            catch (Exception) { return; }
#endif
            if (!RoomProtocol.ValidName(name) || name == Options.LastNickname) return;
            Options.LastNickname = name;
            storage.SaveOptions();
            // A player might have confirmed a name in another window while
            // this unapplied suggestion was still visible. Never lose an edit.
            if (ConfirmingName)
            {
                Close();
                if (NameForInvite) ContinueInvitation();
                return;
            }
            if (menuPage == MenuPage.Home && modal == Window.None && View == null) dirty = true;
        }

        [UnityEngine.Scripting.Preserve]
        public void NameShareFailed(string unused)
        {
            Notify("昵称已在当前入口生效，本机同步失败，请检查权限");
        }

        void AskName(string error = null, bool edit = false)
        {
            if (edit) SyncDeviceName();
            // Keep edits separate from the identity used for room requests.
            editingName = edit;
            changedNameDraft = false;
            nameDraft = Options.HasNickname ? Options.LastNickname : RoomProtocol.PickName(nameRandom);
            nameIssue = error;
            Open(Window.Nickname);
        }

        void ConfirmName()
        {
            if (!ConfirmingName) return;
            string value = nameDraft.Trim();
            nameIssue = RoomProtocol.NameError(value);
            if (nameIssue != null) { UpdateNameHint(); return; }
            // Clicking OK on a suggested name is a choice in its own right.
            // Persist it before any network request so offline launches work too.
            Options.LastNickname = value;
            bool saved = storage.SaveOptions();
            bool shared = true;
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemStoreName(value, 0);
#elif UNITY_STANDALONE_WIN && !UNITY_EDITOR
            try { storage.SharedName.Save(value, false); saved = true; }
            catch (Exception) { shared = false; }
#endif
            Close();
            if (NameForInvite) ContinueInvitation();
            else if (saved && editingName) Notify("昵称已更新为 " + value);
            if (!saved) Notify("昵称仅本次有效，请检查存储权限");
            else if (!shared) NameShareFailed("");
        }

        void CancelName()
        {
            if (!ConfirmingName || (!NameForInvite && !editingName)) return;
            if (NameForInvite)
            {
                inviteAttempt = null;
                roomCode = "";
                menuPage = MenuPage.Home;
            }
            nameDraft = null;
            Close();
        }

        void NameDialog()
        {
            bool invited = NameForInvite;
            bool canCancel = invited || editingName;
            float height = compact ? 263 : portrait ? 307 : 336;
            pw = Mathf.Min(W - 26, 474);
            ph = Mathf.Min(H - 20, height);
            panel = Box(canvas, (W - pw) / 2, (H - ph) / 2, pw, ph, Panel, 18);
            panel.name = "nickname-dialog";
            panel.pickingMode = PickingMode.Position;
            Border(panel, Line);
            float pad = portrait || compact ? 19 : 28, w = pw - 2 * pad;
            float header = compact ? 56 : 73, editH = compact ? 50 : 58;
            Icon(panel, "player", pad, (header - 25) / 2, 25, Gold);
            Left(panel, editingName ? "修改昵称" : "确认昵称", pad + 34, 0, 120, header, 22, White, true);
            Right(panel, invited ? "房间 " + roomCode : editingName ? "下次入桌时使用" : "欢迎来到练习室",
                pw - pad - 164, 0, 164, header, 14, Muted);
            Box(panel, pad, header, w, 1, Line);
            float y = header + (compact ? 5 : 10);
            Left(panel, "你的游戏昵称", pad, y, w * .58f, 36, 16, White);
            Right(panel, "", pad + w * .54f, y, w * .46f, 36, 15, Mint).name = "nick-counter";
            var form = Box(panel, pad, y + 38, w, editH, Clear);
            form.name = "nickname-fields";
            RoomField(form, "nick", "你的游戏昵称", nameDraft, -1, 0, w, editH + 6, 20, true);
            var hint = Left(panel, "", pad, y + 40 + editH, w, compact ? 41 : 49, 14, Muted);
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.name = "nick-tip";
            float buttonH = compact ? 46 : 53, by = ph - buttonH - (compact ? 15 : 22);
            float offset = canCancel ? w * .35f + 9 : 0;
            if (canCancel) Tap(panel, "nick-cancel", "取消", pad, by, offset - 9, buttonH, 17, CancelName);
            Tap(panel, "nick-confirm", "确定", pad + offset, by, w - offset, buttonH, 19, ConfirmName, "primary");
            UpdateNameHint();
        }

        void UpdateNameHint()
        {
            if (!ConfirmingName) return;
            string value = nameDraft.Trim();
            int units = RoomProtocol.NameUnits(value);
            string error = nameIssue ?? RoomProtocol.NameError(value);
            var counter = panel.Q<Label>("nick-counter");
            counter.text = (units < 0 ? "—" : units.ToString()) + " / " + RoomProtocol.NameLimit + " 格";
            counter.style.color = error == null ? Mint : Loss;
            var hint = panel.Q<Label>("nick-tip");
            hint.text = error ?? "汉字占 2 格，英文字母、数字和 _ 各占 1 格";
            hint.style.color = error == null ? Muted : Loss;
            panel.Q<Button>("nick-confirm").SetEnabled(error == null);
        }

        // Measure with the actual scaled Practice Sans text. Only the label is
        // shortened. All data, lookup and export paths retain the full nickname.
        void FitNickname(Label label, string full, float width, float preferred, bool middle, bool inspect = false)
        {
            label.tooltip = full;
            label.style.overflow = Overflow.Hidden;
            label.style.textOverflow = TextOverflow.Clip;
            label.RegisterCallback<GeometryChangedEvent>(_ => {
                if (label.panel == null || label.resolvedStyle.fontSize <= 0) return;
                float nominal = label.resolvedStyle.fontSize;
                float Units(string s) => label.MeasureTextSize(s, 0, VisualElement.MeasureMode.Undefined,
                    0, VisualElement.MeasureMode.Undefined).x / nominal;
                float floor = preferred * .86f;
                float needed = Units(full);
                if (needed <= 0) return;
                float size = Mathf.Clamp((width - 1) / needed, floor, preferred);
                string display = full;
                if (needed * size > width - 1)
                {
                    for (int keep = full.Length - 1; keep > 0; keep--)
                    {
                        int right = middle ? keep / 2 : 0;
                        display = full.Substring(0, keep - right) + "…" + full.Substring(full.Length - right);
                        if (Units(display) * size <= width - 1) break;
                    }
                }
                label.style.fontSize = size;
                label.text = display;
            });
            if (inspect)
            {
                label.pickingMode = PickingMode.Position;
                label.RegisterCallback<ClickEvent>(evt => {
                    evt.StopPropagation();
                    // Preserve the current scroll position and do not rebuild the list.
                    toast?.RemoveFromHierarchy();
                    notice = "完整昵称  " + full;
                    noticeLife = 2.5f;
                    DrawToast();
                });
            }
        }
    }
}
