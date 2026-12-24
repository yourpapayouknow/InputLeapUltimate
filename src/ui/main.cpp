#include "iwmeiui.h"

#include "controls.h"
#include "icons.h"
#include "ui_context.h"
#include "render_thread.h"
#include "theme.h"
#include "ui_window.h"

#include <windows.h>
#include <commdlg.h>
#include <dwmapi.h>
#include <objbase.h>
#include <shellapi.h>
#include <shlobj.h>
#include <cstdlib>
#include <cstring>
#include <cwchar>
#include <cwctype>
#include <iterator>
#include <atomic>
#include <mutex>
#include <string>
#include <thread>
#include <vector>
#include <chrono>

namespace {

using namespace iwmeiui;

// 紧凑密度：标题栏 36、控件 24–28、正文 12.5px，卡片与留白按 4px 节奏。
constexpr float kTitleH = 36.0f;
constexpr float kTitleBtnH = 24.0f;
constexpr float kButtonH = 26.0f;
constexpr float kInputH = 28.0f;
constexpr float kCheckH = 24.0f;
constexpr float kCardPad = 8.0f;
constexpr float kCardGap = 4.0f;
constexpr float kRadius = 4.0f;
constexpr float kFieldRadius = 6.0f;
constexpr float kCardRadius = 8.0f;
constexpr float kBodyFont = 12.5f;
constexpr float kLabelFont = 12.0f;
constexpr float kFieldLabelW = 84.0f;
constexpr float kSettingsLabelW = 84.0f;

D2D1_COLOR_F d2d(UiColor color, float opacity = 1.0f) {
    return {color.r, color.g, color.b, color.a * opacity};
}

UiColor fade(UiColor color, float opacity) {
    return {color.r, color.g, color.b, color.a * opacity};
}

void surf(UiWidget handle, UiColor fill, float radius, UiColor border = {}, UiColor lip = {}) {
    ui::Widget& widget = *ui::GetContext().handles.LookupRaw(handle);
    widget.bgColor = d2d(fill);
    widget.css.borderRadius = radius;
    widget.css.hasBorderColor = border.a > 0.0f;
    widget.css.borderColor = d2d(border);
    widget.boxShadow = {0.0f, 1.0f, 0.0f, 0.0f, d2d(lip), lip.a > 0.0f};
}

// 玻璃表面。透明度与阴影分层对齐 Mirrorage（gui/src/uiext.cpp crdgls/surf）：
// 抬升卡片 0.62 / 普通 0.52、外阴影黑 0.30:0.22、内高光 rim 1.5px。
void glassSurf(UiWidget handle, UiColor fill, float radius, UiColor border, bool elevated) {
    ui::Widget& widget = *ui::GetContext().handles.LookupRaw(handle);
    widget.bgColor = d2d(fill);
    widget.css.borderRadius = radius;
    widget.css.hasBorderColor = border.a > 0.0f;
    widget.css.borderColor = d2d(border);
    widget.css.borderWidth = border.a > 0.0f ? 1.0f : 0.0f;
    widget.boxShadows = {
        {0.0f, 6.0f, 14.0f, 0.0f, {0.0f, 0.0f, 0.0f, elevated ? 0.30f : 0.22f}, false},
        {0.0f, 1.5f, 0.0f, 0.0f, d2d(palette::colors().rim, 0.30f), true},
    };
}

void applyAcrylic(HWND hwnd, bool enabled) {
    if (!hwnd) return;
    const BOOL dark = enabled ? TRUE : FALSE;
    DwmSetWindowAttribute(hwnd, 20, &dark, sizeof(dark));
    const DWORD caption = enabled ? 0xFFFFFFFEu : 0xFFFFFFFFu;
    DwmSetWindowAttribute(hwnd, 35, &caption, sizeof(caption));
    const COLORREF border = enabled ? RGB(0x3B, 0x33, 0x2E) : 0xFFFFFFFFu;
    DwmSetWindowAttribute(hwnd, 34, &border, sizeof(border));
    const int backdrop = enabled ? 3 : 1;
    DwmSetWindowAttribute(hwnd, 38, &backdrop, sizeof(backdrop));
    const MARGINS margins = enabled ? MARGINS{-1, -1, -1, -1} : MARGINS{0, 0, 1, 0};
    DwmExtendFrameIntoClientArea(hwnd, &margins);
}

void useLayeredComposition(UiWindow window) {
    ::theme::Current().windowBorder = {0.0f, 0.0f, 0.0f, 0.0f};
    ::theme::Current().titleBarBg = {0.0f, 0.0f, 0.0f, 0.0f};
    auto* native = ui::GetContext().GetWindow(window);
    if (!native || !native->Handle()) return;
    ui::RenderThread::Instance().RegisterWindow(
        ui::RenderWindowId{window, 1}, native->Handle(), ui::RenderSurfaceKind::LayeredComposition);
}


std::string narrow(const wchar_t* value) {
    if (!value) return {};
    const int size = WideCharToMultiByte(CP_UTF8, 0, value, -1, nullptr, 0, nullptr, nullptr);
    if (size <= 1) return {};
    std::string output(static_cast<size_t>(size - 1), '\0');
    WideCharToMultiByte(CP_UTF8, 0, value, -1, output.data(), size, nullptr, nullptr);
    return output;
}

std::wstring widen(const std::string& value) {
    if (value.empty()) return {};
    const int size = MultiByteToWideChar(CP_UTF8, 0, value.data(), static_cast<int>(value.size()), nullptr, 0);
    std::wstring output(static_cast<size_t>(size), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, value.data(), static_cast<int>(value.size()), output.data(), size);
    return output;
}

std::string json_escape(const std::string& value) {
    std::string output;
    output.reserve(value.size() + 8);
    for (const char ch : value) {
        switch (ch) {
            case '\\': output += "\\\\"; break;
            case '"': output += "\\\""; break;
            case '\n': output += "\\n"; break;
            case '\r': output += "\\r"; break;
            case '\t': output += "\\t"; break;
            default: output += ch; break;
        }
    }
    return output;
}

std::string agent_request(const std::string& request) {
    HANDLE pipe = INVALID_HANDLE_VALUE;
    for (int attempt = 0; attempt < 2; ++attempt) {
        pipe = CreateFileW(L"\\\\.\\pipe\\InputLeapAgent", GENERIC_READ | GENERIC_WRITE, 0, nullptr,
                           OPEN_EXISTING, 0, nullptr);
        if (pipe != INVALID_HANDLE_VALUE) break;
        Sleep(10);
    }
    if (pipe == INVALID_HANDLE_VALUE) return {};
    DWORD mode = PIPE_READMODE_BYTE;
    SetNamedPipeHandleState(pipe, &mode, nullptr, nullptr);
    const std::string payload = request + "\n";
    DWORD written = 0;
    const bool wrote = WriteFile(pipe, payload.data(), static_cast<DWORD>(payload.size()), &written, nullptr) != 0;
    std::string response;
    if (wrote) {
        char buffer[4096];
        DWORD read = 0;
        while (ReadFile(pipe, buffer, sizeof(buffer), &read, nullptr) && read > 0) {
            response.append(buffer, read);
            if (response.find('\n') != std::string::npos) break;
        }
    }
    CloseHandle(pipe);
    return response;
}

std::string extract_string(const std::string& json, const std::string& key) {
    const std::string marker = "\"" + key + "\":\"";
    const size_t start = json.find(marker);
    if (start == std::string::npos) return {};
    size_t index = start + marker.size();
    std::string output;
    while (index < json.size()) {
        const char ch = json[index++];
        if (ch == '"') break;
        if (ch == '\\' && index < json.size()) {
            const char escaped = json[index++];
            switch (escaped) {
                case 'n': output += '\n'; break;
                case 'r': output += '\r'; break;
                case 't': output += '\t'; break;
                default: output += escaped; break;
            }
            continue;
        }
        output += ch;
    }
    return output;
}

std::string status_value(const std::string& text, const std::string& key) {
    const std::string marker = key + "=";
    size_t start = 0;
    while (start < text.size()) {
        const size_t end = text.find(';', start);
        const std::string part = text.substr(start, end == std::string::npos ? std::string::npos : end - start);
        if (part.rfind(marker, 0) == 0) return part.substr(marker.size());
        if (end == std::string::npos) break;
        start = end + 1;
    }
    return {};
}

std::string json_value(const std::string& json, const std::string& key) {
    const std::string marker = "\"" + key + "\":";
    const size_t start = json.find(marker);
    if (start == std::string::npos) return {};
    size_t index = start + marker.size();
    if (index < json.size() && json[index] == '"') return extract_string(json, key);
    const size_t end = json.find_first_of(",}", index);
    return json.substr(index, end == std::string::npos ? std::string::npos : end - index);
}

bool json_bool(const std::string& json, const std::string& key) {
    return json_value(json, key) == "true";
}

std::string read_settings_file() {
    wchar_t base[MAX_PATH]{};
    const DWORD length = GetEnvironmentVariableW(L"LOCALAPPDATA", base, static_cast<DWORD>(std::size(base)));
    if (!length) return {};
    std::wstring path(base, length);
    path += L"\\InputLeap\\settings.json";
    HANDLE file = CreateFileW(path.c_str(), GENERIC_READ,
                              FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                              nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return {};
    std::string data;
    char buffer[4096];
    DWORD read = 0;
    while (ReadFile(file, buffer, sizeof(buffer), &read, nullptr) && read > 0) {
        data.append(buffer, read);
    }
    CloseHandle(file);
    return data;
}

// ---------------- i18n ----------------

enum class Lang { Zh, En };

Lang g_lang = Lang::Zh;

struct TrEntry {
    const char* key;
    const wchar_t* zh;
    const wchar_t* en;
};

const TrEntry kTr[] = {
    {"menu.log", L"显示日志", L"Show Log"},
    {"menu.settings", L"修改设置...", L"Change Settings..."},
    {"menu.hide", L"隐藏", L"Hide"},
    {"menu.quit", L"退出", L"Quit"},
    {"btn.help", L"帮助", L"Help"},
    {"main.server", L"服务端（共享这台电脑的鼠标和键盘）", L"Server (share this computer's mouse and keyboard):"},
    {"main.client", L"客户端（使用另一台电脑的鼠标和键盘）", L"Client (use another computer's mouse and keyboard):"},
    {"main.configure", L"配置服务端...", L"Configure Server..."},
    {"field.screen", L"屏幕名称:", L"Screen name:"},
    {"field.serverIp", L"服务器 IP:", L"Server IP:"},
    {"fp.label", L"SSL 证书指纹:", L"SSL Fingerprint:"},
    {"fp.unavailable", L"Unavailable", L"Unavailable"},
    {"status.disconnected", L"未连接", L"Disconnected"},
    {"status.ready", L"已就绪", L"Ready"},
    {"status.stopped", L"已停止", L"Stopped"},
    {"status.failed", L"异常", L"Failed"},
    {"status.applying", L"应用中", L"Applying"},
    {"msg.agentDown", L"InputLeap Agent 未运行。", L"InputLeap Agent is not running."},
    {"msg.stopped", L"InputLeap 已停止。", L"InputLeap is not running."},
    {"msg.serverReady", L"服务端控制通道已就绪。", L"Server control channel is ready."},
    {"msg.clientReady", L"客户端控制通道已就绪。", L"Client control channel is ready."},
    {"msg.connecting", L"正在连接控制通道。", L"Connecting to the control channel."},
    {"msg.applying", L"正在应用设置并重连。", L"Applying settings and reconnecting."},
    {"msg.settingsSaved", L"设置已保存，正在重连。", L"Settings saved, reconnecting."},
    {"msg.serverSaved", L"服务器配置已保存，正在重连。", L"Server configuration saved, reconnecting."},
    {"msg.agentUnreachable", L"无法连接 InputLeap Agent。", L"Could not reach the InputLeap Agent."},
    {"btn.reload", L"重新加载", L"Reload"},
    {"btn.stop", L"停止", L"Stop"},
    {"btn.start", L"开始", L"Start"},
    {"btn.ok", L"确定", L"OK"},
    {"btn.cancel", L"取消", L"Cancel"},
    {"btn.browse", L"浏览...", L"Browse..."},
    {"btn.close", L"关闭", L"Close"},
    {"view.general", L"通用", L"General"},
    {"view.network", L"网络", L"Networking"},
    {"view.transfer", L"文件传输", L"File Transfer"},
    {"view.logging", L"日志", L"Logging"},
    {"set.language", L"语言:", L"Language:"},
    {"set.port", L"端口:", L"Port:"},
    {"set.address", L"网络地址:", L"Address:"},
    {"set.folder", L"接收文件夹:", L"Received files:"},
    {"set.level", L"日志级别:", L"Logging level:"},
    {"check.minTray", L"最小化到系统托盘", L"Minimize to System Tray"},
    {"check.hideStart", L"启动时隐藏", L"Hide on startup"},
    {"check.autostart", L"开机自动启动 InputLeap (无需登录)", L"Start with Windows (no sign-in)"},
    {"check.uac", L"在 UAC 安全桌面下保持连接", L"Keep connection on UAC desktop"},
    {"btn.updateService", L"更新服务", L"Update service"},
    {"check.tray", L"启动时显示托盘图标", L"Show Tray Icon upon App Start"},
    {"check.tls", L"启用 SSL/TLS", L"Enable SSL"},
    {"check.cert", L"要求客户端证书", L"Require client certificate"},
    {"check.transfer", L"启用文件传输", L"Enable file transfers"},
    {"check.logToFile", L"记录到文件:", L"Log to file:"},
    {"server.title", L"屏幕和链接", L"Screens and links"},
    {"server.hint", L"拖动屏幕调整布局，拖到垃圾桶删除，双击重命名。",
                    L"Drag screens to rearrange, drop on the trash to delete, double-click to rename."},
    {"srv.trash", L"垃圾桶", L"Trash"},
    {"srv.trashTip", L"把屏幕拖到这里即可删除", L"Drag a screen here to remove it"},
    {"srv.newScreen", L"新屏幕", L"New Screen"},
    {"srv.editScreen", L"编辑屏幕", L"Edit Screen"},
    {"srv.newScreenTip", L"把这个图标拖到网格中添加新屏幕", L"Drag this onto the grid to add a new screen"},
    {"tab.hotkeys", L"热键", L"Hotkeys"},
    {"tab.advanced", L"高级服务器设置", L"Advanced server settings"},
    {"list.actions", L"动作", L"Actions"},
    {"set.language.system", L"跟随系统", L"System Default"},
    {"adv.switchTitle", L"切换", L"Switch"},
    {"adv.optionsTitle", L"选项", L"Options"},
    {"adv.switchHelp", L"以鼠标指针快速连续撞击屏幕边缘两次来进行屏幕切换。",
                       L"Bump against the screen edge with the mouse pointer twice in quick succession."},
    {"btn.new", L"新建", L"New"},
    {"btn.edit", L"编辑", L"Edit"},
    {"btn.remove", L"移除", L"Remove"},
    {"hk.empty", L"（未设置）", L"(not set)"},
    {"hk.keyHint", L"输入组合键，例如 Ctrl+Alt+F1", L"Enter a key chord such as Ctrl+Alt+F1"},
    {"hk.actionHint", L"输入动作，例如 switchToScreen:mac", L"Enter an action such as switchToScreen:mac"},
    {"hk.hint", L"支持动作：switchToScreen:<屏幕名>、switchInDirection:left|right|up|down、lockCursorToScreen:toggle|on|off",
                L"Actions: switchToScreen:<name>, switchInDirection:left|right|up|down, lockCursorToScreen:toggle|on|off"},
    {"adv.switchWait", L"等待后切换", L"Switch after waiting"},
    {"adv.switchDouble", L"双击切换间隔", L"Switch on double tap within"},
    {"adv.checkClients", L"定期检测客户端，间隔", L"Check clients every"},
    {"adv.relative", L"使用相对鼠标移动", L"Use relative mouse moves"},
    {"adv.screensaver", L"同步屏幕保护程序", L"Synchronize screen savers"},
    {"adv.foreground", L"不抢占前台窗口（Windows 服务端）", L"Don't take foreground window on Windows servers"},
    {"adv.autoConfig", L"忽略自动配置客户端", L"Ignore auto config clients"},
    {"adv.dragDrop", L"启用拖放文件传输", L"Enable drag and drop file transfers"},
    {"adv.clipboard", L"启用剪贴板共享", L"Enable clipboard sharing"},
    {"adv.clipboardSize", L"最大剪贴板共享大小", L"Max Clipboard sharing size"},
    {"adv.deadCorners", L"死角 (屏蔽区)", L"Dead corners"},
    {"adv.deadTL", L"左上角", L"Top-left"},
    {"adv.deadTR", L"右上角", L"Top-right"},
    {"adv.deadBL", L"左下角", L"Bottom-left"},
    {"adv.deadBR", L"右下角", L"Bottom-right"},
    {"adv.cornerSize", L"角落范围大小:", L"Corner Size:"},
    {"unit.ms", L"毫秒", L"ms"},
    {"msg.nameRequired", L"屏幕名称不能为空。", L"Screen name cannot be empty."},
    {"msg.portInvalid", L"端口必须是 1–65535 之间的数字。", L"Port must be a number between 1 and 65535."},
    {"msg.numberInvalid", L"请输入有效的数值或地址。", L"Enter a valid number or address."},
    {"msg.transferNeedsTls", L"文件传输需要启用 SSL/TLS。", L"File transfer requires SSL/TLS."},
    {"msg.autostartFailed", L"无法写入开机启动项（缺少 InputLeapUI.exe 或注册表不可写）。",
                            L"Could not update the startup entry (InputLeapUI.exe missing or registry not writable)."},
    {"msg.gridLocalMissing", L"网格中必须包含本机屏幕：",
                             L"The grid must contain this computer's screen: "},
    {"msg.uacFailed", L"无法更改安全桌面服务（可能取消了管理员授权）。",
                      L"Could not change the secure desktop service (authorization may have been cancelled)."},
    {"msg.screenNameInvalid", L"屏幕名不能包含 : \\ 换行等字符，且不能重名。",
                              L"Screen names cannot contain : \\ newlines and must be unique."},
    {"about.title", L"关于 InputLeap", L"About InputLeap"},
    {"about.text", L"原生 Windows InputLeap 节点", L"Native Windows InputLeap peer"},
    {"log.title", L"显示日志", L"Show Log"},
    {"log.missing", L"未找到 InputLeap 日志文件。", L"The InputLeap log file was not found."},
};

const wchar_t* tr(const char* key) {
    for (const auto& entry : kTr) {
        if (std::strcmp(entry.key, key) == 0) return g_lang == Lang::Zh ? entry.zh : entry.en;
    }
    return L"";
}

enum class TextKind { Label, Button, Check };

struct LangEntry {
    UiWidget widget;
    const char* key;
    TextKind kind;
};

std::vector<LangEntry> g_texts;

void register_text(UiWidget widget, const char* key, TextKind kind) {
    g_texts.push_back({widget, key, kind});
}

void set_widget_text(UiWidget widget, TextKind kind, const wchar_t* text) {
    switch (kind) {
        case TextKind::Label: ui_label_set_text(widget, text); break;
        case TextKind::Button:
            static_cast<ui::ButtonWidget*>(ui::GetContext().handles.LookupRaw(widget))->SetText(text);
            break;
        case TextKind::Check:
            static_cast<ui::CheckBoxWidget*>(ui::GetContext().handles.LookupRaw(widget))->SetText(text);
            break;
    }
}

// ---------------- agent state ----------------

struct AppState;

struct AgentUiState {
    std::mutex mutex;
    std::string status;
    std::string grid;
    std::string settings;
    std::atomic<bool> ready{false};
    std::atomic<bool> settings_fetched{false};
};

AgentUiState g_agent_state;
std::atomic<bool> g_applying{false};
std::atomic<bool> g_migrate_autostart{false};
std::atomic<bool> g_grid_fetched{false};
bool g_grid_applied = false;
bool g_loaded_settings = false;
AppState* g_app = nullptr;

void start_agent_poll() {
    std::thread([] {
        while (true) {
            const std::string response = agent_request("{\"id\":1,\"command\":\"text_status\"}");
            const std::string text = extract_string(response, "text");
            std::string grid;
            std::string settings;
            if (!g_grid_fetched.load() && !text.empty()) {
                const std::string grid_response = agent_request("{\"id\":2,\"command\":\"text_grid\"}");
                grid = extract_string(grid_response, "text");
                if (!grid.empty()) g_grid_fetched.store(true);
            }
            if (!g_agent_state.settings_fetched.load() && !text.empty()) {
                const std::string settings_response = agent_request("{\"id\":3,\"command\":\"get_settings\"}");
                if (settings_response.find("\"ok\":true") != std::string::npos) {
                    settings = settings_response;
                    g_agent_state.settings_fetched.store(true);
                }
            }
            {
                std::lock_guard<std::mutex> lock(g_agent_state.mutex);
                g_agent_state.status = text;
                if (!grid.empty()) g_agent_state.grid = grid;
                if (!settings.empty()) g_agent_state.settings = settings;
                g_agent_state.ready.store(!text.empty());
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(800));
        }
    }).detach();
}

enum class View { Main, Settings, ServerConfig };
enum class StatusTone { Muted, Good, Warn };

struct HotkeyRowData {
    std::string id;
    std::wstring key;
    std::vector<std::wstring> actions;
};

struct AppState {
    UiWindow window = 0;
    HWND hwnd = nullptr;
    View view = View::Main;
    bool forceExit = false;
    bool minimizeToTray = false;
    ULONGLONG agentDownSince = 0;
    bool agentSeen = false;
    bool settingsLoaded = false;
    int serverTab = 0;

    UiWidget mainView = 0;
    UiWidget settingsView = 0;
    UiWidget serverView = 0;
    UiWidget titleFiller = 0;
    UiWidget serverCheck = 0;
    UiWidget clientCheck = 0;
    UiWidget configureButton = 0;
    UiWidget screenNameValue = 0;
    std::wstring currentName;
    UiWidget serverHostInput = 0;
    UiWidget ipLabel = 0;
    UiWidget fingerprintLabel = 0;
    UiWidget statusDot = 0;
    UiWidget statusTag = 0;
    UiWidget statusMessage = 0;
    UiWidget reloadButton = 0;
    UiWidget toggleButton = 0;
    bool agentEnabled = true;
    std::wstring toggleShown;
    UiWidget serverStatus = 0;

    UiWidget settingsLanguage = 0;
    UiWidget settingsName = 0;
    UiWidget settingsPort = 0;
    UiWidget settingsAddress = 0;
    UiWidget settingsFolder = 0;
    UiWidget settingsLogFile = 0;
    UiWidget settingsLogLevel = 0;
    UiWidget settingsMinTray = 0;
    UiWidget settingsHide = 0;
    UiWidget settingsAutostart = 0;
    UiWidget settingsUac = 0;
    UiWidget settingsTrayVisible = 0;
    UiWidget settingsTls = 0;
    UiWidget settingsRequireCert = 0;
    UiWidget settingsTransfer = 0;
    UiWidget settingsLogToFile = 0;
    UiWidget settingsStatus = 0;
    UiWidget settingsBrowseLog = 0;

    UiWidget serverTabLabels[3] = {};
    UiWidget serverPages[3] = {};
    UiWidget hotkeyListHost = 0;
    UiWidget actionListHost = 0;
    UiWidget hotkeyNewBtn = 0;
    UiWidget hotkeyEditBtn = 0;
    UiWidget hotkeyRemoveBtn = 0;
    UiWidget actionNewBtn = 0;
    UiWidget actionEditBtn = 0;
    UiWidget actionRemoveBtn = 0;
    UiWidget editorRow = 0;
    UiWidget editorLabel = 0;
    UiWidget editorInput = 0;
    int hotkeySel = -1;
    int actionSel = -1;
    int editorMode = 0;
    bool editorIsNew = false;
    int hotkeySeq = 0;
    bool listDirty = false;
    UiWidget advSwitchWait = 0;
    UiWidget advSwitchWaitMs = 0;
    UiWidget advSwitchDouble = 0;
    UiWidget advSwitchDoubleMs = 0;
    UiWidget advCheckClients = 0;
    UiWidget advCheckClientsMs = 0;
    UiWidget advRelative = 0;
    UiWidget advScreensaver = 0;
    UiWidget advForeground = 0;
    UiWidget advAutoConfig = 0;
    UiWidget advDragDrop = 0;
    UiWidget advClipboard = 0;
    UiWidget advClipboardSize = 0;
    UiWidget advDeadTL = 0;
    UiWidget advDeadTR = 0;
    UiWidget advDeadBL = 0;
    UiWidget advDeadBR = 0;
    UiWidget advDeadSize = 0;

    std::wstring serverGrid[3][5];
    UiWidget gridCells[3][5] = {};
    UiWidget gridLabels[3][5] = {};
    UiWidget gridEditorRow = 0;
    UiWidget gridEditorLabel = 0;
    UiWidget gridEditorInput = 0;
    int gridEditorCell = -1;
    ULONGLONG gridClickTick = 0;
    int gridClickCell = -1;
    std::vector<HotkeyRowData> hotkeys;
    std::vector<UiWidget> hotkeyRowWidgets;
    std::vector<UiWidget> actionRowWidgets;
    std::string ipShown;
    std::string fingerprintShown;
};


UiWidget labelRaw(UiWidget parent, const wchar_t* text, float size, bool bold = false) {
    const UiWidget widget = ui_label(text);
    ui_label_set_font_size(widget, size);
    ui_label_set_bold(widget, bold ? 1 : 0);
    ui_widget_add_child(parent, widget);
    return widget;
}

UiWidget label(UiWidget parent, const char* key, float size, bool bold = false) {
    const UiWidget widget = labelRaw(parent, tr(key), size, bold);
    register_text(widget, key, TextKind::Label);
    return widget;
}

// 水平行统一垂直居中，避免定高控件在行内顶对齐。
UiWidget row(UiWidget parent, float gap) {
    const UiWidget widget = ui_hbox();
    ui_widget_set_gap(widget, gap);
    static_cast<ui::HBoxWidget*>(ui::GetContext().handles.LookupRaw(widget))
        ->crossAlign_ = ui::LayoutAlign::Center;
    ui_widget_add_child(parent, widget);
    return widget;
}

UiWidget card(UiWidget parent) {
    const UiWidget widget = ui_vbox();
    const auto& colors = palette::colors();
    glassSurf(widget, fade(colors.card, 0.62f), kCardRadius, fade(colors.rim, 0.30f), true);
    ui_widget_set_padding_uniform(widget, kCardPad);
    ui_widget_set_gap(widget, kCardGap);
    ui_widget_add_child(parent, widget);
    return widget;
}

UiWidget settingsCard(UiWidget parent, const char* titleKey) {
    const UiWidget group = ui_vbox();
    ui_widget_set_gap(group, 2);
    ui_widget_add_child(parent, group);
    label(group, titleKey, 13, true);
    const UiWidget body = ui_vbox();
    const auto& colors = palette::colors();
    glassSurf(body, fade(colors.card, 0.62f), kCardRadius, fade(colors.rim, 0.30f), true);
    ui_widget_set_padding_uniform(body, kCardPad);
    ui_widget_set_gap(body, kCardGap);
    ui_widget_add_child(group, body);
    return body;
}

UiWidget button(UiWidget parent, const char* key, float width = 0) {
    const UiWidget widget = ui_button(tr(key));
    const auto& colors = palette::colors();
    surf(widget, fade(colors.card, 0.86f), kRadius, colors.line, fade(colors.rim, 0.45f));
    ui_widget_set_height(widget, kButtonH);
    if (width > 0) ui_widget_set_width(widget, width);
    ui_button_set_font_size(widget, kBodyFont);
    ui_button_set_text_color(widget, colors.text);
    ui_widget_add_child(parent, widget);
    register_text(widget, key, TextKind::Button);
    return widget;
}

UiWidget primaryButton(UiWidget parent, const char* key, float width) {
    const UiWidget widget = ui_button(tr(key));
    const auto& colors = palette::colors();
    surf(widget, colors.primary, kRadius, colors.edge);
    ui_widget_set_height(widget, kButtonH);
    if (width > 0) ui_widget_set_width(widget, width);
    ui_button_set_font_size(widget, kBodyFont);
    ui_button_set_text_color(widget, palette::night);
    ui_widget_add_child(parent, widget);
    register_text(widget, key, TextKind::Button);
    return widget;
}

UiWidget titleButton(const wchar_t* text, float width) {
    const UiWidget widget = ui_button(text);
    const auto& colors = palette::colors();
    surf(widget, fade(colors.card, 0.55f), kRadius, fade(colors.rim, 0.35f));
    ui_widget_set_height(widget, kTitleBtnH);
    ui_widget_set_width(widget, width);
    ui_button_set_font_size(widget, kBodyFont);
    ui_button_set_text_color(widget, colors.text);
    return widget;
}

UiWidget check(UiWidget parent, const char* key) {
    const UiWidget widget = ui_checkbox(tr(key));
    ui_widget_set_height(widget, kCheckH);
    ui_widget_set_font_size(widget, kBodyFont);
    ui_widget_add_child(parent, widget);
    register_text(widget, key, TextKind::Check);
    return widget;
}

UiWidget input(UiWidget parent, float height = kInputH) {
    const UiWidget widget = ui_text_input(L"");
    const auto& colors = palette::colors();
    surf(widget, fade(colors.field, 0.78f), kFieldRadius, colors.line);
    ui_widget_set_height(widget, height);
    ui_widget_set_font_size(widget, kBodyFont);
    ui_widget_set_expand(widget, 1);
    ui_widget_add_child(parent, widget);
    return widget;
}

UiWidget field(UiWidget parent, const char* labelKey) {
    const UiWidget line = row(parent, 6);
    const UiWidget labelWidget = label(line, labelKey, kLabelFont);
    ui_widget_set_width(labelWidget, kFieldLabelW);
    return input(line);
}

UiWidget settingsRow(UiWidget parent, const char* labelKey, float labelWidth = kSettingsLabelW) {
    const UiWidget line = row(parent, 6);
    const UiWidget labelWidget = label(line, labelKey, kLabelFont);
    ui_widget_set_width(labelWidget, labelWidth);
    return line;
}


void showView(AppState& state, View view) {
    state.view = view;
    ui_widget_set_visible(state.mainView, view == View::Main ? 1 : 0);
    ui_widget_set_visible(state.settingsView, view == View::Settings ? 1 : 0);
    if (state.serverView) ui_widget_set_visible(state.serverView, view == View::ServerConfig ? 1 : 0);
    ui_window_invalidate(state.window);
}

void about(AppState& state) {
    const wchar_t* buttons[] = {tr("btn.close")};
    ui_msgbox(state.window, tr("about.title"), tr("about.text"), buttons, 1, 0, 0, UI_MSGBOX_ICON_INFO);
}

void apply_settings(AppState& state);
void set_settings_status(AppState& state, const wchar_t* text, bool error);

void titleMenu(AppState& state) {
    HMENU menu = CreatePopupMenu();
    AppendMenuW(menu, MF_STRING, 1, tr("menu.log"));
    AppendMenuW(menu, MF_STRING, 2, tr("menu.settings"));
    AppendMenuW(menu, MF_SEPARATOR, 0, nullptr);
    AppendMenuW(menu, MF_STRING, 3, tr("menu.hide"));
    AppendMenuW(menu, MF_STRING, 4, tr("menu.quit"));
    POINT point{};
    GetCursorPos(&point);
    SetForegroundWindow(state.hwnd);
    const int command = TrackPopupMenu(
        menu, TPM_RETURNCMD | TPM_LEFTALIGN | TPM_TOPALIGN,
        point.x, point.y, 0, state.hwnd, nullptr
    );
    DestroyMenu(menu);
    switch (command) {
        case 1: {
            wchar_t base[MAX_PATH]{};
            const DWORD length = GetEnvironmentVariableW(L"LOCALAPPDATA", base, static_cast<DWORD>(std::size(base)));
            const std::wstring folder = length ? std::wstring(base, length) + L"\\InputLeap" : L"C:\\";
            const std::wstring logFile = folder + L"\\agent.log";
            const bool hasLog = GetFileAttributesW(logFile.c_str()) != INVALID_FILE_ATTRIBUTES;
            const wchar_t* target = hasLog ? logFile.c_str() : folder.c_str();
            const auto opened = reinterpret_cast<INT_PTR>(
                ShellExecuteW(state.hwnd, L"open", target, nullptr, nullptr, SW_SHOWNORMAL));
            if (opened <= 32) {
                const wchar_t* buttons[] = {tr("btn.close")};
                ui_msgbox(state.window, tr("log.title"), tr("log.missing"), buttons, 1, 0, 0, UI_MSGBOX_ICON_INFO);
            }
            break;
        }
        case 2: {
            const std::string fresh = read_settings_file();
            if (!fresh.empty()) {
                std::lock_guard<std::mutex> lock(g_agent_state.mutex);
                g_agent_state.settings = fresh;
            }
            state.settingsLoaded = false;
            apply_settings(state);
            set_settings_status(state, L"", false);
            showView(state, View::Settings);
            break;
        }
        case 3: ShowWindow(state.hwnd, SW_MINIMIZE); break;
        case 4:
            state.forceExit = true;
            PostMessageW(state.hwnd, WM_CLOSE, 0, 0);
            break;
        default: break;
    }
}

std::wstring application_directory() {
    wchar_t path[MAX_PATH]{};
    const DWORD length = GetModuleFileNameW(nullptr, path, static_cast<DWORD>(std::size(path)));
    std::wstring result(path, length);
    const size_t slash = result.find_last_of(L"\\/");
    if (slash != std::wstring::npos) result.resize(slash);
    return result;
}

bool agent_reachable() {
    HANDLE pipe = CreateFileW(L"\\\\.\\pipe\\InputLeapAgent", GENERIC_READ | GENERIC_WRITE, 0, nullptr,
                              OPEN_EXISTING, 0, nullptr);
    if (pipe == INVALID_HANDLE_VALUE) return false;
    CloseHandle(pipe);
    return true;
}

/* 拉起常驻代理；代理独立于界面进程存活，界面关闭不结束代理。 */
void ensure_agent_started() {
    if (agent_reachable()) return;
    const std::wstring directory = application_directory();
    const std::wstring agent = directory + L"\\il-agent.exe";
    if (GetFileAttributesW(agent.c_str()) == INVALID_FILE_ATTRIBUTES) return;
    std::wstring command = L"\"" + agent + L"\"";
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION info{};
    if (CreateProcessW(agent.c_str(), command.data(), nullptr, nullptr, FALSE,
                       CREATE_SUSPENDED, nullptr, directory.c_str(), &startup, &info)) {
        ResumeThread(info.hThread);
        CloseHandle(info.hThread);
        CloseHandle(info.hProcess);
    }
}

bool secure_service_installed() {
    SC_HANDLE scm = OpenSCManagerW(nullptr, nullptr, SC_MANAGER_CONNECT);
    if (!scm) return false;
    SC_HANDLE service = OpenServiceW(scm, L"InputLeapSecure", SERVICE_QUERY_STATUS);
    const bool installed = service != nullptr;
    if (service) CloseServiceHandle(service);
    CloseServiceHandle(scm);
    return installed;
}

bool secure_service_ready() {
    SC_HANDLE scm = OpenSCManagerW(nullptr, nullptr, SC_MANAGER_CONNECT);
    if (!scm) return false;
    SC_HANDLE service = OpenServiceW(scm, L"InputLeapSecure", SERVICE_QUERY_CONFIG);
    if (!service) { CloseServiceHandle(scm); return false; }
    DWORD needed = 0;
    QueryServiceConfigW(service, nullptr, 0, &needed);
    bool matches = false;
    if (needed > 0) {
        std::vector<BYTE> buffer(needed);
        if (QueryServiceConfigW(service, reinterpret_cast<LPQUERY_SERVICE_CONFIGW>(buffer.data()), needed, &needed)) {
            const auto* config = reinterpret_cast<LPQUERY_SERVICE_CONFIGW>(buffer.data());
            const std::wstring expected = L"\"" + application_directory() + L"\\il-agent.exe\" --service";
            matches = config->lpBinaryPathName && _wcsicmp(config->lpBinaryPathName, expected.c_str()) == 0;
        }
    }
    CloseServiceHandle(service);
    CloseServiceHandle(scm);
    return matches;
}

bool clear_legacy_autostart() {
    HKEY key = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Run",
                      0, KEY_SET_VALUE, &key) == ERROR_SUCCESS) {
        const bool existed = RegDeleteValueW(key, L"InputLeapAgent") == ERROR_SUCCESS;
        RegCloseKey(key);
        return existed;
    }
    return false;
}

