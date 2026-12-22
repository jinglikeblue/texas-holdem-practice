#if UNITY_STANDALONE_WIN || NET10_0_OR_GREATER
using System;
using System.IO;
using System.Text;

namespace Holdem
{
    // The only shared player preference. Keep it in the current Windows user's
    // profile, outside the application version, room instance and machine board.
    public sealed class DeviceNickname
    {
        public static string UserFolder => Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "HoldemPractice", "Player");
        readonly string folder, path;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public DeviceNickname(string directory)
        {
            folder = Path.GetFullPath(directory);
            path = Path.Combine(folder, "nickname.txt");
        }

        public string Read()
        {
            if (!File.Exists(path)) return "";
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                if (input.Length > 96) return "";
                using (var reader = new StreamReader(input, Utf8))
                {
                    string name = reader.ReadToEnd().Trim();
                    return RoomProtocol.ValidName(name) ? name : "";
                }
            }
        }

        // An old device/browser profile can seed an empty file but must never
        // overwrite a different confirmed name on an ordinary settings save.
        public string Save(string name, bool seedOnly)
        {
            if (!RoomProtocol.ValidName(name)) throw new ArgumentException("昵称格式无效");
            Directory.CreateDirectory(folder);
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("请检查昵称目录");
            using (var guard = new FileStream(Path.Combine(folder, ".nickname.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None))
            {
                string stored = Read();
                if (name == stored || (seedOnly && stored.Length != 0)) return stored;
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temporary, name, Utf8);
                    if (File.Exists(path)) File.Replace(temporary, path, null);
                    else File.Move(temporary, path);
                    return name;
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
        }
    }
}
#endif
