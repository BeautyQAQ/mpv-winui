# Veyra

Windows x64 的 WinUI 3 播放器，使用进程内 libmpv 和 ANGLE/D3D11，把视频直接渲染到 `SwapChainPanel`。

Veyra 使用新名称和标志。播放闲置 3 秒后，原生标题栏、顶部入口和底部控制条联动隐藏。[交互更新](docs/implementation/window-chrome-20261114.md) · [品牌说明](docs/implementation/branding-20261114.md)

**11 月 29 日的 Veyra 便携候选已在 RTX 3070 上通过本轮发布验收。** 交付二进制固定素材回归 579 项通过、0 失败、2 项旧 Intel 专用用例跳过。从 ZIP 解压运行后，已验证跳转、停止重播、同进程换片、正常退出，以及重启后从最近记录重新播放。[候选验收](docs/implementation/evidence/P3-03-03-veyra-candidate-20261129.md)

P3-02 已在 11 月 21 日修复候选上验证 libmpv 同步对象泄漏修复。11 月 29 日用同一片源对照，使用独立 HTTP 连接预读 Matroska Cues 的 V2 未出现基线的两次索引扩容。两条网络路径均通过打开与跳转复验。长播复测在 Matroska 读包和默认堆提交中定位到剩余增长；关闭包复用主要降低了停播后的内存。本轮内存调查已完成。考虑到开播耗时增加，V2 保留为实验选项。[实播对照](docs/implementation/evidence/P3-02-09-matroska-cues-v2-20261129.md) · [网络与恢复](docs/implementation/evidence/P3-02-10-matroska-cues-v2-network-20261129.md) · [长播内存与停播对照](docs/implementation/evidence/P3-02-11-v2-residual-memory-20261129.md)

当前源码支持本地文件、HTTP/HTTPS 直链、基础 HLS、播放/暂停、停止后重播、0.25～4× 倍速、精确跳转、时间轴数字预览、画面拖动跳转/调音量及反馈、音量/静音、轨道选择、媒体信息、全屏和最近打开持久化。停止会卸载媒体并清空进度与媒体信息，保留地址供重播；倍速在本次运行中跨停止、换片和 EOF 保留。视频根据片源与 Windows HDR 状态使用 PQ 10-bit 输出或 SDR 色调映射；优先 D3D11VA，经 ANGLE 直接传递 GPU 帧，不可用时回退软件解码。最近打开保留最新 10 条，成功打开后保存到用户本地目录，提供清空入口。停止、倍速、最近打开持久化和时间轴/手势改进属于 Phase 2 源码改动，现有 Phase 1 发布包不包含这些功能。

2026-09-12 的 RTX 3070 验收记录确认：PerMonitorV2 下全屏表面为 3840×2160，4K60 HDR TS 稳态约 59.94 fps；HDR 开关切换、EOF 信息保留与正常关闭通过。TS 跳转的关键帧起读补丁也已通过外机复测。结论限于单显示器、150% DPI、短时段和用户目视，详见 [Phase 0 验收](docs/implementation/evidence/P0-11-01-phase-0-acceptance.md) 与 [TS 修复证据](docs/implementation/evidence/ts-seek-keyframe-2026-09-12.md)。

P2-05 已修复代码审查发现的慢启动加载关闭等待链，4 个真实应用生命周期探针通过。该次 Debug/Release 构建均 0 警告/错误，默认回归各 525 通过、0 失败、9 跳过，显式素材全量各 534 通过、0 失败、0 跳过，四轮均首次通过；148 项构建输入全部一致。最终 Release 完整 GUI 流程与两次正常退出通过，重启恢复最近记录且不自动播放，验收后已按原字节恢复历史。历史证据见 [P2-05 记录](docs/implementation/evidence/P2-05-01-phase-2-acceptance.md)；P2-05 当时未生成新发布包。

