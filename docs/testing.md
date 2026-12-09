# 测试与验收

## 1. 命令

### macOS

```sh
cd inputleapultimate
swift test
CONFIGURATION=release ./build-app.sh   # 签名并安装到 /Applications，清理仓库构建产物
```

构建脚本会先退出运行中的旧实例；需要固定本机签名身份，见 README。

### Windows

```powershell
dotnet test InputLeap.Windows.sln -c Release
dotnet publish src/InputLeap.WinUI/InputLeap.WinUI.csproj -c Release -o ./publish
InputLeap.Service.exe --self-test
```

平台相关测试（输入钩子、OLE、SendInput、DPI）必须在 Windows 上执行；macOS 只能覆盖协议/Core 子集。

### wire fixture

```sh
cmake -S tools/wire-oracle -B /tmp/il-wire \
  -DCMAKE_BUILD_TYPE=Debug -DCMAKE_OSX_SYSROOT="$(xcrun --show-sdk-path)"
cmake --build /tmp/il-wire --parallel 4
ctest --test-dir /tmp/il-wire --output-on-failure
```

`tools/wire-oracle` 只用于维护 `fixtures/control-wire.txt`，不参与产品构建。

## 2. 自动化覆盖

| 端 | 套件 | 覆盖 |
|---|---|---|
| Swift | `WireOracleTests` | 31 条控制帧 fixture 逐字节往返 |
| Swift | `ClipboardPayloadTests` / `FileClipboardProtocolTests` | 文本/图片/ILFC 编码、1.7 兼容、未知格式、畸形负载 |
| Swift | `CoreTests` | 握手、多客户端、保活、畸形帧断开、DSOP、屏幕网格路由、TLS 指纹 |
| Swift | `QUICTests` | 回环传输、SHA-256、取消、idle、限速、缓存目录、边界 |
| Swift | `LazyFilePasteCoordinatorTests` | 请求一次、取消唤醒、主线程响应、完成后释放 |
| Swift | `AppModelTests` | 启停、权限、TLS 信任、剪贴板路由 |
| Swift | `PlatformTests` | 键位映射、滚轮、粘贴板、ZIP 安全、网卡地址 |
| C# | `InputLeap.Protocol.Tests` | 控制消息、fixture、剪贴板、文件剪贴板、未知消息 |
| C# | `InputLeap.Core.Tests` | 控制会话、TLS、重连、QUIC、屏幕路由、设置校验、延迟协调器 |
| C# | `InputLeap.Windows.Tests` | 输入生命周期、键位、回声抑制、OLE 延迟对象、文件缓存/清理、ZIP、DPI、监听器 |

## 3. macOS 窗口/托盘

| 步骤 | 操作 | 通过标准 |
|---|---|---|
| T1 | 启动 `/Applications/InputLeap.app` | Dock 有图标、菜单栏有鼠标图标、主窗口可见 |
| T2 | 点击主窗口左上角 X | Dock 图标消失；应用仍在运行；菜单栏图标仍在 |
| T3 | 托盘菜单“显示” | Dock 图标与主窗口恢复 |
| T4 | 托盘菜单“隐藏” | 与 T2 相同 |

TCC 校验：替换安装后签名 designated requirement 必须保持 `identifier "org.input-leap.InputLeapUltimate" and certificate root = H"…"` 不变；否则辅助功能授权会失效。

## 4. 手工验收（Windows ↔ macOS）

> 在支持 Markdown 预览的编辑器中可直接勾选；勾选状态不会写回文件，需要留存时把 `<input type="checkbox">` 改为 `<input type="checkbox" checked>`。

| ID | 场景 | 操作 | 通过标准 |
|---|---|---|---|
| P0 | 连接/输入 | Windows 显示 Ready；Mac→Windows 移动鼠标并输入字符 | 连接正常、无明显延迟 |
| W1 | Win→Mac 文本 | Windows 复制文本 → Mac 粘贴 | 中英/Emoji/换行一致 |
| W2 | Win→Mac 图片 | Windows 复制 PNG → Mac 粘贴 | 图片正确、服务不卡顿 |
| W3 | Win→Mac 单文件 | Windows 复制单文件 → Finder 粘贴 | 文件名/大小/内容一致 |
| W4 | Win→Mac 文件夹 | Windows 复制文件夹 A → Finder 粘贴 | 层级/中文名/内容一致 |
| W5 | 覆盖/竞态 | 复制文件不粘贴，立即复制 PNG → Mac 粘贴 | 只得到 PNG，无旧文件、无卡死 |
| W6 | 回归 | 文件夹粘贴成功后立即复制 PNG → Mac 粘贴 | PNG 正常，Mac 服务与跨屏输入保持响应 |
| W7 | 并发传输 | 大文件夹传输中，Windows 复制 PNG → Mac 粘贴 | Mac 不卡死；原传输完成或明确中止 |
| W8 | 覆盖/串包 | 复制文件夹 A 不粘贴，再复制 B → Mac 粘贴 | 只出现 B，无 A 残留 |
| M1 | Mac→Win 文本 | Mac 复制文本 → Windows 粘贴 | 完全一致 |
| M2 | Mac→Win 图片 | Mac 复制 PNG → Windows 粘贴 | 图片正确 |
| M3 | Mac→Win 单文件 | Mac 复制单文件 → Explorer 粘贴 | 文件名/大小/内容一致 |
| M4 | Mac→Win 嵌套文件夹 | Mac 复制嵌套文件夹 → Explorer 粘贴 | 层级与内容一致 |
| R1 | 重连 | Mac Stop → Start，Windows 恢复 Ready 后重复 W1/W2 | 自动恢复，文本与图片正常 |
| S1 | 稳定性 | 连续 10 轮：文件夹粘贴→立即复制 PNG→复制文本；期间持续跨屏输入 | 无卡死/断连/旧文件复现/延迟累积 |

重点：W5/W7/W8 验证“未粘贴即被新复制覆盖”和“传输中插入新复制”的竞态；W6 是历史卡死的精确回归项；S1 观察延迟是否随轮次累积。

## 5. 验收证据

每次实机验收记录：

- 双端提交号与产物版本；
- 两端局域网地址、连接角色；
- 自动化测试总数与结果、Release 构建结果；
- 文件/文件夹传输的 SHA-256、控制/QUIC 日志关键行；
- 失败项的复现步骤与修复提交（同步更新 [status.md](status.md)）。
