using System;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Collections;
using System.Threading.Tasks;
#endif

namespace Holdem
{
    // Only a completed write becomes the target of "打开目录". A failed export
    // cannot redirect the user to a previous report or the leaderboard store.
    public sealed partial class PracticeGame
    {
        string lastScoreFile;
        bool locatingScore, showExportIssue;

        void ResetScoreDelivery()
        {
            lastScoreFile = null;
            showExportIssue = false;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            pendingImage = null;
            folderIssue = null;
#endif
        }

        void DismissExportIssue()
        {
            showExportIssue = false;
            dirty = true;
        }

        void LocateScore()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (!locatingScore && lastScoreFile != null) StartCoroutine(LocateScoreFile(lastScoreFile));
#else
            if (lastScoreFile != null) Application.OpenURL(new Uri(Path.GetDirectoryName(lastScoreFile)).AbsoluteUri);
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        sealed class PendingImage
        {
            public string Name;
            public byte[] Png, Dib;
            public bool Saved, Copied;
        }
        PendingImage pendingImage;
        string folderIssue;

        IEnumerator LocateScoreFile(string file)
        {
            locatingScore = true;
            DismissExportIssue();
            folderIssue = null;
            // Show immediate feedback before making the potentially slow shell call.
            yield return null;
            var task = WindowsScoreExport.ShowFile(file);
            double until = Now + 8;
            while (!task.IsCompleted && Now < until) yield return null;
            locatingScore = false;
            dirty = true;
            if (file != lastScoreFile) yield break;
            switch (task.IsCompleted ? task.Result : WindowsScoreExport.OpenResult.Failed)
            {
                case WindowsScoreExport.OpenResult.Selected: Notify("已请求定位导出文件"); break;
                case WindowsScoreExport.OpenResult.Folder: Notify("已请求打开积分目录"); break;
                case WindowsScoreExport.OpenResult.Missing: Notify("文件已移走，已请求打开原目录"); break;
                default:
                    folderIssue = Path.GetDirectoryName(file);
                    showExportIssue = true;
                    break;
            }
        }

        static bool SaveScoreFile(string path, byte[] bytes)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, path);
                return true;
            }
            catch (Exception) { return false; }
            finally { try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { } }
        }

        IEnumerator DeliverScoreImage(PendingImage result, bool save, bool copy)
        {
            buildingImage = true;
            DismissExportIssue();
            try
            {
                string file = null;
                if (save && !result.Saved)
                {
                    try { file = Path.GetFullPath(Path.Combine(ScoresDirectory(), result.Name)); }
                    catch (Exception) { /* Clipboard can still succeed. */ }
                }
                var writer = file != null ? Task.Run(() => SaveScoreFile(file, result.Png)) : null;
                var clipboard = copy && !result.Copied ? Task.Run(() => WindowsScoreExport.Copy(result.Png, result.Dib)) : null;
                while (writer?.IsCompleted == false || clipboard?.IsCompleted == false) yield return null;
                if (writer?.Status == TaskStatus.RanToCompletion && writer.Result) result.Saved = true;
                if (clipboard?.Status == TaskStatus.RanToCompletion && clipboard.Result) result.Copied = true;
                if (result != pendingImage) yield break;
                if (result.Saved && file != null) lastScoreFile = file;
                if (result.Saved && result.Copied)
                {
                    pendingImage = null;
                    Notify("图片已复制，可直接粘贴 · PNG 已保存");
                    yield break;
                }
                if (result.Copied) result.Dib = null;
                showExportIssue = true;
                if (modal != Window.Scores) Notify(result.Copied ? "图片已复制，保存失败" :
                    result.Saved ? "图片已保存，未能复制" : "图片复制和保存均失败");
            }
            finally { buildingImage = false; dirty = true; }
        }

        void ExportIssuePanel()
        {
            var image = pendingImage;
            bool folder = folderIssue != null;
            bool saved = image?.Saved == true, copied = image?.Copied == true;
            string title = folder ? "无法打开目录" : copied ? "图片已复制" : saved ? "图片已保存" : "图片导出未完成";
            Dialog(594, compact ? 336 : 396, title, DismissExportIssue);
            float width = pw - Pad * 2, bh = compact ? 43 : 49, bottom = ph - bh - 17;
            string note = folder ? "请检查此目录是否存在以及是否有访问权限。" :
                copied ? "已复制完整图片，可直接粘贴。PNG 未保存，请检查目录权限或磁盘空间后重试。" :
                (image?.Dib == null ? "长图超出剪贴板可用容量，未截断图片。" : "剪贴板暂时不可用，可以重试复制。") +
                (saved ? "完整 PNG 已保存。" : "文件未保存，请检查权限和可用空间。也可返回导出 CSV。");
            float y = TitleH + 5, area = bottom - y - 11;
            var info = Left(panel, note, Pad, y, width, folder ? 48 : area, Font - 1, White);
            info.style.whiteSpace = WhiteSpace.Normal;
            if (folder)
            {
                float fieldH = area - 48 - 45;
                var text = At(panel, new TextField { value = folderIssue, isReadOnly = true, multiline = true },
                    Pad, y + 48, width, fieldH);
                text.name = "score-path";
                text.AddToClassList("room-input");
                text.style.fontSize = Font - 2;
                text.style.whiteSpace = WhiteSpace.Normal;
                var warning = Left(panel, "复制路径会替换剪贴板中的图片。", Pad, y + 48 + fieldH, width, 45, Font - 2, Gold);
                warning.style.whiteSpace = WhiteSpace.Normal;
            }
            float w = (width - 16) / 3;
            Tap(panel, "score-export-back", "返回积分", Pad, bottom, w, bh, Font - 2, DismissExportIssue);
            if (folder)
            {
                Tap(panel, "score-copy-path", "复制路径", Pad + w + 8, bottom, w, bh, Font - 2, () => CopyRoomValue(folderIssue));
                Tap(panel, "score-retry-open", "重试打开", Pad + 2*w + 16, bottom, w, bh, Font - 2, LocateScore, "primary");
                return;
            }
            if (image == null) return;
            Tap(panel, "score-retry-save", saved ? "打开目录" : "重试保存", Pad + w + 8, bottom, w, bh, Font - 2,
                () => { if (saved) LocateScore(); else StartCoroutine(DeliverScoreImage(image, true, false)); });
            Tap(panel, "score-retry-copy", copied ? "已复制" : "重试复制", Pad + 2*w + 16, bottom, w, bh,
                Font - 2, () => StartCoroutine(DeliverScoreImage(image, false, true)), "primary")
                .SetEnabled(!copied && image.Dib != null);
        }
#endif
    }
}
