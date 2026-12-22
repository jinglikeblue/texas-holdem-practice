using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

// A GUI-subsystem shortcut keeps normal LAN hosting independent of any terminal.
// It forwards no user-supplied arguments or environment-specific paths.
internal static class RoomLanLauncher
{
    [STAThread]
    static int Main()
    {
        try
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "HoldemPractice_Data", "RoomServer");
            var info = new ProcessStartInfo(Path.Combine(folder, "Holdem.RoomServer.exe"), "--lan") {
                UseShellExecute = false, WorkingDirectory = folder, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
            };
            using (var child = Process.Start(info)) { if (child != null) return 0; }
        }
        catch (Exception) { }
        MessageBox.Show("无法启动局域网服务，请完整解压 Windows 压缩包。", "RoomServer",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return 1;
    }
}
