# InputLeapUltimate Swift 原生重构计划

## 目标

以 `refrences/input-leap` 的行为与协议为基准，结合 `refrences/crosspaste-desktop` 和 `refrences/yank` 的文件/剪贴板实现经验，把当前 `inputleapultimate` 重构为本机 macOS 的 Swift 原生应用；先通过可执行的一致性门禁证明键鼠、剪贴板、连接与系统交互保持原版语义，再加入完全独立于键鼠链路、非 TCP 的 QUIC 文件复制粘贴通道。

## 当前阶段

阶段 10 已完成：`bugunfix.md` 中需要修改的缺陷均已逐项验证并独立提交；BUG-07 经实测与原版对照判定无需修改。

## 约束与验收定义

- 目标平台先限定为当前 macOS 本机；跨平台对端兼容范围在阶段 1 从现有代码确定，不预造抽象。
- “原版一致”指可观察行为、线协议状态机、时序、错误语义与所用 macOS 底层 API/事件语义一致；Swift 重写不可能做到源码、ABI 或内存布局逐字一致。
- 在阶段 5 的兼容门禁全部通过前，不实现文件传输业务功能。
- 键鼠控制面和文件数据面必须使用独立连接、端口、队列、任务与背压；文件拥塞/失败不得阻塞键鼠事件。
- 新增文件数据面不得使用 TCP；默认候选为 Network.framework 的 QUIC over UDP，并以本机 SDK 能力与部署目标实测为准。
- 不在审计完成前删除 C/C++ 原实现；采用可对照、可回滚的纵向迁移切片。
- 正式编程前必须建立工作区根目录本地 Git 仓库；reference 三仓保持独立、只读，不混入主仓历史。
- 每个最小且已验证的逻辑改动立即单独提交；测试失败或未验证状态不提交。
- CodeGraph 在基线建立后初始化，并在每次源码提交后确认索引已同步。

## 阶段

### 阶段 1：仓库、构建与行为基线审计

- [x] 初始化根 Git、排除 reference/generated data，并提交可回滚初始快照。
- [x] 初始化根目录及三个 reference 的 CodeGraph，记录初始状态并建立提交后的同步检查流程。
- [x] 识别 `inputleapultimate` 当前源码、构建入口、部署目标与未提交改动。
- [x] 记录三个 reference 仓库的 commit、许可、构建方式、架构边界和可复用测试资产。
- [x] 建立原版 InputLeap 的干净构建/测试基线并保存日志。
- [x] 列出 macOS 权限、签名、Accessibility、Input Monitoring、剪贴板与网络前置条件。
- [x] 建立功能矩阵：客户端/服务端、连接、认证、屏幕切换、鼠标、键盘、热键、剪贴板、睡眠唤醒、错误恢复。
- [x] 产出三仓映射表：原版语义来源、CrossPaste 可借鉴机制、Yank 可借鉴机制、Swift 落点。
- **验证：** 每项需求都有源码/测试证据；原版可构建测试结果可复现；未知项明确列出而非猜测。
- **状态：** 已完成

### 阶段 2：原版端到端流与协议契约固化

- [x] 追踪服务端捕获事件到客户端注入事件的完整调用链。
- [x] 追踪连接建立、协议协商、加密/认证、保活、断线重连和错误路径。
- [x] 追踪文本/富文本/图片剪贴板所有权、序列化、分块与平台适配路径。
- [x] 把消息类型、字段编码、字节序、顺序、超时、状态转换整理成协议契约。
- [x] 从原版测试和抓包生成 golden fixtures/黑盒场景，覆盖正常路径与关键边界。
- **验证：** 契约测试能对原版二进制通过，并能检测字段、顺序或时序偏差。
- **状态：** 已完成

### 阶段 3：最小 Swift 原生骨架与 macOS 平台层

- [ ] 选择仓库已有 Swift 工程/Swift Package 结构；若已有结构可用则不另建框架。
- [ ] 建立最小应用生命周期、配置读取、日志和可测试核心 target。
- [ ] 以 AppKit/CoreGraphics/IOKit/UniformTypeIdentifiers/Pasteboard 等原生 API 对齐原版 macOS 平台实现。
- [ ] 保留权限检测与引导，但不添加未请求的设置/UI。
- [ ] 为每个非平凡迁移切片留下一个最小可运行测试。
- **验证：** 当前 macOS SDK 下零警告构建；平台自测覆盖输入捕获/注入及剪贴板基本往返。
- **状态：** 进行中

