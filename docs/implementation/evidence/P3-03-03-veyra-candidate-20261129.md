# P3-03 主线便携候选验收（2026-11-29）

从干净的 `main / 4cf4847` 生成 Windows x64 自包含 Release 包。本轮在 Windows 11 专业版 `10.0.26300`、NVIDIA RTX 3070、驱动 `32.0.16.2124` 上验证。相较 11 月 21 日候选，本包纳入主线的播放位置更新优化与可选诊断，发布版 libmpv 继续使用已验证的同步对象修复。Matroska Cues V2 仍为独立实验版本。[发布入口](../release-status.md) · [验收计划](../../../artifacts/p3-veyra-candidate-20261129/test-plan.json)

## 构建与包内文件回归

.NET SDK `10.0.404`，Debug 和 Release x64 构建均为 0 警告、0 错误。201 项构建输入与源码快照一致，23 项素材及清单前后校验通过。下表列出通过 / 失败 / 跳过数。[源码回归](../../../artifacts/p3-veyra-candidate-20261129/baseline/regression-summary.json) · [输入核验](../../../artifacts/p3-veyra-candidate-20261129/baseline/closure-verification.json)

| 版本 | 默认回归 | 固定素材回归 |
|---|---:|---:|
| Debug 源码构建 | 586 / 0 / 11 | 595 / 0 / 2 |
| Release 源码构建 | 570 / 0 / 11 | 579 / 0 / 2 |
| Release 交付二进制 | — | 579 / 0 / 2 |

固定素材两项跳过均有旧 Intel 设备前提，分别验证 HEVC Main10 4K 软件回退渲染、TS 软件回退跳转。六个构建和测试子命令均退出 0。要求显式素材零跳过的基线汇总脚本返回 1。

交付 DLL 回归退出 0，4 份 TRX 与 Release 源码固定素材回归逐用例一致，35 个临时替换文件已按原哈希还原。[交付回归](../../../artifacts/p3-veyra-candidate-20261129/candidate-binary-explicit/result.json)

Debug 同一进程用两份素材运行两轮，4 次媒体流程完成 24 个动作，耗时 23.91 秒。另验播放中关闭和启动加载中关闭，三个场景均正常退出，历史记录恢复到测试前状态。[恢复与短测汇总](../../../artifacts/p3-veyra-candidate-20261129/debug-short/summary-20261129-122909-534-066210bcee544c40a19c60079cd92ea4.json)

## 封包与解压

主 ZIP 内 695 个文件、源码快照内 329 个文件通过校验。核对了 4 个原生 DLL、35 项原生许可来源、26 份 NuGet 包许可记录和 15 份测试素材。独立解压后逐文件比对，交付 App DLL 的 SHA-256 为 `492F78D7F6E258FC8E0AA8251C4AA69A3BEE4489C7E7838132A5F91BF32AA944`。解压目录的 `libmpv-2.dll` 与 11 月 21 日修复候选一致。源码冻结后补登本轮验收文档。[封包核验](../../../artifacts/candidates/MpvShell-veyra-candidate-20261129-202910-23ca6c.verification.json) · [解压核验](../../../artifacts/p3-veyra-candidate-20261129/post-seal-verification.json)

## 解压版实窗

1. 从解压目录用 10 分钟素材启动。播放进度可见，暂停时从 92.042 秒跳到 122.042 秒，停止后进度归零，重播后推进至 9.959 秒。
2. 在同一进程用文件选择器打开包内 `TestMedia/p1-04/multitrack.mkv`，确认新片画面、时长和最近记录，关闭后退出 0。
3. 从同一目录无参数重启，首页保持空闲，两条最近记录按顺序恢复。点击其中的 10 分钟素材恢复播放，在进度推进后关闭窗口，退出 0。两轮日志均记录了渲染资源释放先于 libmpv 会话销毁。验收后恢复测试前无历史文件的状态，播放器进程数为 0。[实窗记录](../../../artifacts/p3-veyra-candidate-20261129/gui/gui-verification.json)

本轮 P3-03 通过范围为上述 Windows x64 候选和 RTX 3070 环境。本包的长时间播放、额外硬件及显示环境沿用阶段记录中的未验证范围。Phase 3 整体仍进行中。[阶段进度](../phase-3-progress.md)
