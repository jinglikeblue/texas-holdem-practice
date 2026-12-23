using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Holdem
{
    // Use real in-place controls on both platforms. DOM inputs support mobile keyboards,
    // composition and paste without an additional dialog or a hidden Unity text box.
    public sealed partial class PracticeGame
    {
        readonly System.Random nameRandom = new System.Random(Guid.NewGuid().GetHashCode());
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void HoldemRoomField(string key, string label, string value, int limit,
            float x, float y, float width, float height, float fontSize, int masked);
        [DllImport("__Internal")] static extern void HoldemRoomValue(string key, string value);
        [DllImport("__Internal")] static extern void HoldemPinMask(int masked);
        [DllImport("__Internal")] static extern void HoldemKeepFields(int mode);
        [DllImport("__Internal")] static extern void HoldemCopy(string text);
        [DllImport("__Internal")] static extern int HoldemNewPin();
#endif

        static bool HasChinese(string name)
        {
            foreach (char c in name) if (c >= '\u4e00') return true;
            return false;
        }

        void RandomRoomDefaults()
        {
            // Generate a new PIN only when opening the creation form or rerolling.
#if UNITY_WEBGL && !UNITY_EDITOR
            int pin = HoldemNewPin();
#else
            var bytes = new byte[2];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                do rng.GetBytes(bytes); while (BitConverter.ToUInt16(bytes, 0) >= 60000);
            }
            int pin = BitConverter.ToUInt16(bytes, 0) % 10000;
#endif
            createPin = pin.ToString("D4");
            joinPin = "";
        }

        // Match the array of allowed input sets in Room.jslib. In particular
        // the lobby address can never survive over the top of a modal.
        int FormMode
        {
            get
            {
                if (ConfirmingName) return 5;
                if (modal == Window.QuickFilter || modal == Window.QuickBuy && !buyTable.FixedBuy) return 6;
                if (!InRoomBrowser) return 0;
                switch (modal)
                {
                    case Window.FriendCreate: return 1;
                    case Window.None: return 2;
                    case Window.FriendList: return 3;
                    case Window.RoomPin: return 4;
                    default: return 0;
                }
            }
        }

        bool FieldActive(string key)
        {
            switch (key)
            {
                case "address": return FormMode == 2;
                case "code": return FormMode == 4;
                case "pin": return FormMode == 1 || FormMode == 4;
                case "nick": return FormMode == 5;
                case "buy": return FormMode == 6;
                default: return false;
            }
        }

        void SyncBrowserFields()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            int mode = FormMode;
            UnityEngine.WebGLInput.captureAllKeyboardInput = mode == 0 || mode == 3;
            HoldemKeepFields(mode);
#endif
        }

        void SetFormValue(string key, string value)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemRoomValue(key, value);
#else
            root.Q<TextField>("field-" + key)?.SetValueWithoutNotify(value);
            Placeholder(key, value);
#endif
        }

        void SetJoinPinVisibility()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemPinMask(joinPinVisible ? 0 : 1);
#else
            var pin = root.Q<TextField>("field-pin");
            if (pin != null) pin.isPasswordField = !joinPinVisible;
#endif
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        void Placeholder(string key, string value)
        {
            var hint = root.Q<Label>("empty-" + key);
            if (hint != null) hint.style.display = value.Length == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }
#endif

        void RoomField(VisualElement form, string key, string title, string value, int limit,
            float y, float width, float step, float font)
        {
            float height = step - 6;
            float size = key == "address" ? font - 2 : font + 1;
#if UNITY_WEBGL && !UNITY_EDITOR
            var field = Box(form, 0, y, width, height, Panel, 9);
            field.name = "field-" + key;
            field.RegisterCallback<GeometryChangedEvent>(_ => {
                if (!FieldActive(key) || field.panel == null) return;
                var r = field.worldBound;
                float dx = density / Screen.width, dy = density / Screen.height;
                HoldemRoomField(key, title, RoomValue(key), limit, r.x * dx, r.y * dy, r.width * dx, r.height * dy,
                    size * dy, key == "pin" && modal == Window.RoomPin && !joinPinVisible ? 1 : 0);
            });
#else
            bool mask = key == "pin" && modal == Window.RoomPin && !joinPinVisible;
            var field = new TextField { maxLength = limit, isPasswordField = mask, value = value };
            field.name = "field-" + key;
            At(form, field, 0, y, width, height);
            field.AddToClassList("room-input");
            field.style.fontSize = size;
            if (key == "pin" || key == "code")
            {
                var hint = Left(form, key == "code" ? "请输入 6 位房号" : "请输入 4 位数字口令",
                    13, y, width - 19, height, compact || portrait ? 14 : 16, Muted);
                hint.name = "empty-" + key;
                hint.style.display = value.Length == 0 ? DisplayStyle.Flex : DisplayStyle.None;
                // Focus after layout, once the field is attached. Do not open
                // a soft keyboard while displaying a phone dialog.
                if (!TouchScreenKeyboard.isSupported && (key == "code" ? !RoomProtocol.Digits(roomCode,6,6) :
                    creating || RoomProtocol.Digits(roomCode,6,6)))
                    field.schedule.Execute(() => {
                        if (field.panel == null || !FieldActive(key)) return;
                        field.Focus();
                        field.SelectAll();
                    });
            }
            field.RegisterValueChangedCallback(e => {
                if (field.panel == null || !FieldActive(key)) return;
                if (key == "pin" || key == "code") Placeholder(key, e.newValue);
                ChangeRoomField(key, e.newValue);
            });
            field.RegisterCallback<KeyDownEvent>(e => {
                if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                if (!string.IsNullOrEmpty(Input.compositionString)) return;
                e.StopPropagation();
                field.Blur();
                if (key == "nick") ConfirmName();
                else if (key == "code" && RoomProtocol.Digits(roomCode,6,6)) root.Q<TextField>("field-pin")?.Focus();
                else if (key == "pin") ConnectRoom();
            });
#endif
        }

        string RoomValue(string key)
        {
            switch (key)
            {
                case "address": return serverAddress;
                case "pin": return FormPin;
                case "code": return roomCode;
                case "nick": return nameDraft;
                case "buy": return modal == Window.QuickFilter ? filterAmount : buyText;
                default: return "";
            }
        }

        // Never rebuild the panel on a keystroke. The browser also sends
        // keyboard actions for focused native inputs, including composition.
        void ChangeRoomField(string key, string value)
        {
            if (key == "back")
            {
                if (InRoomBrowser && (FriendFormOpen || modal == Window.FriendList)) BackAction();
                return;
            }
            if (ConfirmingName)
            {
                if (key == "confirm") { ConfirmName(); return; }
                if (key == "cancel") { CancelName(); return; }
                if (key != "nick") return;
                changedNameDraft |= nameDraft != value;
                nameDraft = value;
                nameIssue = null;
                UpdateNameHint();
                return;
            }
            if (key == "submit" && FriendFormOpen) { ConnectRoom(); return; }
            if (!FieldActive(key)) return;
            if (key == "buy")
            {
                if (modal == Window.QuickFilter) filterAmount = value;
                else ChangeBuy(value,false);
                return;
            }

            failure = null;
            if (key == "address")
            {
                openingDesk = null;
                if (PastedDeskLink(value)) return;
                serverAddress = value;
                if (RoomProtocol.ParseAddress(value, out _, out var invite, out var inviteKey) && invite.Length > 0)
                {
                    serverAddress = value.Trim().Split('#')[0].TrimEnd('/');
                    JoinInvitation(invite, inviteKey);
                }
                else ResetDirectory(true);
                return;
            }
            if (key == "pin")
            {
                if (creating) createPin = value;
                else joinPin = value;
            }
            if (key == "code" && roomCode != value)
            {
                // A PIN belongs to a single room, even during a partial edit.
                roomCode = value;
                joinPin = "";
                joinPinVisible = false;
                SetFormValue("pin", "");
                SetJoinPinVisibility();
            }
            RefreshFriendForm();
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [UnityEngine.Scripting.Preserve]
        public void RoomFieldChanged(string data)
        {
            int cut = data.IndexOf('|');
            if (cut > 0) ChangeRoomField(data.Substring(0, cut), data.Substring(cut + 1));
        }
#endif

        void CopyRoomValue(string value)
        {
            if (string.IsNullOrEmpty(value)) { Notify("暂无可复制的内容"); return; }
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemCopy(value);
#else
            GUIUtility.systemCopyBuffer = value;
            RoomCopied("1");
#endif
        }

        [UnityEngine.Scripting.Preserve]
        public void RoomCopied(string ok) => Notify(ok == "1" ? "已复制" : "复制失败，请手动选择并复制");
    }
}
