using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;

namespace SAOEditor
{
    /// <summary>隔离可选 MCP 包的运行时调用，使缺包时编辑器程序集仍可编译。</summary>
    internal sealed class McpForUnityApi
    {
        /// <summary>插件当前选择的传输方式。</summary>
        internal enum Transport { Unknown, Stdio, Http, HttpRemote }

        /// <summary>区分传输连接和服务端注册。</summary>
        internal enum Session { Disconnected, Registering, Registered }

        /// <summary>从插件定位器取得当前服务控制对象。</summary>
        private readonly PropertyInfo _server;

        /// <summary>从插件定位器取得当前编辑器桥接。</summary>
        private readonly PropertyInfo _bridge;

        /// <summary>从插件定位器取得当前传输管理器。</summary>
        private readonly PropertyInfo _manager;

        /// <summary>HTTP 服务管理接口中已校验并缓存的方法。</summary>
        private readonly Dictionary<string, MethodInfo> _serverMethods;

        /// <summary>识别当前域持有的服务进程句柄。</summary>
        private readonly PropertyInfo _hasLaunchHandle;

        /// <summary>从插件桥接获取 stdio 监听状态。</summary>
        private readonly PropertyInfo _bridgeRunning;

        /// <summary>插件桥接的异步连接入口。</summary>
        private readonly MethodInfo _startBridge;

        /// <summary>插件桥接的异步状态同步入口。</summary>
        private readonly MethodInfo _verifyBridge;

        /// <summary>从传输管理器查询 HTTP 状态快照。</summary>
        private readonly MethodInfo _getState;

        /// <summary>从传输管理器取得当前 HTTP 客户端。</summary>
        private readonly MethodInfo _getClient;

        /// <summary>读取传输状态快照的连接标记。</summary>
        private readonly PropertyInfo _stateConnected;

        /// <summary>读取传输状态快照中的会话 ID。</summary>
        private readonly PropertyInfo _stateSessionId;

        /// <summary>判断实际 HTTP 客户端当前是否连接。</summary>
        private readonly PropertyInfo _clientConnected;

        /// <summary>读取 HTTP 客户端的实时会话状态。</summary>
        private readonly PropertyInfo _clientState;

        /// <summary>插件读取当前传输配置的入口。</summary>
        private readonly MethodInfo _getTransport;

        /// <summary>返回已配置的 HTTP Local 地址。</summary>
        private readonly Func<string> _getLocalUrl;

        /// <summary>打开或聚焦原生面板的回调。</summary>
        private readonly Action _openWindow;

        /// <summary>10.3.0 原生窗口中的服务控制区，缺失时退回控件观察。</summary>
        private readonly FieldInfo _connectionSection;

        /// <summary>只读观察 10.3.0 原生服务按钮是否仍在执行。</summary>
        private readonly FieldInfo _nativeServerBusy;

        /// <summary>读取 10.3.0 快照仍为 pending 时的真实注册 ID。</summary>
        private readonly FieldInfo _registeredId;

        /// <summary>传给插件传输管理器的 HTTP 枚举值。</summary>
        private readonly object _httpMode;

        /// <summary>通过 Unity 查找现有 MCP 面板时使用的类型。</summary>
        internal Type WindowType { get; }

        /// <summary>绑定可选包的公共 API，内部字段缺失时仅降级对应的兼容读操作。</summary>
        private McpForUnityApi(Assembly assembly)
        {
            var services = assembly.GetType("MCPForUnity.Editor.Services.MCPServiceLocator", true);
            _server = Require(services.GetProperty("Server"), "Server");
            _bridge = Require(services.GetProperty("Bridge"), "Bridge");
            _manager = Require(services.GetProperty("TransportManager"), "TransportManager");

            _serverMethods = new Dictionary<string, MethodInfo>(StringComparer.Ordinal);
            foreach (var name in new[] { "CanStartLocalServer", "IsLocalHttpServerRunning", "IsLocalHttpServerReachable",
                         "IsManagedServerLaunchProcessAlive", "TryGetLocalHttpServerCommand", "StartLocalHttpServer" })
            {
                _serverMethods.Add(name, Require(_server.PropertyType.GetMethod(name), name));
            }

            _hasLaunchHandle = Require(_server.PropertyType.GetProperty("HasManagedServerLaunchHandle"), "HasManagedServerLaunchHandle");
            _bridgeRunning = Require(_bridge.PropertyType.GetProperty("IsRunning"), "IsRunning");
            _startBridge = Require(_bridge.PropertyType.GetMethod("StartAsync"), "StartAsync");
            _verifyBridge = Require(_bridge.PropertyType.GetMethod("VerifyAsync"), "VerifyAsync");
            _getState = Require(_manager.PropertyType.GetMethod("GetState"), "GetState");
            _getClient = Require(_manager.PropertyType.GetMethod("GetClient"), "GetClient");
            _httpMode = Enum.Parse(_getClient.GetParameters()[0].ParameterType, "Http");

            _stateConnected = Require(_getState.ReturnType.GetProperty("IsConnected"), "TransportState.IsConnected");
            _stateSessionId = Require(_getState.ReturnType.GetProperty("SessionId"), "SessionId");
            _clientConnected = Require(_getClient.ReturnType.GetProperty("IsConnected"), "IMcpTransportClient.IsConnected");
            _clientState = Require(_getClient.ReturnType.GetProperty("State"), "State");

            var config = assembly.GetType("MCPForUnity.Editor.Helpers.HttpEndpointUtility", true);
            _getTransport = Require(config.GetMethod("GetCurrentServerTransport"), "GetCurrentServerTransport");
            _getLocalUrl = (Func<string>)Require(config.GetMethod("GetLocalBaseUrl"), "GetLocalBaseUrl")
                .CreateDelegate(typeof(Func<string>));
            var menu = assembly.GetType("MCPForUnity.Editor.MenuItems.MCPForUnityMenu", true);
            _openWindow = (Action)Require(menu.GetMethod("ToggleMCPWindow"), "ToggleMCPWindow").CreateDelegate(typeof(Action));
            WindowType = assembly.GetType("MCPForUnity.Editor.Windows.MCPForUnityEditorWindow", true);

            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            _connectionSection = WindowType.GetField("connectionSection", privateInstance);
            _nativeServerBusy = _connectionSection?.FieldType.GetField("httpServerToggleInProgress", privateInstance);
            _registeredId = assembly.GetType("MCPForUnity.Editor.Services.Transport.Transports.WebSocketTransportClient")
                ?.GetField("_sessionId", privateInstance);
        }

