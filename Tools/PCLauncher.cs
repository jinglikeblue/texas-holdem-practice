// The small, fixed-name entry lives in Builds. The published relative path travels
// inside this executable, so moving the whole folder requires no absolute-path fixes.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("Holdem Practice")]
[assembly: AssemblyDescription("启动已发布的 Windows 版德州扑克练习室")]

internal static class PCLauncher
{
    [STAThread]
    private static int Main()
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            string relative;
            using (var reader = new StreamReader(assembly.GetManifestResourceStream("PlayerPath")))
                relative = reader.ReadToEnd();
            string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, relative);
            if (!File.Exists(file)) throw new FileNotFoundException("找不到游戏文件，请重新发布 Windows 版。\n" + file);

            // Keep Unity's original flags and quoting, skipping only this executable's name.
            string command = Environment.CommandLine.TrimStart();
            int end = command.StartsWith("\"") ? command.IndexOf('"', 1) + 1 : command.IndexOf(' ');
            var start = new ProcessStartInfo(file) {
                WorkingDirectory = Path.GetDirectoryName(file),
                Arguments = end > 0 ? command.Substring(end).TrimStart() : "",
                UseShellExecute = false
            };
            using (Process.Start(start)) { }
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "无法启动德州扑克练习室", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }
}
