using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Holdem
{
    // A live decision can outlast a focus change. Keep its reminder separate from
    // the one-shot turn sound and from any redraws of the table.
    public sealed partial class PracticeGame
    {
        void UpdateTurnAlerts()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            FlashTaskbar(!Options.DisableTurnAlerts && !Application.isFocused && CanActNow && Timing);
#elif UNITY_WEBGL && !UNITY_EDITOR
            // The socket owns online turns even if the browser stops rendering Unity frames.
            bool enabled = !Options.DisableTurnAlerts;
            bool solo = !OnlineTable && CanActNow && Timing;
            if (webAlerts == enabled && soloTurn == solo) return;
            webAlerts = enabled;
            soloTurn = solo;
            HoldemTurnAlerts(enabled ? 1 : 0, solo ? 1 : 0);
#endif
        }

        void OnDisable()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            FlashTaskbar(false);
#elif UNITY_WEBGL && !UNITY_EDITOR
            webAlerts = null;
            HoldemTurnAlerts(-1, 0);
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr parent, IntPtr previous, string className, string title);
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool SetWindowText(IntPtr window, string text);

        // Match only this process, even when several copies of the player are open.
        static IntPtr PlayerWindow()
        {
            if (Application.isBatchMode) return IntPtr.Zero;
            using (var process = System.Diagnostics.Process.GetCurrentProcess())
            {
                var window = IntPtr.Zero;
                while ((window = FindWindowEx(IntPtr.Zero, window, "UnityWndClass", null)) != IntPtr.Zero)
                {
                    GetWindowThreadProcessId(window, out uint id);
                    if (id == process.Id) return window;
                }
            }
            return IntPtr.Zero;
        }

        static void UpdateWindowTitle()
        {
            // Renaming the Unity product would change the path of existing hand histories.
            var window = PlayerWindow();
            if (window != IntPtr.Zero) SetWindowText(window, Application.productName + " v" + Application.version);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct FlashInfo
        {
            public uint Size;
            public IntPtr Window;
            public uint Flags, Count, Timeout;
        }

        [DllImport("user32.dll")]
        static extern bool FlashWindowEx(ref FlashInfo info);

        bool flashing;
        void FlashTaskbar(bool active)
        {
            if (active == flashing || Application.isBatchMode) return;
            const uint FlashTray = 0x02, FlashUntilForeground = 0x0C, FlashStop = 0;
            var window = PlayerWindow();
            if (window == IntPtr.Zero) return;
            var info = new FlashInfo {
                Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = window,
                Flags = active ? FlashTray | FlashUntilForeground : FlashStop,
                Count = active ? uint.MaxValue : 0
            };
            // Windows owns the cadence. The return value describes the previous caption state.
            FlashWindowEx(ref info);
            flashing = active;
        }
#elif UNITY_WEBGL && !UNITY_EDITOR
        bool? webAlerts;
        bool soloTurn;
        [DllImport("__Internal")] static extern void HoldemTurnAlerts(int enabled, int soloReady);
        [DllImport("__Internal")] static extern int HoldemCanAskNotifications();
        [DllImport("__Internal")] static extern void HoldemAskNotifications();

        [UnityEngine.Scripting.Preserve]
        public void NotificationPermission(string result)
        {
            Notify(result == "granted" ? "已允许桌面通知" : "未允许桌面通知，仍会在标签页提示");
        }
#endif
    }
}
