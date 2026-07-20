# InputLeap macOS 平台行为契约

基准：InputLeap `34a34fb20b93113a6b26052cb5a54f9be2327775`。本文件记录 Swift 迁移前由原版函数体或可执行测试确认的平台边界；尚未确认的调用链不写成结论。

## 键盘注入

- 控制面 decoder 交给 `KeyState` 的最终 `Keystroke::kButton` 在 `OSXKeyState::fakeKey` 中先把协议 `KeyButton` 映射为 macOS virtual key code，再调用 `postHIDVirtualKey(virtualKey, press)`。
- `Keystroke::kGroup` 不注入普通按键：absolute group 直接 `setGroup(group)`；relative group 先以 `pollActiveGroup()` 和 `getEffectiveGroup` 计算目标，再切换输入源 group。
- `postHIDVirtualKey` 用函数级 static `modifiers` 保存当前 NX modifier flags。左/右 Shift、Command、Option、Control 分别设置通用 mask 与对应的 left/right device mask；Caps Lock 使用 `NX_ALPHASHIFTMASK`。同时更新对象内 shift/super/alt/control/caps pressed 状态。
- modifier 通过 `IOHIDPostEvent(..., NX_FLAGSCHANGED, ..., modifiers, true)` 注入；普通键设置 `repeat=false`、virtual key code、ASCII charset 与 char=0，再通过 `NX_KEYDOWN/NX_KEYUP` 注入，传入 modifier flags=0、process=false。
- 两种 `IOHIDPostEvent` 调用都断言返回 `KERN_SUCCESS`。当前 macOS 上该 API 已弃用，且本机 `CGPreflightPostEventAccess=false`；Swift 必须用现代系统入口复现左右 modifier、flags-changed、down/up 与布局结果，并以原版获权环境作差分，而不是照搬失效 API。

## 输入捕获与键盘事件

- primary 在 enable 时创建 `kCGHIDEventTap`、`kCGHeadInsertEventTap`、default option、all-events mask 的 Quartz event tap，并挂入当前 CFRunLoop；secondary 也建独立 tap，但只用于本地活动/光标处理。disable 先移除 run-loop source，再 disable/release tap。
- primary tap 把 button、move/drag、wheel、key down/up/flags-changed 分派到 `OSXScreen`。tap 因 timeout 禁用时原版立即 `CGEventTapEnable(..., true)`；因 user input 禁用时只记录错误。
- key handler 从 `kCGKeyboardEventKeycode` 和 event flags 取 virtual key/modifier。`kCGEventFlagsChanged` 先比较 old/new mask 并调用 `handleModifierKeys`，再处理 modifier-only hotkey 的 down/up 生命周期，然后结束，不走普通 key mapping。
- 普通 hotkey 以 `(virtualKey, Carbon modifier mask & 0xff00)` 查表；命中后发布 primary hotkey down/up 并截断普通键路径。
- 普通键从 event type 得到 down/up，并从 `kCGKeyboardEventAutorepeat` 得到 repeat；`mapKeyFromEvent` 返回一个 physical `KeyButton` 和零个或多个 `KeyID`。button=0 直接忽略；未记录为 down 的 key-up 被当作 dead-key release 丢弃。
- AltGr 不直接发送：发送 mask 先去掉 AltGr，若原 mask 含 AltGr 还去掉 Super；本机按键状态更新所用 mask 也去掉 AltGr。down/up 更新 `KeyState` 后，对映射出的每个 `KeyID` 依序调用 `sendKeyEvent(..., down, isRepeat, key, sendMask, count=1, button)`。
- media key 从 `NX_SYSDEFINED` 单独解码，使用当前 active modifiers、button=0 和同一 `sendKeyEvent` 入口。
- 除 mouse-move/drag 为满足 cursor-centering 明确返回原 event 外，primary tap 最终在 `m_isOnScreen=true` 时放行事件，在 false 时返回 null；因此离开 primary 后键、button、wheel 等被截获，不应到达本机应用。