### 阶段 4：基础功能纵向迁移

- [ ] 按“连接与握手 → 鼠标 → 键盘 → 屏幕切换 → 剪贴板 → 重连/生命周期”逐条迁移。
- [x] 按“连接与握手 → 鼠标 → 键盘 → 屏幕切换 → 剪贴板 → 重连/生命周期”逐条迁移。
- [x] 每一切片先跑原版 golden/黑盒测试，再实现 Swift，再做差分验证。
- [x] 仅在一个能力通过后切换该能力；不做一次性大爆炸替换。
- [x] 清理仅由本次迁移造成的孤儿代码和依赖，不顺手重构无关区域。
- **验证：** 每个切片与原版在消息字节、状态转换和用户可观察结果上匹配。
- **状态：** 已完成

### 阶段 5：原版一致性门禁

- [x] 全量单元、集成、协议 golden 与端到端双机测试通过。
- [x] 对键鼠高频输入、长时间空闲、睡眠唤醒、网络抖动、剪贴板大对象做回归。
- [x] 对 CPU、内存、输入延迟和断线恢复与原版做对照，记录允许偏差。
- [x] 确认没有文件传输代码混入键鼠链路。
- **验证：** 功能矩阵无未通过项；任何有意差异都必须得到用户明确接受。只有此阶段完成才允许进入阶段 6。
- **状态：** 已完成

### 阶段 6：独立 QUIC 文件复制粘贴通道

- [x] 从 CrossPaste/Yank 提取最小必要的文件剪贴板 UX、元数据和安全边界，不复制其无关架构。
- [x] 用 Network.framework QUIC 建立独立 listener/connection、独立身份认证与配对绑定。
- [x] 定义最小协议：offer/accept/reject、文件清单、相对路径、大小、mtime、内容流、取消、完成、错误。
- [x] 使用 QUIC stream 实现可靠有序分块；每文件或有限并发流，避免自造可靠 UDP。
- [x] 实现临时文件、原子落盘、路径穿越防护、符号链接策略、空间检查、取消清理与完整性校验。
- [x] 对文件剪贴板使用延迟拉取/明确接收语义，以实际 reference 行为为准。
- [x] 验证数据面连接/队列/优先级与键鼠控制面完全隔离。
- **验证：** 0 B、小文件、多文件、目录、大文件、中断续传策略、校验失败、磁盘不足、拒绝与取消均有端到端结果；在文件压测时键鼠延迟不显著退化；网络检查证明文件数据未走 TCP。
- **状态：** 已完成

### 阶段 7：发布级验证与交付

- [x] 在至少两台机器/两个进程角色上执行完整回归与文件压力测试。
- [x] 验证签名、沙箱/权限、首次启动、升级和日志脱敏。
- [x] 更新最小必要构建、运行、配对、诊断文档。
- [x] 汇总变更、已知限制、性能数据和复现命令。
- **验证：** 干净 checkout 可按文档构建；验收矩阵与测试证据齐全。
- **状态：** 已完成

### 阶段 8：macOS 原生 UI 与原版运行时对齐

- [x] 确认本机原版为 3.0.2-release，并用精确 `v3.0.2` Qt `.ui`/槽函数记录主窗口、菜单与可达对话框；原版 Qt AX 读取超时已留证。
- [x] 启动 Swift 原生版本，以相同窗口和操作路径做逐项差分。
- [x] 用现有 AppKit/SwiftUI 结构做最小根因修复，不改无关网络与文件传输逻辑。
- [x] 构建并运行现有测试；重新启动正式 `.app`，截图与操作复核关键路径。
- **验证：** 主窗口与本轮可达的原版窗口在结构、尺寸、布局、控件状态和主要操作结果上无明显差异；构建与现有测试通过。
- **状态：** 已完成

### 阶段 9：`bugunfix.md` 实现核验