void browse_folder(AppState& state) {
    BROWSEINFOW info{};
    info.hwndOwner = state.hwnd;
    info.lpszTitle = L"Select a folder";
    info.ulFlags = BIF_RETURNONLYFSDIRS;
    LPITEMIDLIST id = SHBrowseForFolderW(&info);
    if (!id) return;
    wchar_t path[MAX_PATH]{};
    if (SHGetPathFromIDListW(id, path)) ui_text_input_set_text(state.settingsFolder, path);
    CoTaskMemFree(id);
}

void browse_log_file(AppState& state) {
    wchar_t path[MAX_PATH]{};
    const wchar_t* current = ui_text_input_get_text(state.settingsLogFile);
    if (current && *current) wcsncpy(path, current, MAX_PATH - 1);
    OPENFILENAMEW dialog{};
    dialog.lStructSize = sizeof(dialog);
    dialog.hwndOwner = state.hwnd;
    dialog.lpstrFilter = L"Log files (*.log)\0*.log\0All files (*.*)\0*.*\0";
    dialog.lpstrFile = path;
    dialog.nMaxFile = MAX_PATH;
    dialog.lpstrDefExt = L"log";
    dialog.Flags = OFN_OVERWRITEPROMPT | OFN_PATHMUSTEXIST;
    if (!GetSaveFileNameW(&dialog)) return;
    ui_text_input_set_text(state.settingsLogFile, path);
}


