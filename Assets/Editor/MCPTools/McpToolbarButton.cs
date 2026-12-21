using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SAOEditor
{
    /// <summary>在播放控件左侧显示 MCP 和项目目录，在 Step 右侧启动已发布的 PC 游戏。</summary>
    [InitializeOnLoad]
    internal static class McpToolbarButton
    {
        private const string ButtonName = "mcp-for-unity-shortcut";
        private const string LaunchName = "holdem-launch-windows";
        private static readonly string Player = Path.Combine(Directory.GetParent(Application.dataPath).FullName,
            "Builds", "HoldemPractice.exe");
        private static readonly Rect ButtonRect = new Rect(0, 0, 30, 20);
        private static readonly Rect FolderRect = new Rect(ButtonRect.xMax + 3f, 0, ButtonRect.width, ButtonRect.height);
        private static readonly GUIContent Content = new GUIContent();
        private static readonly GUIContent FolderContent = new GUIContent { tooltip = "打开项目所在目录" };

        // Unity 2022 没有公开的主工具栏扩展入口，只通过反射取得根节点。
        private static readonly System.Type ToolbarType = typeof(Editor).Assembly.GetType("UnityEditor.Toolbar");
        private static readonly FieldInfo RootField = ToolbarType?.GetField("m_Root",
            BindingFlags.NonPublic | BindingFlags.Instance);

        private static IMGUIContainer _button;
        private static UnityEditor.Toolbars.EditorToolbarButton _launcher;
        private static Texture _icon;
        private static string _packagePath;
        private static bool _connected;
        private static double _nextCheck;

        static McpToolbarButton()
        {
            if (Application.isBatchMode || RootField == null)
            {
                return;
            }

            EditorApplication.update += Update;
            AssemblyReloadEvents.beforeAssemblyReload += () =>
            {
                _button?.RemoveFromHierarchy();
                _launcher?.RemoveFromHierarchy();
            };
        }

        /// <summary>切换布局后工具栏可能重建，只在按钮脱离面板时重新查找。</summary>
        private static void Attach()
        {
            foreach (var toolbar in Resources.FindObjectsOfTypeAll(ToolbarType))
            {
                var root = RootField.GetValue(toolbar) as VisualElement;
                var zone = root?.Q("ToolbarZoneLeftAlign");
                var right = root?.Q("ToolbarZoneRightAlign");
                if (zone?.panel == null || right?.panel == null)
                {
                    continue;
                }

                zone.Q(ButtonName)?.RemoveFromHierarchy();
                _button = new IMGUIContainer(Draw) { name = ButtonName };
                _button.style.width = FolderRect.xMax;
                _button.style.height = ButtonRect.height;
                _button.style.alignSelf = Align.Center;
                _button.style.marginLeft = StyleKeyword.Auto;
                _button.style.marginRight = 6;
                zone.Add(_button);

                // 右侧区域为逆序排列。自动外边距将游戏图标贴到 Step 旁，保持播放控件居中。
                right.Q(LaunchName)?.RemoveFromHierarchy();
                var icon = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Holdem/HoldemIcon.png");
                _launcher = new UnityEditor.Toolbars.EditorToolbarButton(icon, LaunchPlayer) { name = LaunchName };
                _launcher.style.width = 32;
                _launcher.style.height = 20;
                _launcher.style.alignSelf = Align.Center;
                _launcher.style.marginRight = StyleKeyword.Auto;
                right.Add(_launcher);
                return;
            }
        }

        /// <summary>面板关闭时也检查实际会话，仅在状态或包路径改变时请求重绘。</summary>
        private static void Update()
        {
            var now = EditorApplication.timeSinceStartup;
            if (now < _nextCheck)
            {
                return;
            }

            _nextCheck = now + 0.25;
            if (_button?.panel == null || _launcher?.panel == null)
            {
                Attach();
            }
            if (_launcher != null)
            {
                bool available = File.Exists(Player) && !BuildPipeline.isBuildingPlayer;
                _launcher.SetEnabled(available);
                _launcher.tooltip = available ? "启动 PC 版 · Builds/HoldemPractice.exe" : "请先完成 Windows 版发布";
            }

            var connected = McpToolbarShortcut.HasActiveSession();
            var packagePath = McpPackageInstaller.AssetPath;
            var tooltip = McpPackageInstaller.IsInstalled
                ? (connected ? "打开 MCP 面板（已连接）" : "打开 MCP 面板并连接（未连接）")
                : "MCP for Unity 未安装，点击安装";
            if (_connected == connected && _packagePath == packagePath && Content.tooltip == tooltip)
            {
                return;
            }

            _connected = connected;
            Content.tooltip = tooltip;
            if (_packagePath != packagePath)
            {
                _packagePath = packagePath;
                _icon = null;
            }
            _button?.MarkDirtyRepaint();
        }

        // 始终从发布入口启动，保持 Unity 当前场景和 Play 状态不变。
        private static void LaunchPlayer()
        {
            if (!File.Exists(Player) || BuildPipeline.isBuildingPlayer) return;
            try
            {
                using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
                    FileName = Player, WorkingDirectory = Path.GetDirectoryName(Player), UseShellExecute = true
                })) { }
            }
            catch (System.Exception ex)
            {
                Debug.LogError("无法启动 PC 版 " + Player + "\n" + ex.Message);
            }
        }

        // 编辑器中的 dataPath 指向 Assets，取其父目录以适配项目移动或更名。
        private static void OpenProjectFolder()
        {
            EditorUtility.OpenWithDefaultApp(Directory.GetParent(Application.dataPath).FullName);
        }

        private static Rect IconRect(Rect button) => new Rect(button.center.x - 8f, button.center.y - 8f, 16f, 16f);

        private static void Draw()
        {
            if (GUI.Button(ButtonRect, Content))
            {
                EditorApplication.delayCall += McpToolbarShortcut.Open;
            }

            if (GUI.Button(FolderRect, FolderContent))
            {
                EditorApplication.delayCall += OpenProjectFolder;
            }

            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            GUI.DrawTexture(IconRect(FolderRect), EditorGUIUtility.IconContent("Folder Icon").image, ScaleMode.ScaleToFit);

            if (_icon == null)
            {
                _icon = string.IsNullOrEmpty(_packagePath) ? null
                    : AssetDatabase.LoadAssetAtPath<Texture2D>($"{_packagePath}/package-icon.png");
                _icon ??= EditorGUIUtility.IconContent("d_Profiler.NetworkMessages").image;
            }

            var iconRect = IconRect(ButtonRect);
            if (_icon != null)
            {
                GUI.DrawTexture(iconRect, _icon, ScaleMode.ScaleToFit);
            }

            var outline = new Rect(iconRect.xMax - 5f, iconRect.yMax - 8f, 10f, 10f);
            var dot = new Rect(outline.x + 1f, outline.y + 1f, 8f, 8f);
            DrawDisc(outline, new Color32(32, 32, 32, 255));
            DrawDisc(dot, _connected ? new Color32(86, 220, 111, 255) : new Color32(250, 84, 88, 255));
        }

        // 用三个矩形切掉圆点的角像素，避免额外的贴图资源。
        private static void DrawDisc(Rect rect, Color color)
        {
            EditorGUI.DrawRect(new Rect(rect.x + 2f, rect.y, rect.width - 4f, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y + 2f, rect.width, rect.height - 4f), color);
        }
    }
}