## 捕获事件到服务端路由

- `KeyState::sendKeyEvent` 对 half-duplex key 忽略 auto-repeat，非 repeat 则连续发布 key-down、key-up；普通 key 的 repeat/down/up 分别发布对应事件，repeat 保留传入 count，down/up count 固定为 1。
- `InputFilter` 订阅 primary client target 上的键鼠/hotkey 事件，把事件 data 原样 clone、target 改为 filter 自身并加 immediate flag。规则按配置顺序首个匹配即停止；没有规则匹配才把事件继续投递给 `Server`。
- `Server` 的 key down/repeat/up handler 只解包 `KeyInfo` 并调用对应 `onKey*`；后者再按 active screen 或配置的广播 screen 集选择 client，wire 层保持 key id、modifier mask、repeat count 与 physical button 数值不变。
- client 的 `ServerProxy` 以 4-byte code 分派到 key/mouse/lifecycle/clipboard handler；正常 handler 返回后总会追加 `CNOP` delayed-ACK workaround，close/bad/unknown 除外。具体 key handler 再进入 `Client → Screen → KeyState`，其参数与翻译顺序继续单独固化。

## 鼠标捕获、warp 与注入

- tap 的 mouse button number 先加 1；macOS button 2/3 与协议 middle/right 对换。button down/up 携带当时 shadow active modifier mask；左键 down 清旧 drag filename，左键 up 清 dragging state，其他扩展键还会控制原版 10 ms drag polling timer。
- primary 屏内 move 发送 absolute cursor 坐标；左键已按下时同步置 dragging。离屏 move 先以当前 event 减上次坐标得到 delta，再把 cursor warp 回 screen center；接近“中心到边缘”距离的 movement 被视为 warp 伪事件并丢弃。
- 离屏有效 delta 进入函数级 static 的 x/y fractional accumulator，发送截断后的整数部分并保留小数余量；该状态在原版中跨 `OSXScreen` 实例共享。零 delta 和原版的 center 比较命中时直接忽略。
- `warpCursor` 用 `CGWarpMouseCursorPosition`，不生成应用级事件，并立即更新 shadow cursor。`fakeMouseRelativeMove` 没有原生 relative API：读取当前 CG cursor，发送 `old+delta` 的 absolute event，随后把 cursor-position-valid 置 false。
- absolute/relative 最终由 `postMouseEvent` 注入。目标点不属于任何 display 时，以最后 cursor 所在 display 的 bounds 夹紧；无 button 时发 moved，有 button 时按第一个 pressed button 发 dragged。事件写入 clickState、当前 key modifier flags，以及同一组 integer/double deltaX/deltaY，再 `CGEventPost(kCGHIDEventTap)`。
- fake button 使用 `NSEvent.doubleClickInterval` 和距离 `≤ sqrt(2)+0.0001` 累加无上限 clickState；事件位置取 shadow cursor、带当前 modifiers 并发到 HID tap。协议 button 超出本地 button 数量时直接忽略。
- capture wheel 从 fixed-point axis2/axis1 除以 65536 取得 horizontal/vertical，再按用户 `com.apple.scrollwheel.scaling` 计算 `(1+speed)/10^speed*120` 并截断。注入使用 line-unit、2-axis scroll，参数顺序为转换后的 y 和取负后的 x；反向换算为 `int(3*delta/120)`，零/零不发事件。
- macOS `fakeInputBegin/fakeInputEnd` 在原版是未实现 no-op。Swift 若为防回环加入 event-source tagging，必须证明不改变 primary/secondary 可观察事件截获语义。
- 原版 fake 左键 release 还可能启动 drop-target 线程，属于文件拖放对鼠标路径的耦合；新 QUIC 文件复制不得挂接 button release、drag timer 或 cursor state。