UiWidget buildMainView(AppState& state, UiWidget parent) {
    const auto& colors = palette::colors();
    const UiWidget content = ui_hbox();
    ui_widget_set_expand(content, 1);
    ui_widget_set_gap(content, 0);
    ui_widget_add_child(parent, content);

    const UiWidget column = ui_vbox();
    ui_widget_set_expand(column, 1);
    ui_widget_set_padding(column, 10, 6, 10, 8);
    ui_widget_set_gap(column, 5);
    ui_widget_add_child(content, column);

    const UiWidget serverCard = card(column);
    const UiWidget server = check(serverCard, "main.server");
    state.serverCheck = server;
    const UiWidget ip = labelRaw(serverCard, L"IP addresses: --", 11.5f);
    ui_label_set_wrap(ip, 1);
    ui_widget_set_opacity(ip, 0.75f);
    ui_widget_set_padding(ip, 2, 0, 0, 0);
    state.ipLabel = ip;
    const UiWidget configureRow = row(serverCard, 0);
    const UiWidget configure = button(configureRow, "main.configure");
    state.configureButton = configure;
    enbl(configure, false);

    const UiWidget clientCard = card(column);
    const UiWidget client = check(clientCard, "main.client");
    ui_checkbox_set_checked(client, 1);
    state.clientCheck = client;
    const UiWidget screenNameRow = row(clientCard, 6);
    const UiWidget screenNameLabel = label(screenNameRow, "field.screen", kLabelFont);
    ui_widget_set_width(screenNameLabel, kFieldLabelW);
    state.screenNameValue = labelRaw(screenNameRow, L"", kBodyFont);
    ui_widget_set_expand(state.screenNameValue, 1);
    wchar_t computerName[256]{};
    DWORD nameLength = static_cast<DWORD>(std::size(computerName));
    if (GetComputerNameW(computerName, &nameLength)) {
        state.currentName = computerName;
        ui_label_set_text(state.screenNameValue, computerName);
    }
    const UiWidget serverHost = field(clientCard, "field.serverIp");
    ui_text_input_set_text(serverHost, L"10.1.1.1");
    state.serverHostInput = serverHost;

    const UiWidget fingerprint = row(column, 6);
    surf(fingerprint, fade(colors.card, 0.72f), kFieldRadius, fade(colors.rim, 0.30f));
    ui_widget_set_height(fingerprint, 28);
    ui_widget_set_padding(fingerprint, 10, 0, 10, 0);
    label(fingerprint, "fp.label", kLabelFont);
    const UiWidget fingerprintValue = labelRaw(fingerprint, tr("fp.unavailable"), kLabelFont);
    ui_label_set_text_color(fingerprintValue, colors.muted);
    ui_widget_set_expand(fingerprintValue, 1);
    state.fingerprintLabel = fingerprintValue;
    const UiWidget chevron = ui_icon_button(il::ico::kDownSm, 1);
    ui_widget_set_size(chevron, 18, 18);
    ui_icon_button_set_icon_padding(chevron, 2.0f);
    ui_icon_button_set_hover_visual(chevron, 0);
    ui_icon_button_set_icon_color(chevron, colors.muted);
    ui_widget_add_child(fingerprint, chevron);

    ui_widget_add_child(column, ui_spacer(0));

    const UiWidget statusRow = row(column, 6);
    const UiWidget statusCard = row(statusRow, 6);
    glassSurf(statusCard, fade(colors.card, 0.84f), 14.0f, fade(colors.rim, 0.26f), false);
    ui_widget_set_height(statusCard, 28);
    ui_widget_set_padding(statusCard, 10, 0, 10, 0);
    ui_widget_set_expand(statusCard, 1);
    const UiWidget statusDot = ui_vbox();
    ui_widget_set_size(statusDot, 7, 7);
    surf(statusDot, colors.muted, 3.5f);
    ui_widget_add_child(statusCard, statusDot);
    const UiWidget statusTag = labelRaw(statusCard, tr("status.disconnected"), kLabelFont);
    state.statusDot = statusDot;
    state.statusTag = statusTag;
    const UiWidget statusMessage = labelRaw(statusCard, tr("msg.agentDown"), kLabelFont);
    state.statusMessage = statusMessage;
    ui_label_set_text_color(statusTag, colors.muted);
    ui_label_set_text_color(statusMessage, colors.muted);
    ui_widget_set_expand(statusMessage, 1);
    const UiWidget reload = button(statusRow, "btn.reload", 76);
    const UiWidget toggle = button(statusRow, "btn.stop", 54);
    state.reloadButton = reload;
    state.toggleButton = toggle;
    return content;
}


UiColor toneColor(StatusTone tone) {
    switch (tone) {
        case StatusTone::Good: return UiColor{0.36f, 0.78f, 0.46f, 1.0f};
        case StatusTone::Warn: return palette::colors().primary;
        case StatusTone::Muted: break;
    }
    return palette::colors().muted;
}

void set_status(AppState& state, const char* tagKey, const char* messageKey, StatusTone tone) {
    const UiColor color = toneColor(tone);
    if (state.statusDot) surf(state.statusDot, color, 3.5f);
    if (state.statusTag) {
        ui_label_set_text(state.statusTag, tr(tagKey));
        ui_label_set_text_color(state.statusTag, color);
    }
    if (state.statusMessage) ui_label_set_text(state.statusMessage, tr(messageKey));
}

void apply_agent_status(AppState& state) {
    std::string text;
    {
        std::lock_guard<std::mutex> lock(g_agent_state.mutex);
        text = g_agent_state.status;
    }
    if (text.empty()) {
        state.agentEnabled = false;
        set_status(state, "status.disconnected", "msg.agentDown", StatusTone::Muted);
        if (state.reloadButton) enbl(state.reloadButton, false);
        if (state.toggleButton) {
            const wchar_t* label = tr("btn.start");
            if (state.toggleShown != label) {
                state.toggleShown = label;
                set_widget_text(state.toggleButton, TextKind::Button, label);
            }
        }
        const ULONGLONG now = GetTickCount64();
        if (state.agentDownSince == 0) {
            state.agentDownSince = now;
        } else if (!state.forceExit &&
                   now - state.agentDownSince > (state.agentSeen ? 3000 : 8000)) {
            state.forceExit = true;
            DestroyWindow(state.hwnd);
        }
        return;
    }
    state.agentDownSince = 0;
    state.agentSeen = true;
    if (state.reloadButton) enbl(state.reloadButton, true);
    const bool enabled = status_value(text, "enabled") == "1";
    const bool connected = status_value(text, "connected") == "1";
    const bool ready = status_value(text, "ready") == "1";
    const std::string role = status_value(text, "role");
    const std::string error = status_value(text, "error");

    const std::string ips = status_value(text, "ips");
    if (state.ipLabel && ips != state.ipShown) {
        state.ipShown = ips;
        const std::wstring value = ips.empty() ? std::wstring(L"--") : widen(ips);
        const std::wstring line = L"IP addresses: " + value;
        ui_label_set_text(state.ipLabel, line.c_str());
    }
    const std::string fingerprint = status_value(text, "fingerprint");
    if (state.fingerprintLabel && fingerprint != state.fingerprintShown) {
        state.fingerprintShown = fingerprint;
        std::wstring display = tr("fp.unavailable");
        if (!fingerprint.empty()) {
            std::wstring full = widen(fingerprint);
            for (wchar_t& ch : full) ch = static_cast<wchar_t>(towupper(ch));
            std::wstring grouped;
            const size_t visible = full.size() < 16 ? full.size() : 16;
            for (size_t index = 0; index < visible; ++index) {
                if (index && index % 4 == 0) grouped += L' ';
                grouped += full[index];
            }
            if (full.size() > visible) grouped += L"…";
            display = grouped;
            ui_widget_set_tooltip(state.fingerprintLabel, full.c_str());
        } else {
            ui_widget_set_tooltip(state.fingerprintLabel, L"");
        }
        ui_label_set_text(state.fingerprintLabel, display.c_str());
    }

    if (!g_loaded_settings && !role.empty()) {
        g_loaded_settings = true;
        g_applying.store(true);
        const std::wstring name = widen(status_value(text, "name"));
        const std::wstring host = widen(status_value(text, "host"));
        if (!name.empty()) {
            state.currentName = name;
            if (state.screenNameValue) ui_label_set_text(state.screenNameValue, name.c_str());
        }
        if (state.serverHostInput && !host.empty()) ui_text_input_set_text(state.serverHostInput, host.c_str());
        if (state.serverCheck && state.clientCheck) {
            const bool server = role == "server";
            ui_checkbox_set_checked(state.serverCheck, server ? 1 : 0);
            ui_checkbox_set_checked(state.clientCheck, server ? 0 : 1);
            if (state.configureButton) enbl(state.configureButton, role == "server");
        }
        g_applying.store(false);
    }

    if (!enabled) {
        set_status(state, "status.stopped", "msg.stopped", StatusTone::Muted);
    } else if (connected && ready) {
        set_status(state, "status.ready",
                   role == "server" ? "msg.serverReady" : "msg.clientReady", StatusTone::Good);
    } else if (!error.empty()) {
        const UiColor color = toneColor(StatusTone::Warn);
        if (state.statusDot) surf(state.statusDot, color, 3.5f);
        if (state.statusTag) {
            ui_label_set_text(state.statusTag, tr("status.failed"));
            ui_label_set_text_color(state.statusTag, color);
        }
        if (state.statusMessage) ui_label_set_text(state.statusMessage, widen(error).c_str());
    } else {
        set_status(state, "status.disconnected", "msg.connecting", StatusTone::Muted);
    }
    state.agentEnabled = enabled;
    if (state.toggleButton) {
        const wchar_t* label = enabled ? tr("btn.stop") : tr("btn.start");
        if (state.toggleShown != label) {
            state.toggleShown = label;
            set_widget_text(state.toggleButton, TextKind::Button, label);
        }
    }
}