        /// <summary>已加载包才尝试绑定，非兼容版本可走原生菜单。</summary>
        internal static McpForUnityApi TryCreate()
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "MCPForUnity.Editor")
                {
                    continue;
                }

                try
                {
                    return new McpForUnityApi(assembly);
                }
                catch (Exception exception) when (exception is TypeLoadException || exception is MissingMemberException
                    || exception is AmbiguousMatchException || exception is ArgumentException)
                {
                    return null;
                }
            }

            return null;
        }

        /// <summary>返回 Unity 当前配置的传输方式。</summary>
        internal Transport CurrentTransport => Enum.TryParse(_getTransport.Invoke(null, null)?.ToString(), out Transport kind)
            ? kind : Transport.Unknown;

        /// <summary>读取已配置的本机 HTTP 地址。</summary>
        internal string LocalUrl => _getLocalUrl();

        /// <summary>读取 stdio 桥接监听是否就绪。</summary>
        internal bool IsStdioRunning => (bool)_bridgeRunning.GetValue(_bridge.GetValue(null));

        /// <summary>读出插件是否仍持有本域启动的服务句柄。</summary>
        internal bool HasManagedLaunchHandle => (bool)_hasLaunchHandle.GetValue(_server.GetValue(null));

        /// <summary>复用原生 MCP 面板的开窗逻辑。</summary>
        internal void OpenWindow() => _openWindow();

        /// <summary>应用插件本身的本地启动配置检查。</summary>
        internal bool CanStartServer() => CallServer("CanStartLocalServer");

        /// <summary>确认插件能用当前配置构建服务命令，不输出命令参数。</summary>
        internal bool HasStartCommand() => CallServer("TryGetLocalHttpServerCommand", new object[2]);

        /// <summary>请求插件按现有配置后台启动服务。</summary>
        internal bool StartServer() => CallServer("StartLocalHttpServer", new object[] { true });

        /// <summary>检查本地 HTTP 端点能否接受 TCP 连接。</summary>
        internal bool IsServerReachable() => CallServer("IsLocalHttpServerReachable");

        /// <summary>使用插件的进程与端口检查确认服务状态。</summary>
        internal bool IsServerRunning() => CallServer("IsLocalHttpServerRunning");

        /// <summary>读取当前托管启动进程是否仍在运行。</summary>
        internal bool IsManagedLaunchAlive() => CallServer("IsManagedServerLaunchProcessAlive");

        /// <summary>使用插件桥接的在途合并机制建立连接。</summary>
        internal Task<bool> ConnectAsync() => (Task<bool>)_startBridge.Invoke(_bridge.GetValue(null), null);

        /// <summary>让插件将实际客户端状态同步至传输快照。</summary>
        internal Task VerifyAsync() => (Task)_verifyBridge.Invoke(_bridge.GetValue(null), null);

        /// <summary>读取 HTTP 会话，并兼容 10.3.0 把已注册快照覆盖为 pending 的情况。</summary>
        internal Session GetHttpSession(bool live = false)
        {
            var manager = _manager.GetValue(null);
            var mode = new[] { _httpMode };
            var client = _getClient.Invoke(manager, mode);
            var liveConnected = client != null && (bool)_clientConnected.GetValue(client);
            var state = live ? (liveConnected ? _clientState.GetValue(client) : null) : _getState.Invoke(manager, mode);
            if (state == null || !(bool)_stateConnected.GetValue(state))
            {
                return Session.Disconnected;
            }

            var id = _stateSessionId.GetValue(state) as string;
            if (!string.IsNullOrEmpty(id) && id != "pending")
            {
                return Session.Registered;
            }

            return id == "pending" && liveConnected && _registeredId?.DeclaringType?.IsInstanceOfType(client) == true
                && _registeredId.GetValue(client) is string confirmedId && !string.IsNullOrEmpty(confirmedId)
                ? Session.Registered : Session.Registering;
        }

        /// <summary>只读检查原生面板的启动任务，字段变化时退回到 UI 控件观察。</summary>
        internal bool? IsNativeServerBusy(EditorWindow window)
        {
            var section = _connectionSection?.GetValue(window);
            return section == null ? null : _nativeServerBusy?.GetValue(section) as bool?;
        }

        /// <summary>调用已绑定的服务接口，不缓存可被包替换的服务实例。</summary>
        private bool CallServer(string method, object[] arguments = null)
        {
            return (bool)_serverMethods[method].Invoke(_server.GetValue(null), arguments);
        }

        /// <summary>连接适配所需成员缺失时统一回退到插件原生入口。</summary>
        private static T Require<T>(T member, string name) where T : MemberInfo
        {
            return member ?? throw new MissingMemberException(name);
        }
    }
}
