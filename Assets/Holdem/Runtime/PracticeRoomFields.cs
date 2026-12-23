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
            float x, float y, float width, float height, float fontSize);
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
            // Only the creation PIN is generated when entering the room browser.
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

        void SyncBrowserFields()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            bool buying = modal == Window.QuickFilter || modal == Window.QuickBuy && !buyTable.FixedBuy;
            UnityEngine.WebGLInput.captureAllKeyboardInput = !ShowingRoomForm && !ConfirmingName && !buying;
            HoldemKeepFields(buying ? 6 : ConfirmingName ? 5 : !ShowingRoomForm ? 0 : creating ? 1 : modal == Window.RoomPin ? (manualCode ? 4 : 3) : 2);
#endif
        }

        void RoomField(VisualElement form, string key, string title, string value, int limit,
            float y, float width, float step, float font, bool standalone = false)
        {
            float lw = compact ? 78 : portrait ? 78 : 116;
            float copy = compact || portrait ? 56 : 76;
            if (standalone) lw = copy = 0;
            float fieldW = width - lw - copy, height = step - 6;
            if (!standalone) Left(form, title, 0, y, lw, height, font, Muted);
            float size = key == "address" ? font - 2 : font + 1;
#if UNITY_WEBGL && !UNITY_EDITOR
            var field = Box(form, lw, y, fieldW, height, Panel, 9);
            field.name = "field-" + key;
            field.RegisterCallback<GeometryChangedEvent>(_ => {
                if ((key == "buy" ? modal != Window.QuickBuy && modal != Window.QuickFilter : standalone ? !ConfirmingName : !ShowingRoomForm) || field.panel == null ||
                    (modal == Window.RoomPin && form.name != "pin-fields")) return;
                var r = field.worldBound;
                float dx = density / Screen.width, dy = density / Screen.height;
                HoldemRoomField(key, title, value, limit, r.x * dx, r.y * dy, r.width * dx, r.height * dy, size * dy);
            });
#else
            var field = new TextField { maxLength = limit, isPasswordField = false, value = value };
            field.RegisterValueChangedCallback(e => ChangeRoomField(key, e.newValue));
            field.RegisterCallback<KeyDownEvent>(e => {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    if (!string.IsNullOrEmpty(Input.compositionString)) return;
                    field.Blur();
                    if (standalone) { e.StopPropagation(); if (key == "nick") ConfirmName(); }
                }
            });
            field.name = "field-" + key;
            At(form, field, lw, y, fieldW, height);
            field.AddToClassList("room-input");
            field.style.fontSize = size;
#endif
            if (!standalone) Tap(form, "copy-" + key, "复制", width - copy + 6, y, copy - 6, height,
                font - 2, () => CopyRoomValue(RoomValue(key)));
        }

        string RoomValue(string key)
        {
            switch (key)
            {
                case "address": return serverAddress;
                case "pin": return FormPin;
                case "code": return roomCode;
                default: return "";
            }
        }

        // Never draw on every keystroke. Rebuilding the panel would steal focus during IME composition.
        void ChangeRoomField(string key, string value)
        {
            if (key == "buy")
            {
                if (modal == Window.QuickFilter) filterAmount = value;
                else ChangeBuy(value,false);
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
            if (!ShowingRoomForm) return;
            switch (key)
            {
                case "address":
                    openingDesk = null;
                    if (PastedDeskLink(value)) return;
                    serverAddress = value;
                    if (RoomProtocol.ParseAddress(value, out _, out var invite, out var inviteKey) && invite.Length > 0)
                    {
                        serverAddress = value.Trim().Split('#')[0].TrimEnd('/');
                        JoinInvitation(invite, inviteKey);
                        return;
                    }
                    else if (BrowsingRooms) ResetDirectory();
                    break;
                case "pin":
                    if (creating) createPin = value;
                    else joinPin = value;
                    break;
                case "code":
                    // A PIN entered against a previous room must never be resubmitted to a different one.
                    if (roomCode.Length == 6 && roomCode != value)
                    {
                        joinPin = "";
                        root.Q<TextField>("field-pin")?.SetValueWithoutNotify("");
                    }
                    roomCode = value;
                    break;
            }
            if (modal == Window.RoomPin) UpdateJoinButtons();
            if (failure != null)
            {
                failure = null;
                var hint = root.Q<Label>("room-error");
                if (hint != null) hint.text = "";
            }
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