void save_ui_settings(AppState& state, bool enabled) {
    std::string fields;
    if (enabled) {
        const bool server = state.serverCheck && ui_checkbox_get_checked(state.serverCheck) != 0;
        const bool client = state.clientCheck && ui_checkbox_get_checked(state.clientCheck) != 0;
        const std::wstring host = state.serverHostInput ? ui_text_input_get_text(state.serverHostInput) : L"";
        const std::wstring name = state.currentName;
        fields = "\"Role\":" + std::string(server ? "0" : "1") +
                 ",\"ServerHost\":\"" + json_escape(narrow(host.c_str())) + "\"" +
                 ",\"LocalScreenName\":\"" + json_escape(narrow(name.c_str())) + "\"" +
                 ",\"Enabled\":" + (server || client ? "true" : "false");
    } else {
        fields = "\"Enabled\":false";
    }
    const std::string request = "{\"id\":2,\"command\":\"set_fields\",\"fields\":{" + fields + "},\"restart\":true}";
    const std::string response = agent_request(request);
    if (response.find("\"ok\":true") != std::string::npos) {
        set_status(state, "status.applying", "msg.applying", StatusTone::Muted);
    } else {
        set_status(state, "status.disconnected", "msg.agentUnreachable", StatusTone::Warn);
    }
}

void apply_language();

std::string read_json_string(const std::string& text, size_t& index) {
    if (index >= text.size() || text[index] != '"') return {};
    ++index;
    std::string out;
    while (index < text.size()) {
        const char ch = text[index++];
        if (ch == '"') break;
        if (ch == '\\' && index < text.size()) {
            const char escaped = text[index++];
            switch (escaped) {
                case 'n': out += '\n'; break;
                case 'r': out += '\r'; break;
                case 't': out += '\t'; break;
                default: out += escaped; break;
            }
            continue;
        }
        out += ch;
    }
    return out;
}

std::vector<HotkeyRowData> parse_hotkeys(const std::string& json) {
    std::vector<HotkeyRowData> rows;
    const std::string marker = "\"Hotkeys\":[";
    const size_t start = json.find(marker);
    if (start == std::string::npos) return rows;
    size_t index = start + marker.size();
    while (index < json.size()) {
        while (index < json.size()) {
            const char ch = json[index];
            if (ch == ' ' || ch == ',' || ch == '\n' || ch == '\r' || ch == '\t') { ++index; continue; }
            break;
        }
        if (index >= json.size() || json[index] == ']') break;
        if (json[index] != '{') { ++index; continue; }
        const size_t object_start = index;
        int depth = 0;
        bool in_string = false;
        for (; index < json.size(); ++index) {
            const char ch = json[index];
            if (in_string) {
                if (ch == '\\') { ++index; }
                else if (ch == '"') { in_string = false; }
            } else if (ch == '"') {
                in_string = true;
            } else if (ch == '{') {
                ++depth;
            } else if (ch == '}') {
                --depth;
                if (depth == 0) { ++index; break; }
            }
        }
        const std::string object = json.substr(object_start, index - object_start);
        HotkeyRowData row;
        row.id = extract_string(object, "id");
        row.key = widen(extract_string(object, "key"));
        const std::string actions_marker = "\"actions\":[";
        const size_t actions_start = object.find(actions_marker);
        if (actions_start != std::string::npos) {
            size_t cursor = actions_start + actions_marker.size();
            while (cursor < object.size()) {
                while (cursor < object.size()) {
                    const char ch = object[cursor];
                    if (ch == ' ' || ch == ',' || ch == '\n' || ch == '\r' || ch == '\t') { ++cursor; continue; }
                    break;
                }
                if (cursor >= object.size() || object[cursor] == ']') break;
                if (object[cursor] != '"') { ++cursor; continue; }
                row.actions.push_back(widen(read_json_string(object, cursor)));
            }
        }
        rows.push_back(std::move(row));
    }
    return rows;
}

void rebuild_hotkey_lists(AppState& state);

void CALLBACK list_rebuild_timer(HWND hwnd, UINT, UINT_PTR id, DWORD) {
    KillTimer(hwnd, id);
    if (g_app && g_app->listDirty) {
        g_app->listDirty = false;
        rebuild_hotkey_lists(*g_app);
    }
}

void schedule_list_rebuild(AppState& state) {
    if (state.listDirty) return;
    state.listDirty = true;
    SetTimer(state.hwnd, 2, 30, list_rebuild_timer);
}

void remove_rows(std::vector<UiWidget>& rows, UiWidget host) {
    for (const UiWidget row : rows) ui_widget_remove_child(host, row);
    rows.clear();
}

void rebuild_hotkey_lists(AppState& state) {
    if (!state.hotkeyListHost || !state.actionListHost) return;
    const auto& colors = palette::colors();
    if (state.hotkeySel >= static_cast<int>(state.hotkeys.size())) {
        state.hotkeySel = static_cast<int>(state.hotkeys.size()) - 1;
    }
    remove_rows(state.hotkeyRowWidgets, state.hotkeyListHost);
    for (size_t index = 0; index < state.hotkeys.size(); ++index) {
        const HotkeyRowData& hotkey = state.hotkeys[index];
        const std::wstring text = hotkey.key.empty() ? tr("hk.empty") : hotkey.key;
        const UiWidget row_widget = labelRaw(state.hotkeyListHost, text.c_str(), 12.0f);
        ui_widget_set_padding(row_widget, 6, 3, 6, 3);
        ui_widget_set_cursor(row_widget, UI_CURSOR_POINTER);
        if (static_cast<int>(index) == state.hotkeySel) {
            surf(row_widget, fade(colors.primary, 0.16f), 3.0f, fade(colors.primary, 0.55f));
        } else {
            surf(row_widget, UiColor{0, 0, 0, 0}, 3.0f);
        }
        ui_widget_on_click(row_widget, [](UiWidget clicked, void* data) {
            auto& app = *static_cast<AppState*>(data);
            for (size_t i = 0; i < app.hotkeyRowWidgets.size(); ++i) {
                if (app.hotkeyRowWidgets[i] == clicked) {
                    app.hotkeySel = static_cast<int>(i);
                    app.actionSel = -1;
                    schedule_list_rebuild(app);
                    break;
                }
            }
        }, &state);
        state.hotkeyRowWidgets.push_back(row_widget);
    }
    remove_rows(state.actionRowWidgets, state.actionListHost);
    if (state.hotkeySel >= 0 && state.hotkeySel < static_cast<int>(state.hotkeys.size())) {
        const auto& actions = state.hotkeys[state.hotkeySel].actions;
        if (state.actionSel >= static_cast<int>(actions.size())) {
            state.actionSel = static_cast<int>(actions.size()) - 1;
        }
        for (size_t index = 0; index < actions.size(); ++index) {
            const UiWidget row_widget = labelRaw(state.actionListHost, actions[index].c_str(), 12.0f);
            ui_widget_set_padding(row_widget, 6, 3, 6, 3);
            ui_widget_set_cursor(row_widget, UI_CURSOR_POINTER);
            if (static_cast<int>(index) == state.actionSel) {
                surf(row_widget, fade(colors.primary, 0.16f), 3.0f, fade(colors.primary, 0.55f));
            } else {
                surf(row_widget, UiColor{0, 0, 0, 0}, 3.0f);
            }
            ui_widget_on_click(row_widget, [](UiWidget clicked, void* data) {
                auto& app = *static_cast<AppState*>(data);
                for (size_t i = 0; i < app.actionRowWidgets.size(); ++i) {
                    if (app.actionRowWidgets[i] == clicked) {
                        app.actionSel = static_cast<int>(i);
                        schedule_list_rebuild(app);
                        break;
                    }
                }
            }, &state);
            state.actionRowWidgets.push_back(row_widget);
        }
    } else {
        state.actionSel = -1;
    }
    enbl(state.hotkeyEditBtn, state.hotkeySel >= 0);
    enbl(state.hotkeyRemoveBtn, state.hotkeySel >= 0);
    enbl(state.actionNewBtn, state.hotkeySel >= 0);
    enbl(state.actionEditBtn, state.hotkeySel >= 0 && state.actionSel >= 0);
    enbl(state.actionRemoveBtn, state.hotkeySel >= 0 && state.actionSel >= 0);
    ui_window_invalidate(state.window);
}

void close_editor(AppState& state) {
    state.editorMode = 0;
    if (state.editorRow) ui_widget_set_visible(state.editorRow, 0);
    ui_window_invalidate(state.window);
}

void open_editor(AppState& state, int mode, bool is_new) {
    if (!state.editorRow) return;
    std::wstring prefill;
    if (mode == 1) {
        if (!is_new && state.hotkeySel >= 0 && state.hotkeySel < static_cast<int>(state.hotkeys.size())) {
            prefill = state.hotkeys[state.hotkeySel].key;
        }
        ui_label_set_text(state.editorLabel, tr("hk.keyHint"));
    } else {
        if (!is_new && state.hotkeySel >= 0 && state.hotkeySel < static_cast<int>(state.hotkeys.size()) &&
            state.actionSel >= 0 && state.actionSel < static_cast<int>(state.hotkeys[state.hotkeySel].actions.size())) {
            prefill = state.hotkeys[state.hotkeySel].actions[state.actionSel];
        }
        ui_label_set_text(state.editorLabel, tr("hk.actionHint"));
    }
    ui_text_input_set_text(state.editorInput, prefill.c_str());
    state.editorMode = mode;
    state.editorIsNew = is_new;
    ui_widget_set_visible(state.editorRow, 1);
    ui_window_focus_widget(state.window, state.editorInput);
    ui_window_invalidate(state.window);
}

void confirm_editor(AppState& state) {
    if (!state.editorRow || state.editorMode == 0) return;
    const std::wstring value = ui_text_input_get_text(state.editorInput);
    if (state.editorMode == 1) {
        if (!value.empty()) {
            if (state.editorIsNew) {
                HotkeyRowData row;
                row.id = "ui-" + std::to_string(++state.hotkeySeq);
                row.key = value;
                state.hotkeys.push_back(row);
                state.hotkeySel = static_cast<int>(state.hotkeys.size()) - 1;
                state.actionSel = -1;
            } else if (state.hotkeySel >= 0 && state.hotkeySel < static_cast<int>(state.hotkeys.size())) {
                state.hotkeys[state.hotkeySel].key = value;
            }
        }
    } else if (state.editorMode == 2) {
        if (!value.empty() && state.hotkeySel >= 0 && state.hotkeySel < static_cast<int>(state.hotkeys.size())) {
            auto& actions = state.hotkeys[state.hotkeySel].actions;
            if (state.editorIsNew) {
                actions.push_back(value);
                state.actionSel = static_cast<int>(actions.size()) - 1;
            } else if (state.actionSel >= 0 && state.actionSel < static_cast<int>(actions.size())) {
                actions[state.actionSel] = value;
            }
        }
    }
    close_editor(state);
    rebuild_hotkey_lists(state);
}

void cancel_editor(AppState& state) {
    close_editor(state);
}

void remove_selected_hotkey(AppState& state) {
    if (state.hotkeySel < 0 || state.hotkeySel >= static_cast<int>(state.hotkeys.size())) return;
    state.hotkeys.erase(state.hotkeys.begin() + state.hotkeySel);
    state.hotkeySel = -1;
    state.actionSel = -1;
    rebuild_hotkey_lists(state);
}

void remove_selected_action(AppState& state) {
    if (state.hotkeySel < 0 || state.hotkeySel >= static_cast<int>(state.hotkeys.size())) return;
    auto& actions = state.hotkeys[state.hotkeySel].actions;
    if (state.actionSel < 0 || state.actionSel >= static_cast<int>(actions.size())) return;
    actions.erase(actions.begin() + state.actionSel);
    state.actionSel = -1;
    rebuild_hotkey_lists(state);
}

void set_settings_status(AppState& state, const wchar_t* text, bool error) {
    if (!state.settingsStatus) return;
    if (!text || !*text) {
        ui_widget_set_visible(state.settingsStatus, 0);
        return;
    }
    ui_label_set_text(state.settingsStatus, text);
    ui_label_set_text_color(state.settingsStatus, error ? palette::colors().primary : palette::colors().muted);
    ui_widget_set_visible(state.settingsStatus, 1);
}

