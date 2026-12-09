# 进度

## 2026-09-08

- 完成根因定位与三项最小修复。
- Windows Release 构建零错误零警告，116 项测试全过，服务 self-test 通过。
- macOS Release 构建成功；功能测试通过，计时型 SHA256 响应测试在全量并发时偶发抖动、单跑通过。
- 临时最终候选已在双机验证服务恢复、文本双向、图片和 QUIC 文件传输。
- 已将版本提升到 3.0.4；下一步完成最终安装、打包和 GitHub Release。
- 捕获并修复登录 shell/托盘竞态；Windows 116 项测试、自检和真实登录启动通过。
- 最终 MSI 管理安装解包 526 个文件，WinUI 3.0.4.0；DMG 挂载与可执行文件哈希通过。
- 源码提交为 `3fe3b20`、`cc8afee`、`b1cd2f1`；双端仓库同步到 `b1cd2f1`。
- GitHub 正式 Release `v3.0.4` 已发布，MSI/DMG 上传状态与 digest 已核验。

## 2026-09-09

- 用户报告刚复制一张图片到 Windows 时再次卡住且图片未到达。
- 已开启 Windows gsudo 缓存；下一步按故障时刻读取双端日志并确认卡点。
- 已确认当前微信剪贴板同时包含临时文件 URL 与 TIFF 图片；现有 Mac 分类逻辑错误地令文件优先，Windows 因而收到 `FileOffer` 后等待 QUIC 超时。
- 根因位于 `MacOSPasteboardManager.readSnapshot()`，拟在双表示并存时优先发送可解码图片，保留纯 Finder 文件复制行为。
- 用户选择继续分步修复；实现图像优先并加入混合 file URL + image 回归，纯文件回归仍通过。
- 第一版实机重放证明分类修复生效，同时暴露第二边界：4,865,628 字节 TIFF 被转为 DIB 后超过 Windows 4 MiB 控制消息上限，TLS 被接收端关闭并自动重连。
- 用户再次选择继续修复；将 TIFF 回退改为 PNG，同一现场图片编码后为 1,099,163 字节。
- 定向测试 2/2 通过；既有 SHA256 主线程 200ms 计时项单跑 2ms，最终不改代码全量复跑 73/73 通过；Release 构建成功。
- 最终包已安装到 `/Applications/InputLeap.app`，两个旧包分别备份为 `InputLeap.app.pre-image-fix` 和 `InputLeap.app.image-priority-only`。
- 最终包已恢复 Mac 服务器角色；最后一次辅助功能刷新请求未返回选择，因此没有擅自修改系统安全设置，运行时原图验证待完成。
- 用户手动开启最终辅助功能权限后，Mac 服务器与 Windows 客户端重新建立 TLS；文本写入成功。
- 原图重放继续暴露 DCLP 内层 1 MiB 限制；只对剪贴板读取使用已有 4 MiB 帧容量，并在 Swift/C# 添加超过 1 MiB 图片的双层回归。
- 验证通过：macOS 74/74，Windows 协议 11/11、Core 65/65、Windows 41/41；提交 `d9c260e` 已推送 GitHub `main`。
- Windows 在同步主仓库前整机变为 `Host is down`，ICMP、SSH 22 和 InputLeap 控制连接同时消失；20 秒后复查仍离线。
- 已把测试期间覆盖的 macOS 剪贴板恢复为用户原文本“低品音频高频信号重建优化分析系统”；现场图片仍在备份目录。
- Windows 恢复在线并快进同步；候选版服务自检通过，Service/worker/WinUI 全部切换到 `candidate-d9c260e`。
- 同一现场图片以混合 file URL + 4,865,628 字节 TIFF 重放成功：Windows 收到 1,077,173 字节 PNG、`TrySetRemoteImage=True`，TCP 源端口始终为 51783，没有断线重连；Mac 剪贴板已恢复为测试前网址。
- 双端版本提升到 3.0.5；macOS 74/74、Windows 117/117 通过，Windows 最终目录为 `publish\\release-v3.0.5-final`，三个进程、TCP 24800 和 UDP 24801 验证正常。
- v3.0.5 MSI 通过 ICE 与管理安装，解包 526 个文件、WinUI 3.0.5.0；DMG 挂载版本、Applications 链接和主程序哈希一致。
- GitHub 正式 Release `v3.0.5` 已发布，MSI/DMG digest 与本地产物一致；最终 Mac 3.0.5 已安装，但系统仍要求用户再次刷新辅助功能授权。
