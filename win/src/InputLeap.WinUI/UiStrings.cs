namespace InputLeap.WinUI;

internal static class UiStrings
{
    public static string Get(string language, string key) => language == "zh-Hans" ? key switch
    {
        "File" => "文件", "Server" => "服务端", "Help" => "帮助", "Start" => "启动", "Stop" => "停止", "Reload" => "重新加载", "Exit" => "退出", "Send File..." => "发送文件...", "Save configuration" => "保存配置", "Server configuration" => "服务端配置", "About InputLeap" => "关于 InputLeap",
        "Share this computer's keyboard and pointer with other devices." => "与其他设备共享此计算机的键盘和指针。", "Role" => "角色", "Server — share this computer's input" => "服务端 — 共享此计算机的输入", "Client — receive input from another computer" => "客户端 — 接收其他计算机的输入",
        "Server host" => "服务端主机", "Server (share this computer's mouse and keyboard)" => "服务端（共享此计算机的鼠标和键盘）", "Client (use another computer's mouse and keyboard)" => "客户端（使用另一台计算机的鼠标和键盘）", "Screen name:" => "屏幕名称：", "Server IP:" => "服务端 IP：", "Configure Server..." => "配置服务端...", "Auto config" => "自动配置", "Port" => "端口", "Share clipboard" => "共享剪贴板", "Enable file transfer" => "启用文件传输", "Use TLS" => "使用 TLS", "File transfer folder" => "文件传输文件夹", "Language" => "语言", "This computer screen name" => "此计算机屏幕名称", "Left screen" => "左侧屏幕", "Right screen" => "右侧屏幕", "Top screen" => "上方屏幕", "Bottom screen" => "下方屏幕",
        "Move to a configured desktop edge to switch. Scroll Lock returns input to this computer." => "移动到已配置的桌面边缘即可切换；Scroll Lock 会将输入返回此计算机。", "Disconnected" => "已断开", "Connecting" => "正在连接", "Handshaking" => "正在协商", "Ready" => "已就绪", "Failed" => "失败",
        "Listening for InputLeap clients on port {0}." => "正在端口 {0} 监听 InputLeap 客户端。", "Connecting to the InputLeap server." => "正在连接 InputLeap 服务端。", "Negotiating InputLeap control channel." => "正在协商 InputLeap 控制通道。", "InputLeap control channel is ready." => "InputLeap 控制通道已就绪。", "InputLeap could not start or connect." => "InputLeap 无法启动或连接。", "InputLeap is not running." => "InputLeap 未运行。", "Native Windows InputLeap peer" => "原生 Windows InputLeap 节点", "Close" => "关闭",
        _ => key
    } : key;
}
