# 调研发现与决定

## 用户要求

- 详细参考 `refrences` 中三个 clone 仓库。
- 彻底重构当前 InputLeap，使用本机环境的 Swift 原生开发。
- 增加跨机器文件复制粘贴传输。
- 文件传输必须与键鼠连接隔离，不能影响正常键鼠流转。
- 新传输要求快速、可靠，可采用 QUIC，不可使用 TCP。
- 新功能实现前，先保证基础功能和底层实现方式与原版一致。
- 先制定详细计划，再按计划持续执行。
- 正式编程前建立本地 Git 仓库；每个改动单独提交以便精确回滚。
- CodeGraph 需要持续更新。

## 已确认事实

- 工作区根目录：`/Users/mac/codexproj/InputleapUltimate`。
- 当前可见主目录为 `inputleapultimate`，参考目录实际拼写为 `refrences`。
- `inputleapultimate` 当前为空目录（`du` 为 0 B），所以这不是“在现有 Swift 源码上重构”，而是需要从原版行为契约开始建立 Swift 实现；不能假称已有主源码已迁移。
- 三个参考仓库为 `refrences/input-leap`、`refrences/crosspaste-desktop`、`refrences/yank`。
- 工作区根目录本身不是 Git 仓库。
- 三个 reference 目录是独立 Git 仓库，当前分支分别显示为：crosspaste `main`、input-leap `master`、yank `master`，初查均未显示工作树改动。
- 用户已授权持续更新 CodeGraph；根目录与三个 reference 均已运行 `codegraph init -i`。
- 初始 CodeGraph 状态：主仓 0 个源码文件；InputLeap 563 文件/7,753 节点/12,148 边；CrossPaste 1,116 文件/18,969 节点/44,518 边；Yank 48 文件/1,067 节点/2,054 边。
- 本地主仓已在 `main` 建立，初始可回滚提交为 `de10cc1 chore: establish refactor baseline`。
- reference 精确提交：CrossPaste `7744cac764d0dc986a263ee42b1ab290d4a3fee9`；InputLeap `34a34fb20b93113a6b26052cb5a54f9be2327775`；Yank `56a5a73093d50dd6b81fd0735f1c8e7abd79b0ee`。
- `MEMORY.md` 未检索到本项目或三个 reference 的历史记录，本次不依赖旧记忆。

## 当前解释（待证据修正）

- “本机环境 Swift 原生”暂按 macOS 原生实现处理。
- “不使用 TCP”暂按仅约束新增文件数据面处理；否则可能与保留原版键鼠传输语义冲突。
- “底层实现一模一样”按同等 OS 事件/剪贴板语义和协议行为理解；Swift 与 C/C++ 的源码、ABI、内存布局无法字面一致。

## 技术决定

| 决定 | 理由 |
|---|---|
| 原版作为行为 oracle 保留到一致性门禁通过 | 支持同输入差分验证。 |
| 先查本地 SDK 与部署目标，再确认 QUIC API | 避免基于版本记忆设计不可编译方案。 |
| 不自造可靠 UDP | QUIC 已提供可靠流、拥塞控制和加密；自造会扩大风险。 |
| 根仓忽略 `refrences/` 与 `.codegraph/` | reference 保持各自提交历史；CodeGraph 是可再生索引。 |

## 待补证据

- 主源码目录类型、当前 Swift 完成度、构建入口与测试状态。
- 三个 reference 的 commit、license、核心架构、文件/剪贴板实现和协议细节。
- 原版 macOS 输入捕获/注入、剪贴板与网络的真实调用链。
- 本机 Xcode/Swift/macOS SDK/部署目标及 Network.framework QUIC 可用性。

## 问题与处理

| 问题 | 处理 |
|---|---|
| CodeGraph 初始未初始化 | 用户授权后已对主仓及三个 reference 完成初始化；后续提交后检查同步状态。 |
| 根目录不是 Git 仓库 | 后续分别记录各子项目状态，避免假设统一版本边界。 |

## 资源

- `/Users/mac/codexproj/InputleapUltimate/inputleapultimate`
- `/Users/mac/codexproj/InputleapUltimate/refrences/input-leap`
- `/Users/mac/codexproj/InputleapUltimate/refrences/crosspaste-desktop`
- `/Users/mac/codexproj/InputleapUltimate/refrences/yank`
