# InputLeap macOS 平台行为契约

基准：InputLeap `34a34fb20b93113a6b26052cb5a54f9be2327775`。本文件记录 Swift 迁移前由原版函数体或可执行测试确认的平台边界；尚未确认的调用链不写成结论。

## 键盘注入

- 控制面 decoder 交给 `KeyState` 的最终 `Keystroke::kButton` 在 `OSXKeyState::fakeKey` 中先把协议 `KeyButton` 映射为 macOS virtual key code，再调用 `postHIDVirtualKey(virtualKey, press)`。
- `Keystroke::kGroup` 不注入普通按键：absolute group 直接 `setGroup(group)`；relative group 先以 `pollActiveGroup()` 和 `getEffectiveGroup` 计算目标，再切换输入源 group。
- `postHIDVirtualKey` 用函数级 static `modifiers` 保存当前 NX modifier flags。左/右 Shift、Command、Option、Control 分别设置通用 mask 与对应的 left/right device mask；Caps Lock 使用 `NX_ALPHASHIFTMASK`。同时更新对象内 shift/super/alt/control/caps pressed 状态。
- modifier 通过 `IOHIDPostEvent(..., NX_FLAGSCHANGED, ..., modifiers, true)` 注入；普通键设置 `repeat=false`、virtual key code、ASCII charset 与 char=0，再通过 `NX_KEYDOWN/NX_KEYUP` 注入，传入 modifier flags=0、process=false。
- 两种 `IOHIDPostEvent` 调用都断言返回 `KERN_SUCCESS`。当前 macOS 上该 API 已弃用，且本机 `CGPreflightPostEventAccess=false`；Swift 必须用现代系统入口复现左右 modifier、flags-changed、down/up 与布局结果，并以原版获权环境作差分，而不是照搬失效 API。

## 尚待固化

- macOS event tap 捕获、hotkey 与 auto-repeat 到 `KeyState/Screen` 事件的精确顺序。
- TIS keyboard layout 建图、group 变化与 dead key/AltGr 行为。
- 鼠标捕获、warp 抑制、相对移动和 CoreGraphics 注入参数。
- `NSPasteboard` 对文本、HTML、图片与 ownership/changeCount 的行为等价边界。