- [x] 逐项映射 BUG-01 至 BUG-08 到当前符号、调用链与测试。
- [x] 判定每项为仍需修、已修、误报/过期或需运行证据，并记录严重度。
- [x] 运行最小相关测试或静态检查验证结论，不修改产品源码。
- [x] 汇总建议的最小修复顺序与证据位置。
- **验证：** 每条结论均有当前源码、调用链或可复现测试依据；没有依据的项目明确标为待实测。
- **状态：** 已完成

### 阶段 10：缺陷逐项修复与可回滚提交

- [x] 固化审计与修复计划基线。
- [x] BUG-05：拒绝奇数字节 UTF-16 clipboard payload。
- [x] BUG-08：解析并应用 DSOP 选项。
- [x] BUG-03：实现 keep-alive 死亡窗口与客户端重连。
- [x] BUG-04：隔离服务端连接与 packet filter 状态。
- [x] BUG-06：把 Accessibility 权限门禁接入 App 状态。
- [x] BUG-01：文件发送与校验全程流式处理。
- [x] QUIC 边界：限制消息/offset/大小并保证临时文件清理。
- [x] BUG-02：为 QUIC 数据面加入不可绕过的对端认证。
- [x] 控制通道 TLS：复用原版 PEM/指纹信任数据、首次指纹确认启用真实 TLS，并让锁图标只反映实际安全状态。
- [x] 全量构建测试、CodeGraph 同步及提交清单复核。
- **验证：** 每个勾选项对应一个独立 Git 提交；提交前相关回归与全量 Swift tests 通过；最终工作树仅保留明确属于用户的改动。
- **状态：** 已完成

## 关键问题

1. `inputleapultimate` 当前是空壳、部分 Swift 移植还是可运行产品？
2. 三个 reference 的精确 commit、许可和目标行为分别是什么？
3. “不使用 TCP”是否仅指新增文件数据面？当前按此解释执行。
4. 原版键鼠通道在当前版本使用何种传输、TLS 与消息协议？
5. 当前 macOS 部署目标是否支持 Network.framework QUIC 所需 API？
6. 文件粘贴的接收 UX、覆盖策略、目录/符号链接语义应以哪个 reference 为准？
7. 跨机器对端是否也只要求 macOS Swift 客户端，还是必须兼容原 InputLeap 其他平台？

## 已做决定

| 决定 | 理由 |
|---|---|
| 先基线与契约，再迁移，再加文件传输 | 这是“新功能前基础功能一致”的可验证实现，而不是口头保证。 |
| 使用纵向切片替代一次性重写 | 每步能和原版差分测试，失败面和回滚成本最小。 |
| 文件通道默认评估 Network.framework QUIC | Apple 原生、基于 UDP、可靠流与拥塞控制由系统实现，无需自造协议栈。 |
| 文件与键鼠使用独立连接和资源域 | 避免大文件流量、背压或错误影响交互延迟。 |
| 暂不删除原实现 | 它是协议与行为 oracle，阶段 5 前删除会失去对照证据。 |
| 一项已验证逻辑改动对应一个 Git 提交 | 将回滚半径限制在单一行为变化。 |
| reference 仓库不纳入主仓 | 保持来源版本、许可和证据边界清晰，避免嵌套仓库被误提交。 |

## 错误记录

