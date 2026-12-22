#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Holdem
{
    // Windows only. Save/copy are independent. No clipboard content is read,
    // and the shell receives a verified absolute filename, not a command line.
    internal static class WindowsScoreExport
    {
        const string User = "user32.dll", Kernel = "kernel32.dll", Shell = "shell32.dll";
        [DllImport(User)] static extern bool OpenClipboard(IntPtr owner);
        [DllImport(User)] static extern bool CloseClipboard();
        [DllImport(User)] static extern bool EmptyClipboard();
        [DllImport(User)] static extern IntPtr SetClipboardData(uint format, IntPtr memory);
        [DllImport(User, CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormatW(string name);
        [DllImport(Kernel)] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport(Kernel)] static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport(Kernel)] static extern bool GlobalUnlock(IntPtr handle);
        [DllImport(Kernel)] static extern IntPtr GlobalFree(IntPtr handle);
        [DllImport(User, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateWindowExW(int extended, string cls, string caption, int style,
            int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr module, IntPtr param);
        [DllImport(User)] static extern bool DestroyWindow(IntPtr window);
        [DllImport("ole32.dll")] static extern int CoInitializeEx(IntPtr reserved, int mode);
        [DllImport("ole32.dll")] static extern void CoUninitialize();
        [DllImport(Shell, CharSet = CharSet.Unicode)]
        static extern int SHParseDisplayName(string path, IntPtr context, out IntPtr item, uint mask, IntPtr attributes);
        [DllImport(Shell)] static extern int SHOpenFolderAndSelectItems(IntPtr path, uint count, IntPtr items, uint flags);
        [DllImport(Shell, CharSet = CharSet.Unicode)] static extern IntPtr ShellExecuteW(IntPtr window, string verb,
            string file, string args, string directory, int show);

        static IntPtr Prepare(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return IntPtr.Zero;
            IntPtr memory = GlobalAlloc(2, (UIntPtr)(uint)bytes.Length);
            if (memory == IntPtr.Zero) return memory;
            IntPtr pointer = GlobalLock(memory);
            if (pointer == IntPtr.Zero) { GlobalFree(memory); return IntPtr.Zero; }
            try { Marshal.Copy(bytes, 0, pointer, bytes.Length); }
            finally { GlobalUnlock(memory); }
            return memory;
        }

        public static bool Copy(byte[] png, byte[] dib)
        {
            IntPtr owner = IntPtr.Zero, image = IntPtr.Zero, native = IntPtr.Zero;
            try
            {
                // A message-only owner also works if the game window loses focus
                // while the complete report is being generated.
                owner = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 0, 0, new IntPtr(-3),
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (owner == IntPtr.Zero || dib == null) return false;
                native = Prepare(dib);
                if (native == IntPtr.Zero) return false;
                uint pngFormat = RegisterClipboardFormatW("PNG");
                if (pngFormat != 0) image = Prepare(png);
                // Prepare everything before opening the clipboard. Retry only
                // transient contention, never empty it repeatedly.
                for (int attempt = 0; !OpenClipboard(owner); attempt++)
                {
                    if (attempt >= 5) return false;
                    Thread.Sleep(28 * (attempt + 1));
                }
                try
                {
                    if (!EmptyClipboard()) return false;
                    if (SetClipboardData(8, native) != IntPtr.Zero) native = IntPtr.Zero;
                    if (image != IntPtr.Zero && SetClipboardData(pngFormat, image) != IntPtr.Zero) image = IntPtr.Zero;
                    return native == IntPtr.Zero;
                }
                finally { CloseClipboard(); }
            }
            catch (Exception) { return false; }
            finally
            {
                // After a successful SetClipboardData Windows owns the handle.
                if (image != IntPtr.Zero) GlobalFree(image);
                if (native != IntPtr.Zero) GlobalFree(native);
                if (owner != IntPtr.Zero) DestroyWindow(owner);
            }
        }

        public enum OpenResult { Failed, Selected, Folder, Missing }
        public static Task<OpenResult> ShowFile(string file)
        {
            var result = new TaskCompletionSource<OpenResult>();
            // Use a dedicated apartment so Explorer startup cannot stall live play.
            var worker = new Thread(() => {
                try { result.TrySetResult(Locate(file)); }
                catch (Exception) { result.TrySetResult(OpenResult.Failed); }
            }) { IsBackground = true, Name = "Holdem score location" };
            // Mono initializes a new thread as MTA on entry unless this is
            // selected before Start. Explorer requires an STA shell caller.
            try { worker.SetApartmentState(ApartmentState.STA); worker.Start(); }
            catch (Exception) { result.TrySetResult(OpenResult.Failed); }
            return result.Task;
        }

        static OpenResult Locate(string file)
        {
            if (string.IsNullOrEmpty(file) || !Path.IsPathRooted(file)) return OpenResult.Failed;
            string directory = Path.GetDirectoryName(file);
            if (!Directory.Exists(directory)) return OpenResult.Failed;
            bool present = File.Exists(file);
            if (CoInitializeEx(IntPtr.Zero, 2) < 0) return OpenResult.Failed;
            try
            {
                if (present && SHParseDisplayName(file, IntPtr.Zero, out var item, 0, IntPtr.Zero) == 0)
                {
                    try
                    {
                        if (item != IntPtr.Zero && SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0) == 0)
                            return OpenResult.Selected;
                    }
                    finally { if (item != IntPtr.Zero) Marshal.FreeCoTaskMem(item); }
                }
                if (ShellExecuteW(IntPtr.Zero, "open", directory, null, null, 1).ToInt64() <= 32) return OpenResult.Failed;
                return present ? OpenResult.Folder : OpenResult.Missing;
            }
            finally { CoUninitialize(); }
        }
    }
}
#endif
