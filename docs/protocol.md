# 线协议规格

本文件只描述本仓库两端实际使用的 wire 行为。Swift 与 C# 实现必须逐字节一致。

## 1. 传输与帧

| 项目 | 值 |
|---|---|
| 控制通道 | TCP `24800`，可选 TLS（默认开） |
| 帧 | `u32 big-endian payloadLength` + payload |
| 控制 payload 上限 | 4 MiB |
| 字符串/列表上限 | 1 MiB |
| 文件数据通道 | QUIC/UDP `24801`，ALPN `inputleap-file` |
| QUIC 帧 | `u32 big-endian jsonLength` + JSON |
| QUIC 单消息上限 | 1 MiB |

- 长度字段均无符号大端；读取必须循环到精确字节数，遇 0 字节视为断流。
- `payloadLength == 0` 不是合法消息；所有消息至少 4 字节 code。
- 超过上限、未知 code、解析失败：关闭对应连接，不保留半初始化状态。

## 2. 握手与状态机

```
Server                              Client
  ── Barrier(1,8) ───────────────>      hello
  <──────────── Barrier(minor,name) ──  hello-back
  ── QINF ───────────────────────>      query-info
  <──────────── DINF(w,h,...) ────────  info
  ── CIAK + DSOP ────────────────>      options
                                        ready
```

- `Barrier` 为 6 字节 ASCII 前缀（`42 61 72 72 69 65 72`），后接 `u16 major, u16 minor`；hello-back 再追加 `string name`。
- major 必须为 `1`；协商 minor 取双方较小值，当前实现上限 `1.8`。
- `DSOP` 选项为 `(id,value)` 对列表；已定义：

| id | ASCII | 含义 |
|---|---|---|
| `0x48415254` | `HART` | 心跳周期（毫秒，>0 生效） |
| `0x434C5053` | `CLPS` | 剪贴板开关（0 关闭） |
| `0x434C535A` | `CLSZ` | 剪贴板字节上限（0 关闭） |

- 原生实现只发送 `HART`；`CLPS/CLSZ` 解析并生效，但当前不参与发送端协商。
- 应用 `DSOP` 后进入 `ready`。状态路径只有 `disconnected → connecting → handshaking → ready`。
- `CALV`：保留心跳。macOS Server 每 1 秒发送一次，客户端 3 秒无数据即被移除；客户端收到后回 `CALV` + `CNOP`。Windows Server 当前不发 `CALV`（见 [status.md](status.md)）。
- 断线重连：固定 1 秒；重连前必须取消旧连接、旧定时器与旧 half-open 状态。

## 3. 消息表

| code | 字段（除 code 外） | 说明 |
|---|---|---|
| `CNOP` / `CBYE` / `COUT` / `CROP` / `CIAK` / `QINF` / `CALV` | — | 空消息 |
| `CINN` | `u16 x, u16 y, u32 seq, u16 mask` | 进入远端屏幕；seq 递增 |
| `CCLP` | `u8 id, u32 seq` | 剪贴板所有权；当前不发送 |
| `CSEC` | `u8 on` | 屏保状态；当前不发送 |
| `DKDN` | `u16 key, u16 mask, u16 button` | 按键按下 |
| `DKRP` | `u16 key, u16 mask, u16 count, u16 button` | 按键重复 |
| `DKUP` | `u16 key, u16 mask, u16 button` | 按键抬起 |
| `DMDN` / `DMUP` | `u8 button` | 1 左、2 右、3 中、4/5 扩展键 |
| `DMMV` | `u16 x, u16 y` | 绝对移动 |
| `DMRM` | `i16 dx, i16 dy` | 相对移动 |
| `DMWM` | `i16 xDelta, i16 yDelta` | 滚轮 |
| `DCLP` | `u8 id, u32 seq, u8 mark, bytes data` | 剪贴板快照（见 §4） |
| `DINF` | `u16 x,y,w,h,warp,mx,my` | 客户端屏幕信息 |
| `DSOP` | `u32 count, u32[count]` | 选项对列表 |
| `DFCB` | `bytes json` | 文件剪贴板 offer/request/cancel（≥1.7） |
| `DFTR` | `u8 mark, bytes data` | 旧文件流；仅解码，不发送 |
| `DDRG` | `u16 fileCount, bytes data` | 旧拖拽元数据；仅解码，不发送 |
| `EICV` | `u16 major, u16 minor` | 版本不兼容 |
| `EBSY` / `EUNK` / `EBAD` | — | busy / unknown / protocol error |

`string`/`bytes` 均为 `u32` 长度 + 内容。`CCLP/CSEC/DFTR/DDRG` 保留识别能力，新功能不得使用。

### 键位与修饰键

- 字母 KeyID 为小写 ASCII（`a`–`z`），数字为 ASCII；特殊键使用 `0xEFxx` 区段。
- 修饰键 mask（原生双端统一）：

| bit | 含义 |
|---|---|
| `0x0001` | Caps Lock |
| `0x0002` | Shift |
| `0x0004` | Control |
| `0x0008` | Alt / Option |
| `0x0010` | Command / Super |