## 客户端键盘接收与平台注入入口

- key down/repeat/up handler 都先 `flushCompressedMouse()`，形成鼠标移动与键盘事件之间的顺序屏障；随后按协议读取 unsigned 16-bit id/mask/button，repeat 额外读取 count。
- wire id/mask 分别经过 `ServerProxy::translateKey` 与 `translateModifierMask`，physical button 和 repeat count 不翻译；之后调用 `Client::keyDown/keyRepeat/keyUp`，`Client` 只是薄委托到 `Screen`。
- `Screen::keyDown` 对 Delete 且 Control+Alt 同时有效的组合先尝试 `fakeCtrlAltDel()`；平台返回 true 时不再发送普通 Delete，否则回退到 `fakeKeyDown(id, mask, button)`。
- `Screen::keyRepeat` 断言当前不是 primary，再调用平台 `fakeKeyRepeat(id, mask, count, button)`。`Screen::keyUp` 有意忽略 wire id/mask，只用 physical button 调用 `fakeKeyUp(button)`，由 shadow key state 决定释放哪个本地 virtual key。
- 平台 `fakeKeyDown/repeat/up` 最终生成 `Keystroke`，在 macOS 进入前述 `OSXKeyState::fakeKey → postHIDVirtualKey`；因此 Swift 不能把 key-up 重新按当前布局从 KeyID 映射，必须按 key-down 时记录的 physical button/state 成对释放。

### Modifier 翻译与 shadow key state

- `translateKey` 只改写 Shift/Control/Alt/Meta/Super/AltGr key id；左右 side 保持，AltGr 固定视为 right。目标 modifier type 来自连接配置的 translation table，普通 key id 原样返回。
- `translateModifierMask` 先保留所有非上述六类 modifier bits，再逐个按同一 translation table 重建 active modifier bits；key id 与 mask 因而使用同一重映射配置。
- `KeyState::fakeKeyDown` 先 mask server button。该 server button 已记录为 down 时，把错误上报的第二次 down 当作 count=1 repeat；ignored key 直接丢弃。否则按当前输入 group、active modifiers、目标 mask 建立 keystroke 序列，并记录 server button → local button、引用计数和 client data 后注入。
- macOS key map 没有普通映射的音量、播放、前后曲、亮度 key 走 `fakeMediaKey` 特例；其他 unmapped key 静默结束。
- repeat 必须先存在 server→local down 映射，否则返回 false。repeat 重新按当前 group 映射；dead-key 场景导致 local button 改变时，原版把 release 改回旧 button、更新两边计数与映射，再按 wire count 重放序列。
- key-up 只查 server button 对应的 local button；没有 down 映射时忽略。成功时按 key-down 保存的 client data 生成单次 release、递减 normal/synthetic 计数，清 server 映射，并移除与该 local button 对应的非 lock modifier；同 modifier 已无其他按键时才清 active mask。

### TIS layout、dead key 与 AltGr