void apply_settings(AppState& state) {
    if (state.settingsLoaded) return;
    std::string json;
    {
        std::lock_guard<std::mutex> lock(g_agent_state.mutex);
        json = g_agent_state.settings;
    }
    if (json.empty()) return;
    state.settingsLoaded = true;
    g_applying.store(true);

    const std::string language = json_value(json, "Language");
    if (state.settingsLanguage) {
        const int language_index = language == "zh-Hans" ? 2 : (language == "en-US" ? 1 : 0);
        ui_combobox_set_selected(state.settingsLanguage, language_index);
    }
    if (state.settingsName) {
        const std::wstring name = widen(json_value(json, "LocalScreenName"));
        if (!name.empty()) ui_text_input_set_text(state.settingsName, name.c_str());
    }
    if (state.settingsPort) {
        const std::wstring port = widen(json_value(json, "Port"));
        if (!port.empty()) ui_text_input_set_text(state.settingsPort, port.c_str());
    }
    if (state.settingsAddress) {
        ui_text_input_set_text(state.settingsAddress, widen(json_value(json, "NetworkAddress")).c_str());
    }
    if (state.settingsTls) ui_checkbox_set_checked(state.settingsTls, json_bool(json, "UseTls") ? 1 : 0);
    if (state.settingsRequireCert) {
        ui_checkbox_set_checked(state.settingsRequireCert, json_bool(json, "RequireClientCertificate") ? 1 : 0);
    }
    if (state.settingsTransfer) {
        ui_checkbox_set_checked(state.settingsTransfer, json_bool(json, "FileTransferEnabled") ? 1 : 0);
    }
    if (state.settingsFolder) {
        ui_text_input_set_text(state.settingsFolder, widen(json_value(json, "FileTransferDirectory")).c_str());
    }
    if (state.settingsLogLevel) {
        const std::string level = json_value(json, "LogLevel");
        int index = 3;
        const char* names[] = {"Error", "Warning", "Note", "Info", "Debug", "Debug1", "Debug2"};
        for (int i = 0; i < 7; ++i) if (level == names[i]) index = i;
        ui_combobox_set_selected(state.settingsLogLevel, index);
    }
    if (state.settingsLogToFile) ui_checkbox_set_checked(state.settingsLogToFile, json_bool(json, "LogToFile") ? 1 : 0);
    if (state.settingsLogFile) {
        ui_text_input_set_text(state.settingsLogFile, widen(json_value(json, "LogFile")).c_str());
    }
    state.minimizeToTray = json_bool(json, "MinimizeToTray");
    if (state.settingsMinTray) ui_checkbox_set_checked(state.settingsMinTray, state.minimizeToTray ? 1 : 0);
    if (state.settingsHide) ui_checkbox_set_checked(state.settingsHide, json_bool(json, "HideOnStartup") ? 1 : 0);
    if (state.settingsTrayVisible) {
        ui_checkbox_set_checked(state.settingsTrayVisible, json_bool(json, "ShowTrayIcon") ? 1 : 0);
    }
    if (state.settingsAutostart) ui_checkbox_set_checked(state.settingsAutostart, json_bool(json, "AutoStart") ? 1 : 0);
    if (state.settingsUac) ui_checkbox_set_checked(state.settingsUac, secure_service_ready() ? 1 : 0);

    state.hotkeys = parse_hotkeys(json);
    state.hotkeySel = -1;
    state.actionSel = -1;
    if (state.hotkeyListHost) rebuild_hotkey_lists(state);
    if (state.advSwitchWait) ui_checkbox_set_checked(state.advSwitchWait, json_bool(json, "SwitchAfterWaiting") ? 1 : 0);
    if (state.advSwitchWaitMs) ui_text_input_set_text(state.advSwitchWaitMs, widen(json_value(json, "SwitchAfterWaitingMilliseconds")).c_str());
    if (state.advSwitchDouble) ui_checkbox_set_checked(state.advSwitchDouble, json_bool(json, "SwitchOnDoubleTap") ? 1 : 0);
    if (state.advSwitchDoubleMs) ui_text_input_set_text(state.advSwitchDoubleMs, widen(json_value(json, "SwitchOnDoubleTapMilliseconds")).c_str());
    if (state.advCheckClients) ui_checkbox_set_checked(state.advCheckClients, json_bool(json, "CheckClientsEvery") ? 1 : 0);
    if (state.advCheckClientsMs) ui_text_input_set_text(state.advCheckClientsMs, widen(json_value(json, "CheckClientsEveryMilliseconds")).c_str());
    if (state.advRelative) ui_checkbox_set_checked(state.advRelative, json_bool(json, "UseRelativeMouseMoves") ? 1 : 0);
    if (state.advScreensaver) ui_checkbox_set_checked(state.advScreensaver, json_bool(json, "SynchronizeScreenSavers") ? 1 : 0);
    if (state.advForeground) ui_checkbox_set_checked(state.advForeground, json_bool(json, "DontTakeForegroundWindow") ? 1 : 0);
    if (state.advAutoConfig) ui_checkbox_set_checked(state.advAutoConfig, json_bool(json, "IgnoreAutoConfigClients") ? 1 : 0);
    if (state.advDragDrop) ui_checkbox_set_checked(state.advDragDrop, json_bool(json, "FileTransferEnabled") ? 1 : 0);
    if (state.advClipboard) ui_checkbox_set_checked(state.advClipboard, json_bool(json, "ClipboardSharingEnabled") ? 1 : 0);
    if (state.advClipboardSize) {
        const std::string size = json_value(json, "ClipboardSharingMaxSize");
        ui_text_input_set_text(state.advClipboardSize, widen(size.empty() ? std::string("100000000") : size).c_str());
    }
    if (state.advDeadTL) ui_checkbox_set_checked(state.advDeadTL, json_bool(json, "DeadCornerTopLeft") ? 1 : 0);
    if (state.advDeadTR) ui_checkbox_set_checked(state.advDeadTR, json_bool(json, "DeadCornerTopRight") ? 1 : 0);
    if (state.advDeadBL) ui_checkbox_set_checked(state.advDeadBL, json_bool(json, "DeadCornerBottomLeft") ? 1 : 0);
    if (state.advDeadBR) ui_checkbox_set_checked(state.advDeadBR, json_bool(json, "DeadCornerBottomRight") ? 1 : 0);
    if (state.advDeadSize) ui_text_input_set_text(state.advDeadSize, widen(json_value(json, "DeadCornerSize")).c_str());

    if (state.settingsTransfer) enbl(state.settingsTransfer, true);
    if (state.settingsLogToFile) enbl(state.settingsLogFile, ui_checkbox_get_checked(state.settingsLogToFile) != 0);
    if (state.settingsBrowseLog) enbl(state.settingsBrowseLog, ui_checkbox_get_checked(state.settingsLogToFile) != 0);
    if (state.advClipboardSize) enbl(state.advClipboardSize, ui_checkbox_get_checked(state.advClipboard) != 0);
    g_applying.store(false);
}

bool parse_number(const std::wstring& text, long minimum, long maximum, long& out) {
    if (text.empty()) return false;
    wchar_t* end = nullptr;
    const long value = wcstol(text.c_str(), &end, 10);
    if (end == text.c_str() || !end || *end != 0) return false;
    if (value < minimum || value > maximum) return false;
    out = value;
    return true;
}

void save_settings_from_ui(AppState& state) {
    if (!state.settingsName || !state.settingsPort) return;
    const std::wstring name = ui_text_input_get_text(state.settingsName);
    if (name.empty()) {
        set_settings_status(state, tr("msg.nameRequired"), true);
        return;
    }
    long port = 0;
    if (!parse_number(ui_text_input_get_text(state.settingsPort), 1, 65535, port)) {
        set_settings_status(state, tr("msg.portInvalid"), true);
        return;
    }
    const std::wstring address = state.settingsAddress ? ui_text_input_get_text(state.settingsAddress) : L"";
    if (!address.empty()) {
        int parts = 0;
        size_t index = 0;
        bool valid = true;
        while (index < address.size() && valid) {
            if (parts == 4) { valid = false; break; }
            int number = 0;
            int digits = 0;
            while (index < address.size() && address[index] >= L'0' && address[index] <= L'9') {
                number = number * 10 + static_cast<int>(address[index] - L'0');
                ++index;
                ++digits;
                if (number > 255 || digits > 3) { valid = false; break; }
            }
            if (digits == 0) { valid = false; break; }
            ++parts;
            if (index == address.size()) break;
            if (address[index] != L'.') { valid = false; break; }
            ++index;
        }
        if (!valid || parts != 4) {
            set_settings_status(state, tr("msg.numberInvalid"), true);
            return;
        }
    }
    const bool tls = state.settingsTls && ui_checkbox_get_checked(state.settingsTls) != 0;
    const bool requireCert = state.settingsRequireCert && ui_checkbox_get_checked(state.settingsRequireCert) != 0;
    const bool transfer = state.settingsTransfer && ui_checkbox_get_checked(state.settingsTransfer) != 0;
    const std::wstring folder = state.settingsFolder ? ui_text_input_get_text(state.settingsFolder) : L"";
    const bool autoStart = state.settingsAutostart && ui_checkbox_get_checked(state.settingsAutostart) != 0;
    const bool tray = state.settingsMinTray && ui_checkbox_get_checked(state.settingsMinTray) != 0;
    const bool hide = state.settingsHide && ui_checkbox_get_checked(state.settingsHide) != 0;
    const bool trayVisible = state.settingsTrayVisible && ui_checkbox_get_checked(state.settingsTrayVisible) != 0;
    const bool logToFile = state.settingsLogToFile && ui_checkbox_get_checked(state.settingsLogToFile) != 0;
    const std::wstring logFile = state.settingsLogFile ? ui_text_input_get_text(state.settingsLogFile) : L"";
    state.minimizeToTray = tray;
    const int languageIndex = state.settingsLanguage ? ui_combobox_get_selected(state.settingsLanguage) : 2;
    const char* language = languageIndex == 1 ? "en-US" : (languageIndex == 2 ? "zh-Hans" : "");
    const int levelIndex = state.settingsLogLevel ? ui_combobox_get_selected(state.settingsLogLevel) : 3;
    const char* levels[] = {"Error", "Warning", "Note", "Info", "Debug", "Debug1", "Debug2"};
    const std::string fields =
        "\"Language\":\"" + std::string(language) + "\"" +
        ",\"LocalScreenName\":\"" + json_escape(narrow(name.c_str())) + "\"" +
        ",\"Port\":" + std::to_string(port) +
        ",\"NetworkAddress\":\"" + json_escape(narrow(address.c_str())) + "\"" +
        ",\"UseTls\":" + (tls ? "true" : "false") +
        ",\"RequireClientCertificate\":" + (requireCert ? "true" : "false") +
        ",\"FileTransferEnabled\":" + (transfer ? "true" : "false") +
        ",\"FileTransferDirectory\":\"" + json_escape(narrow(folder.c_str())) + "\"" +
        ",\"MinimizeToTray\":" + (tray ? "true" : "false") +
        ",\"HideOnStartup\":" + (hide ? "true" : "false") +
        ",\"AutoStart\":" + (autoStart ? "true" : "false") +
        ",\"ShowTrayIcon\":" + (trayVisible ? "true" : "false") +
        ",\"LogLevel\":\"" + std::string(levels[levelIndex]) + "\"" +
        ",\"LogToFile\":" + (logToFile ? "true" : "false") +
        ",\"LogFile\":\"" + json_escape(narrow(logFile.c_str())) + "\"";
    const std::string request = "{\"id\":6,\"command\":\"set_fields\",\"fields\":{" + fields + "},\"restart\":true}";
    const std::string response = agent_request(request);
    if (response.find("\"ok\":true") != std::string::npos) {
        set_settings_status(state, L"", false);
        state.currentName = name;
        if (state.screenNameValue) ui_label_set_text(state.screenNameValue, name.c_str());
        if (languageIndex == 1) {
            g_lang = Lang::En;
        } else if (languageIndex == 2) {
            g_lang = Lang::Zh;
        } else {
            g_lang = PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_CHINESE ? Lang::Zh : Lang::En;
        }
        apply_language();
        {
            const std::string saved = read_settings_file();
            if (!saved.empty()) {
                std::lock_guard<std::mutex> lock(g_agent_state.mutex);
                g_agent_state.settings = saved;
            }
        }
        set_status(state, "status.applying", "msg.settingsSaved", StatusTone::Muted);
        showView(state, View::Main);
    } else {
        const std::string error = extract_string(response, "error");
        const std::wstring message = error.empty() ? tr("msg.agentUnreachable") : widen(error);
        set_settings_status(state, message.c_str(), true);
    }
}

void apply_language() {
    for (const auto& entry : g_texts) {
        set_widget_text(entry.widget, entry.kind, tr(entry.key));
    }
    if (g_app) ui_window_invalidate(g_app->window);
}

void apply_grid_status(AppState& state);

void CALLBACK agent_timer(HWND, UINT, UINT_PTR, DWORD) {
    if (g_app) {
        if (g_migrate_autostart.load()) {
            const std::string response = agent_request(
                "{\"id\":8,\"command\":\"set_fields\",\"fields\":{\"AutoStart\":true},\"restart\":false}");
            if (response.find("\"ok\":true") != std::string::npos) {
                g_migrate_autostart.store(false);
                if (g_app->settingsAutostart) {
                    g_applying.store(true);
                    ui_checkbox_set_checked(g_app->settingsAutostart, 1);
                    g_applying.store(false);
                }
            }
        }
        apply_agent_status(*g_app);
        apply_settings(*g_app);
        apply_grid_status(*g_app);
        if (g_app->settingsUac) {
            const int want = secure_service_ready() ? 1 : 0;
            if (ui_checkbox_get_checked(g_app->settingsUac) != want) {
                g_applying.store(true);
                ui_checkbox_set_checked(g_app->settingsUac, want);
                g_applying.store(false);
            }
        }
    }
}


std::vector<std::wstring> split_grid(const std::string& text, char separator) {
    std::vector<std::wstring> values;
    size_t start = 0;
    while (start <= text.size()) {
        const size_t end = text.find(separator, start);
        values.push_back(widen(text.substr(start, end == std::string::npos ? std::string::npos : end - start)));
        if (end == std::string::npos) break;
        start = end + 1;
    }
    return values;
}

std::wstring grid_local_name() {
    const std::string settings = read_settings_file();
    std::wstring name = widen(json_value(settings, "LocalScreenName"));
    if (name.find_first_not_of(L" \t\r\n") == std::wstring::npos) {
        wchar_t computerName[256]{};
        DWORD length = static_cast<DWORD>(std::size(computerName));
        name = GetComputerNameW(computerName, &length) ? std::wstring(computerName, length) : std::wstring();
    }
    return name;
}

bool grid_name_equals(const std::wstring& left, const std::wstring& right) {
    if (left.size() != right.size()) return false;
    for (size_t index = 0; index < left.size(); ++index) {
        if (towlower(left[index]) != towlower(right[index])) return false;
    }
    return true;
}

void update_grid_cell(AppState& state, int rowIndex, int columnIndex, const std::wstring& localName) {
    const UiWidget cell = state.gridCells[rowIndex][columnIndex];
    const UiWidget text = state.gridLabels[rowIndex][columnIndex];
    if (!cell || !text) return;
    const auto& colors = palette::colors();
    const std::wstring name = state.serverGrid[rowIndex][columnIndex];
    const bool occupied = !name.empty();
    const bool local = occupied && !localName.empty() && grid_name_equals(name, localName);
    surf(cell,
         fade(colors.field, occupied ? (local ? 0.68f : 0.55f) : 0.30f),
         kCardRadius,
         local ? fade(colors.primary, 0.60f) : (occupied ? fade(colors.rim, 0.40f) : colors.line),
         local ? fade(colors.primary, 0.16f) : UiColor{});
    ui_label_set_text(text, occupied ? name.c_str() : L"");
    ui_label_set_bold(text, local ? 1 : 0);
    ui_label_set_text_color(text, colors.text);
    ui_widget_set_visible(text, occupied ? 1 : 0);
    ui_widget_set_tooltip(cell, occupied ? name.c_str() : L"");
    if (occupied) {
        const std::wstring payload = L"screen:" + name;
        ui_widget_set_drag_data(cell, payload.c_str());
    } else {
        ui_widget_set_draggable(cell, 0);
    }
}

void refresh_grid(AppState& state) {
    const std::wstring localName = grid_local_name();
    for (int rowIndex = 0; rowIndex < 3; ++rowIndex) {
        for (int column = 0; column < 5; ++column) {
            update_grid_cell(state, rowIndex, column, localName);
        }
    }
}