- 键盘注入必须先按 `mask` 同步修饰键状态；`COUT` 离开远端时释放所有已按下修饰键。
- 鼠标/滚轮/按键事件携带当前 mask，避免拖拽过程中丢失 Shift/Cmd 等状态。

## 4. 剪贴板快照（DCLP）

payload：

```
formatCount: u32
repeat formatCount:
  format:  u32
  bytes:   u32 length + data
```

| format | 内容 | 版本 |
|---|---|---|
| `0` | UTF-8 文本 | 所有 |
| `2` | BMP DIB 像素数据（无 14-byte 文件头） | 1.8 图片 |
| `3` | PNG（1.8） / 历史 UTF-8 文本（仅 1.7 兼容） | 见版本矩阵 |
| `0x494C4643` (`ILFC`) | `FileClipboardMessage.offer` JSON | 1.8 |

未知 format 必须按长度跳过；不得因未知格式丢弃整个快照。

### 版本降级矩阵

| 协商 minor | 文本 | 图片 | 文件 offer |
|---|---|---|---|
| ≥ 8 | format `0` | format `2`/`3` | 同一 DCLP 内 `0` + `ILFC`（原子） |
| = 7 | format `3`（历史） | 不发 | 独立 `DFCB` offer |
| ≤ 6 | format `0` | 不发 | 降级为文本（Windows 发路径列表；macOS 发附带文本） |

图片与文本可同快照共存；接收端优先应用文件 offer，其次图片，最后文本。

## 5. 文件剪贴板（DFCB）

JSON，版本 `1`，编码后 ≤ 256 KiB：

```json
{"version":1,"type":"offer","offerID":"<uuid>","items":[
  {"id":"<uuid>","name":"a.txt","kind":"file","size":123,"modifiedAtMilliseconds":1700000000000},
  {"id":"<uuid>","name":"dir","kind":"directory","size":0,"archiveFormat":"zip"}
]}
```

```json
{"version":1,"type":"request","offerID":"<uuid>","itemIDs":["<uuid>"]}
{"version":1,"type":"cancel","offerID":"<uuid>","itemIDs":["<uuid>"]}
```

- `items` 1–256 项且 ID 唯一；`itemIDs` 1–256 项且唯一。
- 名称不得为空、`.`、`..`，不得含 `/`、`\`、NUL；UTF-8 长度 ≤ 1024。
- `kind=directory` 必须且只能带 `archiveFormat="zip"`；普通文件必须不带。
- 未知版本/类型/字段组合：拒绝。
- 仅协商 minor ≥ 1.7 时发送/接受 DFCB。

### 延迟粘贴时序

1. 源端复制：只读元数据并发 offer，不读文件内容。
2. 目标端安装系统延迟提供者：Finder `NSPasteboardItemDataProvider` / Explorer OLE `CF_HDROP`。
3. 系统实际取数据时，目标端对每个 item 只发一次 `request`。
4. 源端收到 `request` 才读普通文件；目录此时才打 ZIP。
5. 数据走独立 QUIC 连接（§6），控制连接只承载元数据。
6. 目标端写 per-transfer 临时文件，校验尺寸/offset/SHA-256 后原子提交；目录再安全解压。
7. `cancel`、断线、剪贴板替换：未请求 offer 立即失效；已请求事务继续到完成/失败，并清理临时产物。

## 6. QUIC 文件传输

- 客户端主动连接对端 `24801`；双向 mTLS，证书指纹必须命中信任库（控制面与 QUIC 共用身份）。
- 每条连接一个双向 stream，一条消息一个 JSON 帧：
  `offer` / `accept` / `reject` / `chunk` / `complete` / `cancel`。
- `offer.manifest` 只允许 1 项；`chunk` ≤ 64 KiB 且 offset 必须连续；`complete` 携带整文件 SHA-256。
- 接收端流程：校验 manifest → 写 `.inputleap_tmp_*` → 逐 chunk 校验 → 整文件 SHA-256 → 原子改名 → 回 `complete(sha256)`。
- 大小上限：单文件 ≤ 256 MiB；目录按未压缩总大小 ≤ 256 MiB 预检。超过即拒绝。
- 发送限速：60 MiB/s，每 256 KiB 校准一次；idle timeout 30 秒。
- 目录只传 ZIP，且 ZIP 只能包含一个与 offer 同名的顶层目录；拒绝绝对路径、`..`、符号链接/重解析点。

## 7. 失败处理

- 控制帧畸形、超限、未知消息：立即关闭控制连接。
- QUIC manifest/chunk/hash/名称非法：拒绝并清理临时文件；不得落盘未校验内容。
- 任何取消/断线/失败都必须唤醒等待者，并取消定时器、QUIC 任务与临时缓存。
- 日志不得输出私钥、完整认证材料或用户文件内容。

## 8. Fixture

- `fixtures/control-wire.txt` 固定 31 条完整控制帧（hello、控制、键鼠、剪贴板、info/options、错误）。
- Swift `WireOracleTests` 与 C# `WireFixtureTests` 逐字节消费同一 fixture。
- `tools/wire-oracle` 用于本地重新生成与校验 fixture，不参与产品构建。