- `mapKeyFromEvent` 输出 mask 取 shadow active modifiers 并先移除 AltGr。key-up 不再做字符翻译、也不读取或清理 dead-key state，只返回 `kKeyNone` 和该 virtual key 对应的 physical button。
- special virtual key 直接查表，命中时清 dead-key state、返回对应 KeyID 和 physical button。普通键通过 `TISCopyCurrentKeyboardLayoutInputSource` 取得当前 layout；取不到 layout 时返回 none。
- 原版把 CG flags 转为 Carbon modifiers，记录是否含 Command/Control，然后移除 Command、Control、right-Control；源码中原本只在 command 时移除 Option 的条件已被注释，实际行为是始终移除 Option 后再做 glyph translation。
- `UCKeyTranslate` 使用 virtual key 低 8 bits、Carbon modifier 的 bits 8–15、`LMGetKbdType()`、原版 dead-key state 和最多两个 `UniChar`。标准 CG auto-repeat 仍是 `kCGEventKeyDown`，因此当前分支先选 `kUCKeyActionDown`；后面的 `kUCKeyActionAutoKey` 条件对标准 repeat 实际不可达。
- 翻译成功且产生字符，或没有 pending dead key 时，原版先清 dead-key state，再按顺序把每个 `UniChar` 转成 KeyID。零字符且 dead-key state 非零表示组合仍待后键，返回 button=0 而不发事件。
- 若事件不是 Command/Control 组合，且结果包含非 none、非普通 private-use（数字键盘范围例外）的 KeyID，原版把输出 mask 加上 AltGr；capture 上层随后从 wire mask 移除 AltGr，并同时移除 Super。
- group 列表来自所有 `kTISCategoryKeyboardInputSource`；当前 source id 在 group map 找不到时回退 group 0。layout 列表变化触发 `updateKeyMap()` 和 `updateKeyState()`；group 切换直接调用 `TISSetInputMethodKeyboardLayoutOverride(m_groups[group])`。
- 原版没有防护 Unicode layout property 为空及 group 越界。Swift 必须安全拒绝这些 malformed/system-race 状态，但良构 layout 的字符顺序、dead-key 时机、group 选择和 AltGr 输出必须做差分验证。

### TIS key-map 枚举

- 重建 key map 时先刷新全部 TIS keyboard-input-source groups，并以每个 source id 建立 group index；随后每个 group 先加入固定 special/control keys，再尝试读取 Unicode layout resource。resource 缺失或无效时，该 group 只保留 special keys。
- special keys 对 modifiers 全不敏感、不是 dead key、client data=0；经 `KeyMap::initModifierKey` 识别出的 locking key 全部加入 half-duplex 集。数字键盘不另建 special case，依赖通用 keypad→non-keypad fallback。
- regular mapping 枚举 layout 的每个 physical button 与字符表，把同一 button 上重复的 KeyID 去重；dead key entry 标 `dead=true/client=1`，其余为 0。
- 对每个 KeyID 先收集能产生它的所有 table，再反查所有 modifier combinations。若翻转某 modifier bit 会改变是否命中这些 table，该 bit 被判为 sensitive；Command、Control、right-Control 明确从 sensitive 计算排除，控制字符不直接建图。
- 每个满足映射的 required modifier mask 都生成独立 key entry；sensitive/required 从 layout 的 modifier combination 左移 16 后通过 `mapModifiersFromOSX` 转为协议 mask。因此 Swift key map 必须从真实当前 layout 枚举，不能硬编码美式键盘表。
- hotkey 反向映射先在 active group 取 button，再转 virtual key；协议 Shift→Carbon Shift、Control→Control、Alt→Command、Super→Option、CapsLock→AlphaLock、NumLock→原版自定义 num-lock mask。这个 Alt/Super 对换是兼容行为，不得按名称直觉修正。

## 剪贴板格式转换

- 原版 converter 注册顺序固定为 HTML → BMP → UTF-16 text → locale plain text。现代 `NSPasteboard` 实现应保持协议格式的优先级与同格式候选顺序，避免同一 clipboard 同时存在多种 UTI 时选中不同内容。
- HTML 对应 `public.html`，协议格式是 `kHTML`；plain text 对应 `public.plain-text`；两者都用 `CFString` 在 UTF-8 与 `CFStringGetSystemEncoding()` 之间转换。创建/编码失败返回空 bytes。
- UTF-16 text 对应 `public.utf16-plain-text`，协议侧仍是 UTF-8；写 pasteboard 用原版 `Unicode::UTF8ToUTF16` 的 host-endian UTF-16 bytes，读回用 `UTF16ToUTF8`。
- bitmap 对应 `com.microsoft.bmp`，协议 `kBitmap` 保存无 14-byte file header 的 DIB。写 pasteboard 时补 `BM` header、总 size、reserved=0、pixel offset=14+40；读回要求总长大于 54 且 magic 为 `BM`，标准 offset=54 时去掉前 14 bytes，否则拼接 40-byte DIB header 与 offset 后的 pixel bytes。
- BMP decoder 没有在读取 header offset 后验证 offset 不超过 data size；Swift 必须安全拒绝越界 BMP，同时对所有良构标准/非标准 offset 输入保持上述重组结果。