void close_grid_editor(AppState& state) {
    state.gridEditorCell = -1;
    if (state.gridEditorRow) ui_widget_set_visible(state.gridEditorRow, 0);
}

void open_grid_editor(AppState& state, int rowIndex, int columnIndex) {
    state.gridEditorCell = rowIndex * 5 + columnIndex;
    const std::wstring& name = state.serverGrid[rowIndex][columnIndex];
    if (state.gridEditorLabel) {
        ui_label_set_text(state.gridEditorLabel, tr(name.empty() ? "srv.newScreen" : "srv.editScreen"));
        ui_label_set_text_color(state.gridEditorLabel, palette::colors().muted);
    }
    if (state.gridEditorInput) ui_text_input_set_text(state.gridEditorInput, name.c_str());
    if (state.gridEditorRow) ui_widget_set_visible(state.gridEditorRow, 1);
    if (state.gridEditorInput) ui_window_focus_widget(state.window, state.gridEditorInput);
}

void commit_grid_editor(AppState& state) {
    if (state.gridEditorCell < 0 || !state.gridEditorInput) return;
    const wchar_t* raw = ui_text_input_get_text(state.gridEditorInput);
    std::wstring value = raw ? raw : L"";
    const size_t begin = value.find_first_not_of(L" \t\r\n");
    const size_t end = value.find_last_not_of(L" \t\r\n");
    value = begin == std::wstring::npos ? std::wstring() : value.substr(begin, end - begin + 1);
    if (!value.empty()) {
        state.serverGrid[state.gridEditorCell / 5][state.gridEditorCell % 5] = value;
        refresh_grid(state);
        ui_window_invalidate(state.window);
    }
    close_grid_editor(state);
}

void move_grid_screen(AppState& state, const std::wstring& name, int targetRow, int targetColumn) {
    if (name.empty()) return;
    for (int rowIndex = 0; rowIndex < 3; ++rowIndex) {
        for (int column = 0; column < 5; ++column) {
            if (!grid_name_equals(state.serverGrid[rowIndex][column], name)) continue;
            if (rowIndex == targetRow && column == targetColumn) return;
            std::swap(state.serverGrid[targetRow][targetColumn], state.serverGrid[rowIndex][column]);
            refresh_grid(state);
            ui_window_invalidate(state.window);
            return;
        }
    }
}

void remove_grid_screen(AppState& state, const std::wstring& name) {
    if (name.empty()) return;
    bool changed = false;
    for (int rowIndex = 0; rowIndex < 3; ++rowIndex) {
        for (int column = 0; column < 5; ++column) {
            if (!grid_name_equals(state.serverGrid[rowIndex][column], name)) continue;
            state.serverGrid[rowIndex][column].clear();
            changed = true;
        }
    }
    if (changed) {
        refresh_grid(state);
        ui_window_invalidate(state.window);
    }
}

int grid_cell_index(AppState& state, UiWidget widget) {
    for (int rowIndex = 0; rowIndex < 3; ++rowIndex) {
        for (int column = 0; column < 5; ++column) {
            if (state.gridCells[rowIndex][column] == widget) return rowIndex * 5 + column;
        }
    }
    return -1;
}

void grid_cell_drop(UiWidget widget, const wchar_t* data, float, float, void* userdata) {
    auto& state = *static_cast<AppState*>(userdata);
    const int index = grid_cell_index(state, widget);
    if (index < 0) return;
    const std::wstring token = data ? data : L"";
    if (token == L"new-screen") {
        open_grid_editor(state, index / 5, index % 5);
    } else if (token.rfind(L"screen:", 0) == 0) {
        move_grid_screen(state, token.substr(7), index / 5, index % 5);
    }
}

void grid_trash_drop(UiWidget, const wchar_t* data, float, float, void* userdata) {
    auto& state = *static_cast<AppState*>(userdata);
    const std::wstring token = data ? data : L"";
    if (token.rfind(L"screen:", 0) == 0) remove_grid_screen(state, token.substr(7));
}

void grid_cell_click(UiWidget widget, void* userdata) {
    auto& state = *static_cast<AppState*>(userdata);
    const int index = grid_cell_index(state, widget);
    if (index < 0) return;
    const ULONGLONG now = GetTickCount64();
    if (state.gridClickCell == index && now - state.gridClickTick <= 380) {
        state.gridClickCell = -1;
        open_grid_editor(state, index / 5, index % 5);
        return;
    }
    state.gridClickCell = index;
    state.gridClickTick = now;
}

void grid_new_screen_click(UiWidget, void* userdata) {
    auto& state = *static_cast<AppState*>(userdata);
    for (int rowIndex = 0; rowIndex < 3; ++rowIndex) {
        for (int column = 0; column < 5; ++column) {
            if (!state.serverGrid[rowIndex][column].empty()) continue;
            open_grid_editor(state, rowIndex, column);
            return;
        }
    }
}

void apply_grid_status(AppState& state) {
    if (g_grid_applied) return;
    std::string text;
    {
        std::lock_guard<std::mutex> lock(g_agent_state.mutex);
        text = g_agent_state.grid;
    }
    if (text.empty()) return;
    const auto rows = split_grid(text, '|');
    if (rows.size() != 3) return;
    for (int rowIndex = 0; rowIndex < 3; ++rowIndex) {
        const auto cells = split_grid(narrow(rows[rowIndex].c_str()), ';');
        if (cells.size() != 5) return;
        for (int column = 0; column < 5; ++column) {
            state.serverGrid[rowIndex][column] = cells[column];
        }
    }
    g_grid_applied = true;
    refresh_grid(state);
}

void set_server_status(AppState& state, const wchar_t* text, bool error) {
    if (!state.serverStatus) return;
    if (!text || !*text) {
        ui_widget_set_visible(state.serverStatus, 0);
        return;
    }
    ui_label_set_text(state.serverStatus, text);
    ui_label_set_text_color(state.serverStatus, error ? palette::colors().primary : palette::colors().muted);
    ui_widget_set_visible(state.serverStatus, 1);
}

void show_server_tab(AppState& state, int tab) {
    state.serverTab = tab;
    for (int index = 0; index < 3; ++index) {
        if (!state.serverPages[index]) continue;
        ui_widget_set_visible(state.serverPages[index], index == tab ? 1 : 0);
        if (state.serverTabLabels[index]) {
            ui_label_set_bold(state.serverTabLabels[index], index == tab ? 1 : 0);
            ui_label_set_text_color(state.serverTabLabels[index],
                index == tab ? palette::colors().text : palette::colors().muted);
        }
    }
    ui_window_invalidate(state.window);
}

void save_server_config(AppState& state) {
    std::string rows;
    std::vector<std::wstring> names;
    for (int rowIndex = 0; rowIndex < 3; ++rowIndex) {
        if (rowIndex) rows += ",";
        rows += "[";
        for (int column = 0; column < 5; ++column) {
            if (column) rows += ",";
            const std::wstring& trimmed = state.serverGrid[rowIndex][column];
            if (!trimmed.empty()) {
                if (trimmed.find_first_of(L":\r\n\t") != std::wstring::npos) {
                    set_server_status(state, tr("msg.screenNameInvalid"), true);
                    return;
                }
                for (const auto& existing : names) {
                    if (grid_name_equals(existing, trimmed)) {
                        set_server_status(state, tr("msg.screenNameInvalid"), true);
                        return;
                    }
                }
                names.push_back(trimmed);
            }
            const std::string utf8 = narrow(trimmed.c_str());
            rows += utf8.empty() ? "null" : ("\"" + json_escape(utf8) + "\"");
        }
        rows += "]";
    }
    const std::wstring local_name = grid_local_name();
    bool local_present = false;
    for (const auto& name : names) {
        if (grid_name_equals(name, local_name)) { local_present = true; break; }
    }
    if (!local_present) {
        std::wstring message = tr("msg.gridLocalMissing");
        message += local_name;
        set_server_status(state, message.c_str(), true);
        return;
    }
    long switchWaitMs = 250, switchDoubleMs = 250, checkClientsMs = 5000, clipSize = 100000000, deadSize = 0;
    if (state.advSwitchWaitMs && !parse_number(ui_text_input_get_text(state.advSwitchWaitMs), 0, 60000, switchWaitMs)) {
        set_server_status(state, tr("msg.numberInvalid"), true);
        return;
    }
    if (state.advSwitchDoubleMs && !parse_number(ui_text_input_get_text(state.advSwitchDoubleMs), 0, 60000, switchDoubleMs)) {
        set_server_status(state, tr("msg.numberInvalid"), true);
        return;
    }
    if (state.advCheckClientsMs && !parse_number(ui_text_input_get_text(state.advCheckClientsMs), 0, 60000, checkClientsMs)) {
        set_server_status(state, tr("msg.numberInvalid"), true);
        return;
    }
    if (state.advClipboardSize && !parse_number(ui_text_input_get_text(state.advClipboardSize), 0, 2000000000L, clipSize)) {
        set_server_status(state, tr("msg.numberInvalid"), true);
        return;
    }
    if (state.advDeadSize && !parse_number(ui_text_input_get_text(state.advDeadSize), 0, 100, deadSize)) {
        set_server_status(state, tr("msg.numberInvalid"), true);
        return;
    }

    const bool switchWait = state.advSwitchWait && ui_checkbox_get_checked(state.advSwitchWait) != 0;
    const bool switchDouble = state.advSwitchDouble && ui_checkbox_get_checked(state.advSwitchDouble) != 0;
    const bool checkClients = state.advCheckClients && ui_checkbox_get_checked(state.advCheckClients) != 0;
    const bool relative = state.advRelative && ui_checkbox_get_checked(state.advRelative) != 0;
    const bool screensaver = state.advScreensaver && ui_checkbox_get_checked(state.advScreensaver) != 0;
    const bool foreground = state.advForeground && ui_checkbox_get_checked(state.advForeground) != 0;
    const bool autoConfig = state.advAutoConfig && ui_checkbox_get_checked(state.advAutoConfig) != 0;
    const bool dragDrop = state.advDragDrop && ui_checkbox_get_checked(state.advDragDrop) != 0;
    const bool clipboard = state.advClipboard && ui_checkbox_get_checked(state.advClipboard) != 0;
    const bool deadTL = state.advDeadTL && ui_checkbox_get_checked(state.advDeadTL) != 0;
    const bool deadTR = state.advDeadTR && ui_checkbox_get_checked(state.advDeadTR) != 0;
    const bool deadBL = state.advDeadBL && ui_checkbox_get_checked(state.advDeadBL) != 0;
    const bool deadBR = state.advDeadBR && ui_checkbox_get_checked(state.advDeadBR) != 0;
    std::string hotkeys_json;
    for (const auto& hotkey : state.hotkeys) {
        if (!hotkeys_json.empty()) hotkeys_json += ",";
        hotkeys_json += "{\"id\":\"" + json_escape(hotkey.id) + "\",\"key\":\"" +
                        json_escape(narrow(hotkey.key.c_str())) + "\",\"actions\":[";
        for (size_t action_index = 0; action_index < hotkey.actions.size(); ++action_index) {
            if (action_index) hotkeys_json += ",";
            hotkeys_json += "\"" + json_escape(narrow(hotkey.actions[action_index].c_str())) + "\"";
        }
        hotkeys_json += "]}";
    }
    const std::string fields =
        "\"ServerScreenGrid\":[" + rows + "]" +
        ",\"LocalScreenName\":\"" + json_escape(narrow(local_name.c_str())) + "\"" +
        ",\"Hotkeys\":[" + hotkeys_json + "]" +
        ",\"SwitchAfterWaiting\":" + (switchWait ? "true" : "false") +
        ",\"SwitchAfterWaitingMilliseconds\":" + std::to_string(switchWaitMs) +
        ",\"SwitchOnDoubleTap\":" + (switchDouble ? "true" : "false") +
        ",\"SwitchOnDoubleTapMilliseconds\":" + std::to_string(switchDoubleMs) +
        ",\"CheckClientsEvery\":" + (checkClients ? "true" : "false") +
        ",\"CheckClientsEveryMilliseconds\":" + std::to_string(checkClientsMs) +
        ",\"UseRelativeMouseMoves\":" + (relative ? "true" : "false") +
        ",\"SynchronizeScreenSavers\":" + (screensaver ? "true" : "false") +
        ",\"DontTakeForegroundWindow\":" + (foreground ? "true" : "false") +
        ",\"IgnoreAutoConfigClients\":" + (autoConfig ? "true" : "false") +
        ",\"FileTransferEnabled\":" + (dragDrop ? "true" : "false") +
        ",\"ClipboardSharingEnabled\":" + (clipboard ? "true" : "false") +
        ",\"ClipboardSharingMaxSize\":" + std::to_string(clipSize) +
        ",\"DeadCornerTopLeft\":" + (deadTL ? "true" : "false") +
        ",\"DeadCornerTopRight\":" + (deadTR ? "true" : "false") +
        ",\"DeadCornerBottomLeft\":" + (deadBL ? "true" : "false") +
        ",\"DeadCornerBottomRight\":" + (deadBR ? "true" : "false") +
        ",\"DeadCornerSize\":" + std::to_string(deadSize);
    const std::string request = "{\"id\":7,\"command\":\"set_fields\",\"fields\":{" + fields + "},\"restart\":true}";
    const std::string response = agent_request(request);
    if (response.find("\"ok\":true") != std::string::npos) {
        set_server_status(state, L"", false);
        set_status(state, "status.applying", "msg.serverSaved", StatusTone::Muted);
        showView(state, View::Main);
    } else {
        const std::string error = extract_string(response, "error");
        const std::wstring message = error.empty() ? tr("msg.agentUnreachable") : widen(error);
        set_server_status(state, message.c_str(), true);
    }
}

void set_secure_service(AppState& state, bool enabled) {
    const std::wstring agent = application_directory() + L"\\il-agent.exe";
    if (GetFileAttributesW(agent.c_str()) == INVALID_FILE_ATTRIBUTES) {
        set_settings_status(state, tr("msg.uacFailed"), true);
        if (state.settingsUac) {
            g_applying.store(true);
            ui_checkbox_set_checked(state.settingsUac, secure_service_installed() ? 1 : 0);
            g_applying.store(false);
        }
        return;
    }
    const std::wstring directory = application_directory();
    SHELLEXECUTEINFOW info{};
    info.cbSize = sizeof(info);
    info.fMask = SEE_MASK_NOCLOSEPROCESS | SEE_MASK_NOASYNC;
    info.hwnd = state.hwnd;
    info.lpVerb = L"runas";
    info.lpFile = agent.c_str();
    info.lpParameters = enabled ? L"--install-service" : L"--uninstall-service";
    info.lpDirectory = directory.c_str();
    info.nShow = SW_HIDE;
    bool ok = ShellExecuteExW(&info) != 0;
    if (ok && info.hProcess) {
        WaitForSingleObject(info.hProcess, 30000);
        DWORD code = 1;
        GetExitCodeProcess(info.hProcess, &code);
        CloseHandle(info.hProcess);
        ok = code == 0;
    }
    if (state.settingsUac) {
        g_applying.store(true);
        ui_checkbox_set_checked(state.settingsUac, secure_service_installed() ? 1 : 0);
        g_applying.store(false);
    }
    if (!ok) set_settings_status(state, tr("msg.uacFailed"), true);
}