上一工作包 P2-04 的最终 Debug/Release 构建均 0 警告、0 错误，Debug 默认及 Release 全量复验各 525 通过、0 失败、9 跳过。首轮 Release 为 524 通过、1 失败、9 跳过，既有渲染连续性零丢帧断言实际观察到 2 帧；未改代码或断言，同一二进制单项和全量复验随后通过，首次失败及未证实根因保留。真实 Release 已验证最小窗口、轨道/字幕、全屏/Esc、EOF/重播、焦点/自动隐藏、停止、输入校验错误及正常退出，见 [P2-04 记录](docs/implementation/evidence/P2-04-01-player-interface.md)。[P2-03](docs/implementation/evidence/P2-03-01-timeline-and-gesture-feedback.md) 的两配置默认各 478 通过、[P2-02](docs/implementation/evidence/P2-02-01-recent-history.md) 的各 411 通过、P2-01 显式各 359 项及 Phase 1 包的显式各 307 项均保留各自源码身份。功能测试不代表性能通过；GTX 1060 / UU 的 P3-01 / PERF-02 本机调查已于 11 月 3 日获用户接受，940M / Intel 本机兼容验收已于 11 月 4 日收口，设备限制见当前进度。

2026-11-05 同步时补回本地未提交的 [RTX 3070 复测](docs/implementation/evidence/P3-00-02-rtx3070-retest.md)及 [P3-02 连续短测](docs/implementation/evidence/P3-02-01-continuous-short-test.md)记录和测试工具。相关源码已提交为 `28ffe46`，本轮有限连续测试已复验通过；两小时长测与资源趋势仍按用户要求暂缓。10 月 29 日结果只对应当时源码和候选，不替代当前合并版本验收。

## 构建与运行

需要 Windows x64、.NET 10 SDK 及 Windows App SDK 构建环境。原生 DLL 已固定版本和 SHA-256，随应用输出复制。

```powershell
dotnet build mpv-winui.slnx -p:Platform=x64
dotnet test mpv-winui.slnx -p:Platform=x64 --no-build --no-restore
& .\src\MpvShell.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\MpvShell.App.exe
```

在当前开发版中，从资源管理器拖一个本地媒体文件到播放器窗口即可播放；播放中拖入另一个文件即可换片。也可以点击“打开文件”，或在“打开链接”中输入完整文件路径或 HTTP/HTTPS 媒体直链并按回车。应用启动参数支持传入一个媒体路径。

播放或暂停时，在“字幕 / 音轨”面板点击“添加本地字幕…”，选择 `.srt` 或 `.ass` 文件即可在当前位置显示字幕。也可以把字幕文件直接拖入播放器。面板中可以切换或关闭字幕，“最近打开”只记录媒体。

字幕比台词出现得晚时，在同一面板点击“提前 0.1 秒”；出现得早时，点击“延后 0.1 秒”。可连续点击，面板会显示累计偏移。“重置”恢复原时间，打开另一部影片或重新打开当前影片时偏移也会归零。

关闭窗口或换片时，播放器会保存本地视频的进度。“最近打开”在片名下显示“上次看到”，例如“上次看到 23:15”。点击这一行即可从该处继续播放。主动停止或自然播完会清除该片的进度和提示。通过“打开文件”、拖放或启动参数直接打开仍从头播放。

右键点击一条最近记录，或用键盘聚焦该行后按 Shift+F10。有“上次看到”提示的本地影片可选“从头播放”。成功打开后，旧进度清除，下次关闭或换片时保存新进度；打开失败会保留旧进度。单击该行仍从上次的位置继续播放。

同一菜单中的“从最近打开中移除”会删除这条记录及其续播进度。当前播放会继续，其他记录和进度会保留。“清空记录”可一次清除全部记录和进度。

快捷键：空格播放/暂停，左右方向键跳转 5 秒，F11 或双击画面切换全屏。焦点在播放画面时，↑ / ↓ 每次调高或调低 5 个百分点，M 切换静音，再按一次恢复原音量。Esc 依次取消当前预览/交互、关闭浮层、退出全屏。时间轴支持悬停数字预览、点击、拖动及键盘操作；画面横向拖动跳转，纵向拖动调音量，松手提交并显示反馈。未知时长或不可跳转时禁用时间轴操作，已知时长仍显示实际进度。