### Pasteboard 访问与换行

- 构造时连接系统 clipboard 并 synchronize；失败则永久保存 null pasteboard，后续操作返回失败/空。`open(time)` 只检查 pasteboard 并保存逻辑 time，不做锁或同步；`close()` 是 no-op，`getTime()` 返回最后一次 open 的 time。
- `clear()` 直接 `PasteboardClear` 并以 OSStatus 决定成功。`synchronize()` 调用 `PasteboardSynchronize`，只有 flags 含 `kPasteboardModified` 时报告外部变化。
- `add(format,data)` 遍历全部 matching converters，因此 `kText` 会同时写 UTF-16 和 locale plain-text flavor；全部写入 item id 0，原版忽略 converter/put 的错误状态。Swift 应一次性声明同一 pasteboard item 的对应 types，并以可观测的 formats 保持一致。
- `has/get` 只查看 pasteboard 的第 1 个 item。`has` 只要任一 matching converter flavor 存在即 true；`get` 按固定 converter 顺序选择第一个存在的 flavor，复制完整 bytes 后转换，找不到或 copy 失败返回空字符串。
- 所有 text-like converter 在编码前把每个 LF byte (`0x0a`) 单独换成 CR (`0x0d`)，解码后把每个 CR 单独换回 LF；它不识别 CRLF 对，所以输入 CRLF 写出时成为 CRCR，读回成为 LFLF。HTML 也走同一换行规则。
- `NSPasteboard` 迁移以 `changeCount` 对应 `kPasteboardModified`，但必须保留 first-item only、converter priority、text 双 flavor、逻辑 time 与逐 byte 换行语义；不能直接采用 AppKit 默认字符串标准化后宣称兼容。

### Ownership、sequence 与轮询

- `OSXScreen::enable` 为 primary/secondary 都建立 1.0 秒 recurring clipboard timer；disable 移除 handler 并删除 timer。timer 每次只调用 `checkClipboards()`。
- `checkClipboards` 在 pasteboard synchronize 报 modified 时，按固定顺序为 `kClipboardClipboard`、`kClipboardSelection` 各发布一次 `CLIPBOARD_GRABBED`；两个事件都携带 platform screen 当前 `m_sequenceNumber`。macOS 单一系统 pasteboard 因而投影为两个协议 clipboard ID。
- `Screen::leave` 在 platform leave 之后、把 `m_entered` 清 false 之前强制调用一次 `checkClipboards`，不等待下一次 1 秒 timer；这与 active client 延迟到 leave 才上传 clipboard 的控制面规则配套。
- `Screen::setClipboard` 直接委托 platform；macOS 有非空 source 时用 `Clipboard::copy` 写系统 pasteboard。`Screen::grabClipboard` 则调用 platform `setClipboard(id,nullptr)`；macOS 实现对 null 什么都不做但返回 true，实际放弃 ownership 只体现在上层 own/sent 状态，不会清空本机 pasteboard。
- `getClipboard` 忽略逻辑 id，始终把同一系统 pasteboard copy 到目标并返回 true。platform sequence 由 `Screen::setSequenceNumber` 直接下发，后续本地 change event 使用该值。
- Swift 用 `NSPasteboard.general.changeCount` 轮询时必须保持 1 秒周期、leave 强制检查、双 ID 事件顺序、null grab no-op 和单 pasteboard 投影；文件 lazy provider 将在阶段 6 使用独立 marker/状态，不能改变这里的基础文本/图片 ownership 流。