UiWidget buildServerView(AppState& state, UiWidget parent) {
    const auto& colors = palette::colors();
    const UiWidget shell = ui_vbox();
    ui_widget_set_expand(shell, 1);
    ui_widget_set_gap(shell, 0);
    ui_widget_add_child(parent, shell);

    const UiWidget tabBar = ui_vbox();
    ui_widget_set_padding(tabBar, 10, 8, 10, 0);
    ui_widget_add_child(shell, tabBar);
    const UiWidget tabs = row(tabBar, 14);
    const char* tabKeys[3] = {"server.title", "tab.hotkeys", "tab.advanced"};
    for (int index = 0; index < 3; ++index) {
        const UiWidget tab = label(tabs, tabKeys[index], 13, index == 0);
        ui_widget_set_cursor(tab, UI_CURSOR_POINTER);
        state.serverTabLabels[index] = tab;
        ui_widget_on_click(tab, [](UiWidget, void* data) {
            auto& app = *static_cast<AppState*>(data);
            show_server_tab(app, 0);
        }, &state);
    }
    if (state.serverTabLabels[1]) {
        ui_widget_on_click(state.serverTabLabels[1], [](UiWidget, void* data) {
            auto& app = *static_cast<AppState*>(data);
            show_server_tab(app, 1);
        }, &state);
    }
    if (state.serverTabLabels[2]) {
        ui_widget_on_click(state.serverTabLabels[2], [](UiWidget, void* data) {
            auto& app = *static_cast<AppState*>(data);
            show_server_tab(app, 2);
        }, &state);
    }

    const UiWidget scroll = ui_scroll_view();
    ui_widget_set_expand(scroll, 1);
    ui_widget_add_child(shell, scroll);
    const UiWidget centering = ui_hbox();
    ui_widget_set_padding(centering, 10, 6, 10, 6);
    ui_scroll_set_content(scroll, centering);
    const UiWidget column = ui_vbox();
    ui_widget_set_expand(column, 1);
    ui_widget_set_gap(column, 6);
    ui_widget_add_child(centering, column);

    // Page 0: screens and links (macOS parity: drag-and-drop grid)
    {
        const UiWidget page = ui_vbox();
        ui_widget_set_gap(page, 6);
        ui_widget_add_child(column, page);
        state.serverPages[0] = page;

        const UiWidget toolbar = row(page, 8);
        auto zone = [&](const char* iconSvg, const char* captionKey, const char* tipKey) {
            const UiWidget box = ui_vbox();
            ui_widget_set_size(box, 58, 46);
            auto* layout = static_cast<ui::VBoxWidget*>(ui::GetContext().handles.LookupRaw(box));
            layout->crossAlign_ = ui::LayoutAlign::Center;
            layout->mainJustify_ = ui::LayoutJustify::Center;
            surf(box, fade(colors.field, 0.38f), kFieldRadius, colors.line);
            const UiWidget icon = ui_icon_button(iconSvg, 1);
            ui_widget_set_size(icon, 20, 20);
            ui_icon_button_set_icon_padding(icon, 1.0f);
            ui_icon_button_set_hover_visual(icon, 0);
            ui_icon_button_set_icon_color(icon, colors.muted);
            ui_widget_add_child(box, icon);
            const UiWidget caption = label(box, captionKey, 10.5f);
            ui_label_set_text_color(caption, colors.muted);
            ui_widget_set_tooltip(box, tr(tipKey));
            ui_widget_set_tooltip(icon, tr(tipKey));
            ui_widget_add_child(toolbar, box);
            return box;
        };
        const UiWidget trashZone = zone(il::ico::kTrash, "srv.trash", "srv.trashTip");
        const UiWidget hint = label(toolbar, "server.hint", 11.5f);
        ui_label_set_text_color(hint, colors.muted);
        ui_label_set_wrap(hint, 1);
        ui_widget_set_expand(hint, 1);
        const UiWidget newZone = zone(il::ico::kDisp, "srv.newScreen", "srv.newScreenTip");
        ui_widget_set_drag_data(newZone, L"new-screen");
        ui_widget_set_cursor(newZone, UI_CURSOR_MOVE);
        ui_widget_on_click(newZone, grid_new_screen_click, &state);
        ui_widget_set_drop_target(trashZone, 1);
        ui_widget_on_drop(trashZone, grid_trash_drop, &state);

        for (int rowIndex = 0; rowIndex < 3; ++rowIndex) {
            const UiWidget line = row(page, 3);
            for (int columnIndex = 0; columnIndex < 5; ++columnIndex) {
                const UiWidget cell = ui_hbox();
                ui_widget_set_expand(cell, 1);
                ui_widget_set_height(cell, 44);
                auto* layout = static_cast<ui::HBoxWidget*>(ui::GetContext().handles.LookupRaw(cell));
                layout->crossAlign_ = ui::LayoutAlign::Center;
                layout->mainJustify_ = ui::LayoutJustify::Center;
                ui_widget_set_cursor(cell, UI_CURSOR_POINTER);
                ui_widget_add_child(line, cell);
                const UiWidget nameLabel = labelRaw(cell, L"", 11.5f);
                ui_widget_set_visible(nameLabel, 0);
                state.gridCells[rowIndex][columnIndex] = cell;
                state.gridLabels[rowIndex][columnIndex] = nameLabel;
                ui_widget_set_drop_target(cell, 1);
                ui_widget_on_drop(cell, grid_cell_drop, &state);
                ui_widget_on_click(cell, grid_cell_click, &state);
            }
        }

        const UiWidget editor = row(page, 6);
        state.gridEditorRow = editor;
        state.gridEditorLabel = labelRaw(editor, tr("srv.newScreen"), 11.5f);
        ui_label_set_text_color(state.gridEditorLabel, colors.muted);
        state.gridEditorInput = ui_text_input(L"");
        surf(state.gridEditorInput, fade(colors.field, 0.78f), kFieldRadius, colors.line);
        ui_widget_set_height(state.gridEditorInput, 26);
        ui_widget_set_font_size(state.gridEditorInput, kBodyFont);
        ui_widget_set_width(state.gridEditorInput, 230);
        ui_widget_add_child(editor, state.gridEditorInput);
        const UiWidget editorOk = button(editor, "btn.ok", 58);
        const UiWidget editorCancel = button(editor, "btn.cancel", 58);
        ui_widget_on_click(editorOk, [](UiWidget, void* data) { commit_grid_editor(*static_cast<AppState*>(data)); }, &state);
        ui_widget_on_click(editorCancel, [](UiWidget, void* data) { close_grid_editor(*static_cast<AppState*>(data)); }, &state);
        ui_widget_set_visible(editor, 0);

        if (state.serverGrid[1][2].empty()) state.serverGrid[1][2] = grid_local_name();
        refresh_grid(state);
    }

    // Page 1: hotkeys (InputLeap parity: hotkey list + action list)
    {
        const UiWidget page = ui_vbox();
        ui_widget_set_gap(page, 4);
        ui_widget_set_visible(page, 0);
        ui_widget_add_child(column, page);
        state.serverPages[1] = page;

        const UiWidget panels = ui_hbox();
        ui_widget_set_gap(panels, 10);
        ui_widget_add_child(page, panels);
        auto panel = [&](const char* titleKey, UiWidget& listHost, UiWidget& newBtn, UiWidget& editBtn, UiWidget& removeBtn) {
            const UiWidget box = ui_vbox();
            ui_widget_set_expand(box, 1);
            ui_widget_set_gap(box, 4);
            ui_widget_add_child(panels, box);
            label(box, titleKey, 13, true);
            const UiWidget scroll = ui_scroll_view();
            surf(scroll, fade(colors.field, 0.58f), kCardRadius, colors.line);
            ui_widget_set_height(scroll, 118);
            ui_widget_add_child(box, scroll);
            const UiWidget host = ui_vbox();
            ui_widget_set_gap(host, 2);
            ui_widget_set_padding(host, 4, 4, 4, 4);
            ui_scroll_set_content(scroll, host);
            listHost = host;
            const UiWidget buttons = row(box, 6);
            newBtn = button(buttons, "btn.new", 62);
            editBtn = button(buttons, "btn.edit", 62);
            removeBtn = button(buttons, "btn.remove", 62);
        };
        panel("tab.hotkeys", state.hotkeyListHost, state.hotkeyNewBtn, state.hotkeyEditBtn, state.hotkeyRemoveBtn);
        panel("list.actions", state.actionListHost, state.actionNewBtn, state.actionEditBtn, state.actionRemoveBtn);

        ui_widget_on_click(state.hotkeyNewBtn, [](UiWidget, void* data) { open_editor(*static_cast<AppState*>(data), 1, true); }, &state);
        ui_widget_on_click(state.hotkeyEditBtn, [](UiWidget, void* data) { open_editor(*static_cast<AppState*>(data), 1, false); }, &state);
        ui_widget_on_click(state.hotkeyRemoveBtn, [](UiWidget, void* data) { remove_selected_hotkey(*static_cast<AppState*>(data)); }, &state);
        ui_widget_on_click(state.actionNewBtn, [](UiWidget, void* data) { open_editor(*static_cast<AppState*>(data), 2, true); }, &state);
        ui_widget_on_click(state.actionEditBtn, [](UiWidget, void* data) { open_editor(*static_cast<AppState*>(data), 2, false); }, &state);
        ui_widget_on_click(state.actionRemoveBtn, [](UiWidget, void* data) { remove_selected_action(*static_cast<AppState*>(data)); }, &state);

        const UiWidget hint = label(page, "hk.hint", 11.5f);
        ui_label_set_text_color(hint, colors.muted);
        ui_label_set_wrap(hint, 1);

        const UiWidget editor = row(page, 6);
        state.editorRow = editor;
        state.editorLabel = labelRaw(editor, tr("hk.keyHint"), 11.5f);
        ui_label_set_text_color(state.editorLabel, colors.muted);
        state.editorInput = ui_text_input(L"");
        surf(state.editorInput, fade(colors.field, 0.78f), kFieldRadius, colors.line);
        ui_widget_set_height(state.editorInput, 26);
        ui_widget_set_font_size(state.editorInput, kBodyFont);
        ui_widget_set_width(state.editorInput, 230);
        ui_widget_add_child(editor, state.editorInput);
        const UiWidget editorOk = button(editor, "btn.ok", 58);
        const UiWidget editorCancel = button(editor, "btn.cancel", 58);
        ui_widget_on_click(editorOk, [](UiWidget, void* data) { confirm_editor(*static_cast<AppState*>(data)); }, &state);
        ui_widget_on_click(editorCancel, [](UiWidget, void* data) { cancel_editor(*static_cast<AppState*>(data)); }, &state);
        ui_widget_set_visible(editor, 0);
        rebuild_hotkey_lists(state);
    }

    // Page 2: advanced server settings (InputLeap parity: Switch / Options / Dead corners groups)
    {
        const UiWidget page = ui_vbox();
        ui_widget_set_gap(page, 6);
        ui_widget_set_visible(page, 0);
        ui_widget_add_child(column, page);
        state.serverPages[2] = page;

        auto groupCard = [&](const char* titleKey) {
            const UiWidget cardBox = ui_vbox();
            glassSurf(cardBox, fade(colors.card, 0.62f), kCardRadius, fade(colors.rim, 0.30f), true);
            ui_widget_set_padding_uniform(cardBox, 8);
            ui_widget_set_gap(cardBox, 4);
            ui_widget_add_child(page, cardBox);
            label(cardBox, titleKey, 12.5f, true);
            return cardBox;
        };
        auto timedRow = [&](UiWidget parent, const char* key, UiWidget& checkWidget, UiWidget& edit, const wchar_t* value) {
            const UiWidget line = row(parent, 6);
            checkWidget = check(line, key);
            ui_widget_set_width(checkWidget, 176);
            edit = ui_text_input(L"");
            surf(edit, fade(colors.field, 0.78f), kFieldRadius, colors.line);
            ui_widget_set_height(edit, 26);
            ui_widget_set_font_size(edit, kBodyFont);
            ui_widget_set_width(edit, 64);
            ui_text_input_set_text(edit, value);
            ui_widget_add_child(line, edit);
            label(line, "unit.ms", 11.5f);
        };

        const UiWidget switchCard = groupCard("adv.switchTitle");
        timedRow(switchCard, "adv.switchWait", state.advSwitchWait, state.advSwitchWaitMs, L"250");
        timedRow(switchCard, "adv.switchDouble", state.advSwitchDouble, state.advSwitchDoubleMs, L"250");
        const UiWidget switchHelp = label(switchCard, "adv.switchHelp", 11.0f);
        ui_label_set_text_color(switchHelp, colors.muted);
        ui_label_set_wrap(switchHelp, 1);

        const UiWidget optionsCard = groupCard("adv.optionsTitle");
        timedRow(optionsCard, "adv.checkClients", state.advCheckClients, state.advCheckClientsMs, L"5000");
        state.advRelative = check(optionsCard, "adv.relative");
        state.advScreensaver = check(optionsCard, "adv.screensaver");
        state.advForeground = check(optionsCard, "adv.foreground");
        state.advAutoConfig = check(optionsCard, "adv.autoConfig");
        state.advDragDrop = check(optionsCard, "adv.dragDrop");
        state.advClipboard = check(optionsCard, "adv.clipboard");
        {
            const UiWidget line = row(optionsCard, 6);
            const UiWidget labelWidget = label(line, "adv.clipboardSize", kLabelFont);
            ui_widget_set_width(labelWidget, 176);
            state.advClipboardSize = ui_text_input(L"");
            surf(state.advClipboardSize, fade(colors.field, 0.78f), kFieldRadius, colors.line);
            ui_widget_set_height(state.advClipboardSize, 26);
            ui_widget_set_font_size(state.advClipboardSize, kBodyFont);
            ui_widget_set_width(state.advClipboardSize, 110);
            ui_text_input_set_text(state.advClipboardSize, L"100000000");
            ui_widget_add_child(line, state.advClipboardSize);
        }

        const UiWidget deadCard = groupCard("adv.deadCorners");
        const UiWidget deadTop = row(deadCard, 24);
        state.advDeadTL = check(deadTop, "adv.deadTL");
        ui_widget_add_child(deadTop, ui_spacer(0));
        state.advDeadTR = check(deadTop, "adv.deadTR");
        const UiWidget deadBottom = row(deadCard, 24);
        state.advDeadBL = check(deadBottom, "adv.deadBL");
        ui_widget_add_child(deadBottom, ui_spacer(0));
        state.advDeadBR = check(deadBottom, "adv.deadBR");
        ui_widget_set_width(state.advDeadTL, 110);
        ui_widget_set_width(state.advDeadTR, 110);
        ui_widget_set_width(state.advDeadBL, 110);
        ui_widget_set_width(state.advDeadBR, 110);
        const UiWidget sizeRow = row(deadCard, 6);
        ui_widget_add_child(sizeRow, ui_spacer(0));
        label(sizeRow, "adv.cornerSize", kLabelFont);
        state.advDeadSize = ui_text_input(L"");
        surf(state.advDeadSize, fade(colors.field, 0.78f), kFieldRadius, colors.line);
        ui_widget_set_height(state.advDeadSize, 26);
        ui_widget_set_font_size(state.advDeadSize, kBodyFont);
        ui_widget_set_width(state.advDeadSize, 80);
        ui_text_input_set_text(state.advDeadSize, L"0");
        ui_widget_add_child(sizeRow, state.advDeadSize);
        ui_widget_add_child(sizeRow, ui_spacer(0));

        ui_checkbox_on_changed(state.advClipboard, [](UiWidget, int value, void* data) {
            auto& app = *static_cast<AppState*>(data);
            if (g_applying.load()) return;
            if (app.advClipboardSize) enbl(app.advClipboardSize, value != 0);
        }, &state);
    }

    const UiWidget footer = ui_vbox();
    surf(footer, fade(palette::night, 0.36f), 0.0f);
    ui_widget_set_padding(footer, 10, 4, 10, 10);
    ui_widget_add_child(shell, footer);
    const UiWidget actions = row(footer, 8);
    const UiWidget serverStatus = labelRaw(actions, L"", 11.5f);
    ui_label_set_text_color(serverStatus, colors.primary);
    ui_widget_set_visible(serverStatus, 0);
    state.serverStatus = serverStatus;
    ui_widget_add_child(actions, ui_spacer(0));
    const UiWidget cancel = button(actions, "btn.cancel", 72);
    const UiWidget ok = button(actions, "btn.ok", 72);
    ui_widget_on_click(ok, [](UiWidget, void* data) { save_server_config(*static_cast<AppState*>(data)); }, &state);
    ui_widget_on_click(cancel, [](UiWidget, void* data) { showView(*static_cast<AppState*>(data), View::Main); }, &state);
    show_server_tab(state, state.serverTab);
    return shell;
}