控制区按窗口宽度切换单行/双行，主控件至少 48 像素高；字幕与音轨分组并显示当前选择，字幕提供关闭项。加载、缓冲、EOF、停止和错误共用一个状态提示；播放时仅在窗口活动、无浮层或待完成操作、鼠标离开控制区且没有键盘操作焦点时闲置隐藏。

## 当前测试包与发布

当前 Windows x64 便携候选来自 2026 年 11 月 29 日的主线提交 `4cf4847`。候选 ZIP 和源码快照保存在本地 `artifacts/`，下载路径、SHA-256 和历史候选见[发布入口](docs/implementation/release-status.md)。

生成新的独立测试包（PowerShell 7，仓库根目录）：

```powershell
pwsh -File build/testing/publish-candidate.ps1 -HdrMediaDirectory artifacts/p3-00-retest-20261029/media-hdr -P104MediaDirectory artifacts/p3-00-retest-20261029/media-p1-04 -PackageLabel veyra-candidate -PackageTitle 'Veyra 候选测试包'
# 记录最终目录运行结果，将本机日志移到包外后核验内容并封包：
pwsh -File build/testing/seal-candidate-package.ps1 -PackageDirectory <返回的目录>
```

脚本在 `artifacts/candidates/` 创建带日期、时间与唯一标识的目录及源码快照，封包脚本核对原生/托管许可、素材和 ZIP 条目。输入素材须先生成并核验，步骤见 [测试与发布工具](build/testing/README.md)。`sourceDirty=true` 时必须使用对应快照，不能仅以基线提交替代；封包只证明内容一致性，GUI 或回归未通过时仍须明确标为待验证候选。原 Phase 1 脚本保留兼容入口。

完整解压后，直接运行 `MpvShell.App.exe` 使用默认日志；双击 `Start-Debug.cmd` 开启详细日志，测试后关闭应用，在 `Test-Notes.txt` 填写复现步骤，再运行 `Collect-Logs.cmd` 收集日志。包内 `README-测试说明.md` 提供具体操作。底层发布脚本仍为 `build/testing/publish-mvp.ps1`，生成单独目录时应显式传入 `-OutputDirectory`，其历史默认目录不代表当前发布入口。

## 验证与进度

- [Phase 3 工作包与验收标准](docs/implementation/phase-3-plan.md)
- [Phase 3 当前进度](docs/implementation/phase-3-progress.md)
- [Phase 2 工作包与验收标准](docs/implementation/phase-2-plan.md)
- [Phase 2 当前进度](docs/implementation/phase-2-progress.md)
- [Phase 1 工作包与验收标准](docs/implementation/phase-1-plan.md)
- [Phase 1 完成记录与限制](docs/implementation/phase-1-progress.md)
- [当前发布包入口](docs/implementation/release-status.md)
- [Phase 0 进度与验收历史](docs/implementation/phase-0-progress.md)
- [SDR MVP 历史记录](docs/implementation/mvp-progress.md)
- [HDR/4K 实施与硬件记录](docs/implementation/hdr-4k-progress.md)
- [架构与原始验收要求](docs/architecture.md)
- [HTTP 与应用恢复测试工具](build/testing/README.md)

应用默认诊断日志位于 `%LOCALAPPDATA%\MpvShell\logs`，原生媒体日志对网络地址脱敏。“最近打开”保存于 `%LOCALAPPDATA%\MpvShell\recent-history.json`。旧版便携包也能读取这个文件中的最近列表，但用旧版重新保存历史会移除续播进度。[持久化记录](docs/implementation/evidence/P2-02-01-recent-history.md)

当前 Veyra 便携候选的实测环境为 Windows 11 10.0.26300 / RTX 3070。最低 Windows 版本、额外硬件、跨屏、触屏和其他 DPI 仍待实机验证。[未验证范围](docs/implementation/phase-3-progress.md#4-独立跟进与未验证范围)