| 错误 | 次数 | 处理 |
|---|---:|---|
| 项目根目录未初始化 CodeGraph | 1 | 用户已授权持续更新；根目录及三个 reference 均已初始化。 |
| 项目根目录不是 Git 仓库 | 1 | 分别检查子目录；reference 仓库均为独立 Git 仓库，主源码边界待确认。 |
| 本机缺少 CMake，InputLeap 子模块未初始化 | 1 | 已安装 CMake 4.4/Qt 6.11 并检出仓库锁定子模块；进入原版构建测试。 |
| 原版 build 链接时报 `library 'c++' not found` | 1 | 已证明空 `CMAKE_OSX_SYSROOT` 破坏 link line；重新 configure 时显式传 Xcode SDK path。 |
| `InputLeap_MacOS` bundle 的 Qt rpath 解析失败 | 1 | 核心和测试二进制已完成；将打包兼容作为独立问题，基线阶段先运行测试。 |
| CTest 中 unit/integration 未全过 | 1 | GUI tests 已过；下一步用 brief/filter 单独定位 unit，检查 clipboard/HID 失败所需权限与系统行为。 |
| unit 固定 SSL fingerprint 向量 2 项失败 | 1 | 已确认其余 126 项通过；记录当前 OpenSSL 3.6 输出，后续契约区分格式语义与旧伪随机 fixture。 |
| HID integration 3 项失败 | 1 | TCC preflight 明确 listen/post 都为 false；保留失败，需用户在原版 GUI 授权后做真机门禁。 |
| macOS clipboard add/get 2 项失败 | 1 | Carbon Pasteboard 同步 error 2 且 converter 无法匹配；Swift 改用 NSPasteboard/UTType 保留行为语义。 |
| Computer Use 读取原版 Qt 窗口连续超时 | 3 | 原版进程和应用包均正常；停止重复调用，改用固定原版源码中的 Qt `.ui` 与槽函数作布局/操作 oracle，并在可用目标上做截图复核。 |
| 第一轮 Swift build 未通过 | 1 | 新 App/主窗口已切到 model 型初始化，而三个旧对话框尚未同步；另有 NSViewRepresentable action actor 隔离和 `.function` 弃用警告。下一步同步对话框、标注 MainActor，并改用 AppKit function-key KeyEquivalent。 |
| 修复版首次 Computer Use 复核长时间无返回 | 1 | `.app` 已确认正常运行且无 crash；停止该悬挂调用，下一次改用已注册的新 bundle id 并先取增量状态。 |
| 修复版第二次 Computer Use 仍悬挂 | 2 | `sample` 证实主线程阻塞在 `NSHost.addresses` 的 DNS resolution；改用 `getifaddrs` 枚举本地数值地址并加入最小平台测试。 |
| 刷新临时 `.app` 的清理命令被拒绝 | 1 | 命令含 `rm -rf`，未执行任何步骤；不再原地清理，改建全新唯一 bundle 进行复核。 |
| `swift package describe` 在仓库根目录找不到 manifest | 1 | Swift 包位于 `inputleapultimate/`；改到该子目录执行，不重复根目录调用。 |
| `jq` 对 package describe 依赖结构假设错误 | 1 | 当前 schema 的 `target_dependencies` 含字符串而非统一对象；该辅助检查非必要，改用 Swift build/test 与 manifest diff 作为证据。 |
| planning `check-complete.sh` 报 0/0 phases | 1 | 现有计划使用中文阶段标题，不符合脚本的英文模板解析格式；阶段 9 的勾选与状态已人工核对，不重复运行。 |
| Swift 6 拒绝直接读取 `kAXTrustedCheckOptionPrompt` | 1 | 该旧 C 全局缺少并发标注；改为 `@preconcurrency import ApplicationServices` 后重新构建，不使用不安全并发逃逸。 |
| QUIC TLS-PSK 回环连接未进入 ready | 1 | 停止悬挂测试；确认该平台的 QUIC 只支持 TLS-PKI，删除未提交的 PSK 尝试并改用双向证书身份与指纹固定。 |
| QUIC mTLS 首轮编译暴露 Security 桥接与测试 throws 标注错误 | 1 | 对 `sec_trust_copy_ref` 使用 retained bridge，并给抛错测试补齐 `throws`；定向与全量测试随后通过。 |
| 控制 TLS 身份首轮尝试无法从默认钥匙串合成 `SecIdentity` | 1 | 未保留测试导入项；改为独立临时钥匙串加载原版 PEM，连接生命周期内持有，退出时删除。 |
| 控制 TLS 首轮编译拒绝共享 raw pointer 并提示 CF cast | 1 | 将 Security 符号解析封装为 Sendable C 函数指针静态值，并使用类型检查后的 `unsafeDowncast`；Release 零警告。 |
| AppModel 首次信任集成测试缺少 Core module import | 1 | 补齐测试 target 的 `@testable import InputLeapCore`，未改产品实现；定向与全量测试通过。 |

## 备注

- 每完成一个阶段更新本文件、`findings.md` 和 `progress.md`。
- 每次架构决定前重读本计划；每两次检索后把证据写入 `findings.md`。
- 任何无法通过测试证明的“一模一样”都标为未验证，不以推测结案。