UiWidget buildSettingsView(AppState& state, UiWidget parent) {
    const UiWidget scroll = ui_scroll_view();
    ui_widget_set_expand(scroll, 1);
    ui_widget_add_child(parent, scroll);

    const UiWidget centering = ui_hbox();
    ui_widget_set_padding(centering, 10, 10, 10, 10);
    ui_widget_set_gap(centering, 0);
    ui_scroll_set_content(scroll, centering);

    const UiWidget left = ui_spacer(0);
    const UiWidget right = ui_spacer(0);
    const UiWidget column = ui_vbox();
    ui_widget_set_width(column, 300);
    ui_widget_set_gap(column, 10);
    ui_widget_add_child(centering, left);
    ui_widget_add_child(centering, column);
    ui_widget_add_child(centering, right);

    const UiWidget general = settingsCard(column, "view.general");
    {
        const UiWidget languageRow = settingsRow(general, "set.language");
        const wchar_t* languages[] = {tr("set.language.system"), L"English", L"简体中文"};
        const UiWidget language = ui_combobox(languages, 3);
        surf(language, fade(palette::colors().field, 0.78f), kFieldRadius, palette::colors().line);
        ui_combobox_set_selected(language, 2);
        ui_widget_set_height(language, kInputH);
        ui_widget_set_font_size(language, kBodyFont);
        ui_widget_set_expand(language, 1);
        ui_widget_add_child(languageRow, language);
        state.settingsLanguage = language;
        const UiWidget nameRow = settingsRow(general, "field.screen");
        state.settingsName = input(nameRow);
        wchar_t computerName[256]{};
        DWORD nameLength = static_cast<DWORD>(std::size(computerName));
        if (GetComputerNameW(computerName, &nameLength)) ui_text_input_set_text(state.settingsName, computerName);
        state.settingsMinTray = check(general, "check.minTray");
        state.settingsHide = check(general, "check.hideStart");
        state.settingsAutostart = check(general, "check.autostart");
        const UiWidget uacRow = row(general, 6);
        state.settingsUac = check(uacRow, "check.uac");
        ui_checkbox_set_checked(state.settingsUac, secure_service_ready() ? 1 : 0);
        enbl(state.settingsUac, 0);
        ui_widget_add_child(uacRow, ui_spacer(0));
        const UiWidget uacUpdate = button(uacRow, "btn.updateService", 78);
        ui_widget_on_click(uacUpdate, [](UiWidget, void* data) {
            set_secure_service(*static_cast<AppState*>(data), true);
        }, &state);
        state.settingsTrayVisible = check(general, "check.tray");
        ui_checkbox_set_checked(state.settingsTrayVisible, 1);
    }

    const UiWidget networking = settingsCard(column, "view.network");
    {
        const UiWidget portRow = settingsRow(networking, "set.port");
        state.settingsPort = input(portRow);
        ui_text_input_set_text(state.settingsPort, L"24800");
        const UiWidget addressRow = settingsRow(networking, "set.address");
        state.settingsAddress = input(addressRow);
        state.settingsTls = check(networking, "check.tls");
        ui_checkbox_set_checked(state.settingsTls, 1);
        state.settingsRequireCert = check(networking, "check.cert");
    }

    const UiWidget transfer = settingsCard(column, "view.transfer");
    {
        state.settingsTransfer = check(transfer, "check.transfer");
        ui_checkbox_set_checked(state.settingsTransfer, 1);
        const UiWidget folderRow = settingsRow(transfer, "set.folder");
        state.settingsFolder = input(folderRow);
        const UiWidget browse = button(folderRow, "btn.browse", 72);
        ui_widget_on_click(browse, [](UiWidget, void* data) { browse_folder(*static_cast<AppState*>(data)); }, &state);
    }

    const UiWidget logging = settingsCard(column, "view.logging");
    {
        const UiWidget levelRow = settingsRow(logging, "set.level");
        const wchar_t* levels[] = {L"Error", L"Warning", L"Note", L"Info", L"Debug", L"Debug1", L"Debug2"};
        const UiWidget level = ui_combobox(levels, 7);
        surf(level, fade(palette::colors().field, 0.78f), kFieldRadius, palette::colors().line);
        ui_combobox_set_selected(level, 3);
        ui_widget_set_height(level, kInputH);
        ui_widget_set_font_size(level, kBodyFont);
        ui_widget_set_expand(level, 1);
        ui_widget_add_child(levelRow, level);
        state.settingsLogLevel = level;
        const UiWidget logLine = row(logging, 6);
        state.settingsLogToFile = check(logLine, "check.logToFile");
        ui_widget_set_width(state.settingsLogToFile, 112);
        state.settingsLogFile = input(logLine);
        const UiWidget browse = button(logLine, "btn.browse", 64);
        state.settingsBrowseLog = browse;
        ui_widget_on_click(browse, [](UiWidget, void* data) { browse_log_file(*static_cast<AppState*>(data)); }, &state);
    }

    const UiWidget actions = row(column, 8);
    const UiWidget status = labelRaw(actions, L"", 11.5f);
    ui_label_set_text_color(status, palette::colors().primary);
    ui_widget_set_visible(status, 0);
    state.settingsStatus = status;
    ui_widget_add_child(actions, ui_spacer(0));
    const UiWidget cancel = button(actions, "btn.cancel", 72);
    const UiWidget ok = button(actions, "btn.ok", 72);
    ui_widget_on_click(ok, [](UiWidget, void* data) { save_settings_from_ui(*static_cast<AppState*>(data)); }, &state);
    ui_widget_on_click(cancel, [](UiWidget, void* data) {
        auto& app = *static_cast<AppState*>(data);
        app.settingsLoaded = false;
        apply_settings(app);
        set_settings_status(app, L"", false);
        showView(app, View::Main);
    }, &state);

    ui_checkbox_on_changed(state.settingsLogToFile, [](UiWidget, int value, void* data) {
        auto& app = *static_cast<AppState*>(data);
        if (g_applying.load()) return;
        if (app.settingsLogFile) enbl(app.settingsLogFile, value != 0);
        if (app.settingsBrowseLog) enbl(app.settingsBrowseLog, value != 0);
    }, &state);
    return scroll;
}

}  // namespace

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR args, int) {
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    HANDLE instance = CreateMutexW(nullptr, FALSE, L"Local\\InputLeapUI");
    if (instance && GetLastError() == ERROR_ALREADY_EXISTS) {
        if (HWND existing = FindWindowW(nullptr, L"InputLeap")) {
            ShowWindow(existing, SW_SHOWNORMAL);
            SetForegroundWindow(existing);
        }
        CloseHandle(instance);
        return 0;
    }
    if (ui_init() != 0) {
        if (instance) CloseHandle(instance);
        return 1;
    }

    const std::string startup_settings = read_settings_file();
    const std::string startup_language = json_value(startup_settings, "Language");
    if (startup_language == "en-US") {
        g_lang = Lang::En;
    } else if (startup_language == "zh-Hans") {
        g_lang = Lang::Zh;
    } else {
        g_lang = PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_CHINESE ? Lang::Zh : Lang::En;
    }
    const bool hide_on_startup = json_bool(startup_settings, "HideOnStartup");
    const bool hidden_arg = args && lstrcmpW(args, L"--hidden") == 0;
    const bool explicit_view = args && (lstrcmpW(args, L"--settings") == 0 || lstrcmpW(args, L"--server-config") == 0);

    UiWindowConfig config{};
    config.title = L"InputLeap";
    config.width = 520;
    config.height = 380;
    config.system_frame = 0;
    config.resizable = 1;
    config.skip_animation = 1;

    AppState state;
    state.window = ui_window_create(&config);
    if (!state.window) {
            ui_shutdown();
        return 2;
    }
    state.hwnd = static_cast<HWND>(ui_window_hwnd(state.window));
    SetWindowLongPtrW(state.hwnd, GWL_STYLE,
                      GetWindowLongPtrW(state.hwnd, GWL_STYLE) & ~WS_MAXIMIZEBOX);
    ui_window_set_default_font(state.window, L"Microsoft YaHei UI");
    ui_theme_set_accent(palette::primary);
    wndstyl(state.window);
    ui_window_set_background_mode(state.window, 1);
    useLayeredComposition(state.window);
    applyAcrylic(state.hwnd, true);
    ui_window_set_min_size(state.window, 470, 340);
    ui_window_on_close_request(state.window, [](UiWindow, void* data) -> int {
        auto& app = *static_cast<AppState*>(data);
        if (app.forceExit) return 1;
        /* 以磁盘设置为准：保存后的勾选立即对关闭按钮生效，不受内存时点影响。 */
        const std::string persisted = read_settings_file();
        const bool minimize_to_tray = json_bool(persisted, "MinimizeToTray");
        app.minimizeToTray = minimize_to_tray;
        if (minimize_to_tray) {
            ShowWindow(app.hwnd, SW_HIDE);
            return 0;
        }
        return 1;
    }, &state);
    ui_window_on_key(state.window, [](UiWindow, int vk, void* data) {
        auto& app = *static_cast<AppState*>(data);
        if (vk == VK_ESCAPE && app.view != View::Main) showView(app, View::Main);
    }, &state);

    const auto& colors = palette::colors();
    const UiWidget root = ui_vbox();
    ui_widget_set_gap(root, 0);
    ui_widget_set_bg_color(root, fade(palette::night, 0.42f));

    const UiWidget titlebar = ui_titlebar(L"");
    ui_widget_set_height(titlebar, kTitleH);
    ui_titlebar_show_icon(titlebar, 1);
    ui_titlebar_show_buttons(titlebar, 1, 0, 1);
    ui_widget_set_bg_color(titlebar, {0, 0, 0, 0});
    if (const UiWidget minb = ui_widget_find_by_id(titlebar, "_caption_min")) {
        ui_titlebar_caption_button_set_svg(minb, il::ico::kMin);
    }
    if (const UiWidget clsb = ui_widget_find_by_id(titlebar, "_caption_close")) {
        ui_titlebar_caption_button_set_svg(clsb, il::ico::kClose);
    }
    const UiWidget menuButton = titleButton(L"InputLeap", 72);
    const UiWidget helpButton = titleButton(tr("btn.help"), 44);
    register_text(helpButton, "btn.help", TextKind::Button);
    const UiWidget filler = ui_panel({0, 0, 0, 0});
    ui_widget_set_width(filler, 254);
    ui_widget_set_height(filler, kTitleH);
    ui_widget_set_drag_window(filler, 1);
    ui_titlebar_add_widget(titlebar, menuButton);
    ui_titlebar_add_widget(titlebar, helpButton);
    ui_titlebar_add_widget(titlebar, filler);
    ui_widget_add_child(root, titlebar);
    state.titleFiller = filler;
    ui_window_on_resize(state.window, [](UiWindow, int width, int, void* data) {
        auto& target = *static_cast<AppState*>(data);
        if (target.titleFiller) ui_widget_set_width(target.titleFiller, width > 266 ? width - 266 : 0);
    }, &state);

    const UiWidget body = ui_vbox();
    ui_widget_set_expand(body, 1);
    ui_widget_set_gap(body, 0);
    ui_widget_add_child(root, body);

    state.mainView = buildMainView(state, body);
    state.settingsView = buildSettingsView(state, body);
    state.serverView = buildServerView(state, body);
    ui_widget_set_visible(state.settingsView, 0);
    ui_widget_set_visible(state.serverView, 0);

    ui_widget_on_click(menuButton, [](UiWidget, void* data) { titleMenu(*static_cast<AppState*>(data)); }, &state);
    ui_widget_on_click(helpButton, [](UiWidget, void* data) { about(*static_cast<AppState*>(data)); }, &state);
    ui_widget_on_click(state.configureButton, [](UiWidget, void* data) { showView(*static_cast<AppState*>(data), View::ServerConfig); }, &state);
    ui_widget_on_click(state.reloadButton, [](UiWidget, void* data) { save_ui_settings(*static_cast<AppState*>(data), true); }, &state);
    ui_widget_on_click(state.toggleButton, [](UiWidget, void* data) {
        auto& app = *static_cast<AppState*>(data);
        save_ui_settings(app, !app.agentEnabled);
    }, &state);
    ui_checkbox_on_changed(state.serverCheck, [](UiWidget, int value, void* data) {
        auto& app = *static_cast<AppState*>(data);
        if (g_applying.load()) return;
        g_applying.store(true);
        if (value && app.clientCheck) ui_checkbox_set_checked(app.clientCheck, 0);
        if (app.configureButton) enbl(app.configureButton, value != 0);
        g_applying.store(false);
    }, &state);
    ui_checkbox_on_changed(state.clientCheck, [](UiWidget, int value, void* data) {
        auto& app = *static_cast<AppState*>(data);
        if (g_applying.load()) return;
        g_applying.store(true);
        if (value && app.serverCheck) ui_checkbox_set_checked(app.serverCheck, 0);
        if (app.configureButton) enbl(app.configureButton, value != 0);
        g_applying.store(false);
    }, &state);

    ui_window_set_root(state.window, root);
    g_app = &state;
    if (clear_legacy_autostart()) g_migrate_autostart.store(true);
    if (lstrcmpW(args, L"--self-test") != 0 && !secure_service_ready()) {
        set_secure_service(state, true);
    }
    if (lstrcmpW(args, L"--self-test") != 0) ensure_agent_started();
    start_agent_poll();
    SetTimer(state.hwnd, 1, 700, agent_timer);
    ui_window_show_immediate(state.window);
    if ((hide_on_startup || hidden_arg) && !explicit_view) {
        ShowWindow(state.hwnd, SW_HIDE);
    }

    int result = 0;
    if (lstrcmpW(args, L"--self-test") == 0) {
        result = 0;
    } else {
        if (lstrcmpW(args, L"--settings") == 0) showView(state, View::Settings);
        if (lstrcmpW(args, L"--server-config") == 0) showView(state, View::ServerConfig);
        result = ui_run();
    }
    KillTimer(state.hwnd, 1);
    g_app = nullptr;
    ui_shutdown();
    if (instance) CloseHandle(instance);
    return result;
}
