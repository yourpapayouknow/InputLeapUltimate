# 跨屏协同（Windows ↔ Mac）测试用例

> 生成日期：2026-08-10
> 目的：验证跨屏协同工具在双向剪贴板（文本 / 图片）、文件与文件夹复制粘贴，以及异常、边界与稳定性场景下的表现。

## 用例总表

> 勾选方式：在 VS Code 中点击右上角的 **「打开预览」(⌘+⇧+V)** 打开 Markdown 预览，即可直接点击左侧复选框打勾。
> 注意：预览中的勾选状态不会自动保存回源文件，重新打开预览会重置；如需长期留存结果，请在源文件里把 `<input type="checkbox">` 改为 `<input type="checkbox" checked>`。

| ID | ☑ 勾选 | 类别 | 你的操作 | 通过标准 | 备注 |
|----|--------|------|----------|----------|------|
| P0 | <input type="checkbox"> | 基础 / 连接 | 等 Windows 显示 Ready；Mac→Windows 移动鼠标并在测试编辑器输入字符 | 连接正常，输入无明显延迟 | 前置冒烟 |
| W1 | <input type="checkbox"> | Windows → Mac（文本） | Windows 复制测试文本 → Mac 文本编辑器粘贴 | 中英、Emoji、换行完全一致 | |
| W2 | <input type="checkbox"> | Windows → Mac（图片） | Windows 复制 PNG → Mac 粘贴 | 图片正确，服务无卡顿 | |
| W3 | <input type="checkbox"> | Windows → Mac（单文件） | Windows 复制单文件 → Mac Finder 粘贴 | 文件名、大小、内容一致 | |
| W4 | <input type="checkbox"> | Windows → Mac（文件夹） | Windows 复制文件夹 A → Mac Finder 粘贴 | 层级、中文名、文件内容一致 | |
| W5 | <input type="checkbox"> | Windows → Mac（覆盖/竞态） | Windows 复制单文件但不粘贴，立即改复制 PNG → Mac 粘贴 | 只得到 PNG，无旧文件、无卡死 | |
| W6 | <input type="checkbox"> | Windows → Mac（回归） | Windows 复制文件夹 A → Mac 成功粘贴；完成后立即复制 PNG → Mac 粘贴 | PNG 正常，Mac 服务及跨屏输入保持响应 | **本次 BUG 精确回归项** |
| W7 | <input type="checkbox"> | Windows → Mac（并发传输） | Windows 复制大文件夹 → Mac 开始粘贴；传输未完成时在 Windows 复制 PNG | Mac 不得卡死；原传输正常完成或明确中止，随后 PNG 可正常粘贴 | |
| W8 | <input type="checkbox"> | Windows → Mac（覆盖/串包） | Windows 复制文件夹 A，不粘贴；随后复制文件夹 B → Mac 粘贴 | 只出现 B，无 A 的残留或串包 | |
| M1 | <input type="checkbox"> | Mac → Windows（文本） | Mac 复制测试文本 → Windows 粘贴 | 内容完全一致 | |
| M2 | <input type="checkbox"> | Mac → Windows（图片） | Mac 复制 PNG → Windows 粘贴 | 图片正确 | |
| M3 | <input type="checkbox"> | Mac → Windows（单文件） | Mac 复制单文件 → Windows Explorer 粘贴 | 文件名、大小、内容一致 | |
| M4 | <input type="checkbox"> | Mac → Windows（嵌套文件夹） | Mac 复制嵌套文件夹 → Windows Explorer 粘贴 | 目录层级及内容一致 | |
| R1 | <input type="checkbox"> | 恢复 / 重连 | Mac 手动 Stop → Start，等待 Windows 恢复 Ready，再重复 W1、W2 | 自动恢复，文本和图片均正常 | |
| S1 | <input type="checkbox"> | 稳定性 / 压力 | 连续执行 10 轮：文件夹粘贴成功 → 立即复制 PNG → 再复制文本；期间持续跨屏移动和输入 | 无卡死、断连、旧文件复现或输入延迟累积 | |

## 维度速览

- **连接与输入（P0）**：确认链路就绪、跨屏鼠标与键盘输入低延迟。
- **Windows → Mac（W1–W8）**：覆盖文本、图片、单文件、文件夹，以及覆盖、并发、串包等边界。
- **Mac → Windows（M1–M4）**：反向验证文本、图片、单文件、嵌套文件夹。
- **恢复（R1）**：服务重启后自动恢复能力。
- **稳定性（S1）**：混合高频操作下的系统健壮性。

## 重点关注

- **W6（回归项）**：先完成一次文件夹粘贴，再立即复制 PNG 粘贴，需确认 Mac 端服务与跨屏输入不因前一次传输而失响应——这是本次 BUG 的精确回归点。
- **W5 / W7 / W8**：重点考察“复制后未粘贴即被新的复制覆盖”以及“传输进行中插入新复制”的竞态处理，要求既不串包也不卡死。
- **S1**：累计 10 轮混合操作，关注延迟是否随轮次累积、是否出现断连或旧文件复现。
