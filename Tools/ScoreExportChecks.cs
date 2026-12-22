// Run ONLY in a fresh, private Win32 window station. A station owns a distinct
// clipboard. Never examine or write the user's interactive clipboard here.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Holdem;

static class ScoreExportChecks
{
    const string User = "user32.dll";
    [DllImport(User,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateWindowStationW(string name, int flags, int access, IntPtr security);
    [DllImport(User)] static extern bool SetProcessWindowStation(IntPtr station);
    [DllImport(User)] static extern IntPtr GetProcessWindowStation();
    [DllImport(User,CharSet=CharSet.Unicode)] static extern bool GetUserObjectInformationW(
        IntPtr obj,int index,StringBuilder data,int length,out int needed);
    [DllImport(User,CharSet=CharSet.Unicode)] static extern IntPtr CreateDesktopW(string name, IntPtr device,
        IntPtr mode, int flags, int access, IntPtr security);
    [DllImport(User)] static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport(User)] static extern bool OpenClipboard(IntPtr owner);
    [DllImport(User)] static extern bool CloseClipboard();
    [DllImport(User)] static extern IntPtr GetClipboardData(uint format);
    [DllImport(User,CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormatW(string name);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);

    static void Require(bool pass, string message)
    {
        if (!pass) throw new Exception("Failed " + message);
    }

    static void ConfirmBytes(uint format, byte[] expected)
    {
        IntPtr handle = GetClipboardData(format);
        Require(handle != IntPtr.Zero, "clipboard format " + format);
        var pointer = GlobalLock(handle);
        Require(pointer != IntPtr.Zero, "readback");
        try
        {
            var actual = new byte[expected.Length];
            Marshal.Copy(pointer,actual,0,actual.Length);
            for (int i = 0; i < actual.Length; i++)
                Require(actual[i] == expected[i], "data mismatch");
        }
        finally { GlobalUnlock(handle); }
    }

    static void CheckPaste(byte[] png, byte[] dib)
    {
        Require(WindowsScoreExport.Copy(png, dib), "image write");
        Require(OpenClipboard(IntPtr.Zero), "reader access");
        try
        {
            ConfirmBytes(8,dib);
            ConfirmBytes(RegisterClipboardFormatW("PNG"),png);
            bool busy = true;
            var sender = new Thread(() => busy = WindowsScoreExport.Copy(png,dib));
            sender.Start();
            sender.Join();
            Require(!busy,"busy clipboard must not claim success");
            ConfirmBytes(8,dib);
        }
        finally { CloseClipboard(); }
        Require(WindowsScoreExport.Copy(png,dib), "retry after contention");
    }

    // The DIB limit must only disable the optional clipboard image. Verify
    // the full PNG height and that a failed copy leaves the last image intact.
    static void CheckTallReport(byte[] previous)
    {
        const int width = 1080, rows = 32, height = rows * 1000;
        using (var writer = new ScorePng(width,height))
        {
            Require(writer.ClipboardDib == null, "oversize clipboard buffer");
            var band = new byte[width * rows * 3];
            for (int y = 0; y < height; y += rows) writer.AppendBand(band,rows);
            var png = writer.Finish();
            int actualHeight = (png[20]<<24) | (png[21]<<16) | (png[22]<<8) | png[23];
            Require(actualHeight == height, "full oversize PNG");
            Require(!WindowsScoreExport.Copy(png,null), "oversize copy cannot report success");
            Require(OpenClipboard(IntPtr.Zero), "previous image after oversize copy");
            try { ConfirmBytes(8,previous); }
            finally { CloseClipboard(); }
        }
        Console.WriteLine("PASS 1080x32000 complete PNG, clipboard capacity limit preserves previous image");
    }

    static int Main(string[] args)
    {
        string name = "HoldemCheck" + Guid.NewGuid().ToString("N");
        var station = CreateWindowStationW(name,1,0x37f,IntPtr.Zero);
        Require(station != IntPtr.Zero && SetProcessWindowStation(station), "isolated clipboard station");
        var verify = new StringBuilder(128);
        Require(GetUserObjectInformationW(GetProcessWindowStation(),2,verify,256,out _) &&
            verify.ToString() == name, "isolated window station name");
        var desk = CreateDesktopW("PasteTest",IntPtr.Zero,IntPtr.Zero,0,0x1ff,IntPtr.Zero);
        Require(desk != IntPtr.Zero && SetThreadDesktop(desk),"private desktop");
        using (var writer = new ScorePng(3,3))
        {
            writer.AppendBand(new byte[]{11,12,13,14,15,16,17,18,19, 1,2,3,4,5,6,7,8,9},2);
            writer.AppendBand(new byte[]{21,22,23,24,25,26,27,28,29},1);
            byte[] pixels = writer.ClipboardDib;
            Require(pixels.Length==76 && pixels[40]==23 && pixels[42]==21 && pixels[52]==13 &&
                pixels[64]==3 && pixels[66]==1 && pixels[75]==0,"BGR rows, orientation and padding");
            CheckPaste(writer.Finish(),pixels);
            CheckTallReport(pixels);
        }
        for (int i=0;i<args.Length;i+=2)
        {
            var png = File.ReadAllBytes(args[i]);
            var dib = File.ReadAllBytes(args[i+1]);
            CheckPaste(png,dib);
            Console.WriteLine("PASS full score on private clipboard " + BitConverter.ToInt32(dib,4)+" x "+BitConverter.ToInt32(dib,8));
        }
        Console.WriteLine("PASS separate Windows clipboard, CF_DIB + PNG readback, busy/retry, no interactive clipboard access");
        return 0;
    }
}
