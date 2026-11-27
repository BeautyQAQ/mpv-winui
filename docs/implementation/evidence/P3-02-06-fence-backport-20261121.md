# P3-02 libmpv 同步对象修复回移

上一轮将停播后 Windows 默认堆增长定位到 libmpv 嵌入式 OpenGL 渲染。原版每帧创建同步对象，嵌入模式未进入释放它们的内部交换链路径。只跳过创建的隔离副本，将两次停播之间的默认堆已分配内存增量从 9.34 MiB 降到 0.15 MiB。本轮从锁定源码重建，按正式候选的发布流程复验。[此前调用栈与单点对照](P3-02-05-residual-native-heap-20261121.md)

## 回移与构建

回移 mpv 上游 `f74adc4243bd9e1a8ee96d187c939e6232510650`。在锁定的 v0.41.0 源码上，只在存在交换缓冲区回调时创建用于内部交换链深度控制的 GL fence。原补丁字节和前后 Git blob 已核对，重复执行构建可识别已应用的补丁。[上游修复](https://github.com/mpv-player/mpv/commit/f74adc4243bd9e1a8ee96d187c939e6232510650) · [原补丁复核](../../../artifacts/p3-02-memory/native-followup/residual-live-long-symbols/build-patch-verify-c7ce16a9/patch-verification.json)

本机隔离恢复的 LLVM/LLD 为锁定的 23.0.0git、提交 `53d18800eda3b7407e53366f27ca78e922c6e0db`。NASM 2.16.03 的压缩包和可执行文件均与锁定 SHA-256 一致。构建使用 Meson 1.9.2、Ninja 1.12.1、MSVC 14.51.36231。微软 SDK 使用 10.0.26100.7705 维护包，包含的 SDK 目录为 10.0.26100.0。ANGLE 使用原有的已验证发布 DLL，新 libmpv 编译时读取同一锁定提交的 EGL 头。静态依赖、源码和补丁归档按原锁定规则校验。[锁定依赖检出](../../../artifacts/p3-02-memory/native-backport-20261121/dependency-checkouts.json) · [归档校验](../../../artifacts/p3-02-memory/native-backport-20261121/wrap-cache-verification.json)

Windows 检出时的 CRLF 转换会使旧 seek 补丁解析失败，因此原生补丁统一以 LF 检出，并保留补丁上下文所需的行尾空格。构建入口将指定的 Ninja 同时传给 Meson。Harfbuzz 归档的长文件名由较短的隔离源码路径解包。上述调整保持锁定的源码内容和编译选项。

最初使用的 SDK 10.0.26100.1 C 头文件将 `NAN` 定义为内联函数调用，无法在 Clang 的静态滤镜表初始化中使用。切换到同系列维护包，验证静态初始化，再使用新的构建目录完整重建，无旧 SDK 对象参与链接。Ninja 完成 2,920 步并链接 DLL。[SDK 编译复验](../../../artifacts/p3-02-memory/native-backport-20261121/toolchain/sdk/serviced-nan-smoke-7705/summary.json) · [正式原生构建日志](../../../artifacts/p3-02-memory/native-backport-20261121/build-mpv-190701.log)

新 `libmpv-2.dll` 为 32,123,904 B，SHA-256 为 `53C680209A3B512C09E409AA8F87151A077878E658BC96E4F543C1E1199F0A8C`，四 DLL 加载及 Client API 2.5 验证通过。原有 ANGLE 在 RTX 3070 上报告 EGL 1.5、OpenGL ES 3.0 和 D3D11。源码资产及锁定清单一起登记在独立分支提交 `b0da33c`。正式候选从该提交的干净工作树生成。[原生加载](../../../artifacts/p3-02-memory/native-backport-20261121/native-closure.log) · [ANGLE 初始化](../../../artifacts/p3-02-memory/native-backport-20261121/native-angle.log) · [原生导入](../../../artifacts/p3-02-memory/native-backport-20261121/native-imports.txt) · [候选源码身份](../../../artifacts/p3-02-memory/native-backport-20261121/release-source-identity.json)

反汇编核对了实际重建 DLL 的同步对象创建点。新代码除了原有的 `glFenceSync` 空检查，还在调用前检查交换回调，回调为空则跳过创建。工作区的补丁、构建入口、DLL 和散列清单与独立候选提交的对应文件一致。[重建 DLL 的调用点](../../../artifacts/p3-02-memory/native-backport-20261121/fence-rebuilt-disassembly.txt)

## 正式候选回归

| 测试对象 | 通过 | 失败 | 跳过 |
|---|---:|---:|---:|
| Debug 默认 | 562 | 0 | 11 |
| Debug 显式 | 571 | 0 | 2 |
| Release 默认 | 546 | 0 | 11 |
| Release 显式 | 555 | 0 | 2 |
| 最终目录实际交付二进制显式回归 | 555 | 0 | 2 |

Debug 和 Release 构建均为零警告、零错误。四组测试进程均退出 0。原基线脚本把显式轮的条件跳过计为验收未闭合，外层退出码为 1。两项分别是 HEVC Main10 的显式软件回退和旧款 Intel 的 TS 软件回退，本机未配置对应输入，此次跳过模式与前一轮一致。最终目录回归确认使用实际发布的二进制，临时替换的 35 个测试输出均还原。23 个固定媒体与清单哈希不变。[源码回归](../../../artifacts/p3-02-memory/native-backport-20261121/release-source/artifacts/backport-baseline/independent-verification.json) · [交付二进制回归](../../../artifacts/p3-02-memory/native-backport-20261121/release-source/artifacts/backport-candidate-binaries/result.json)

## 正式候选实播

两项实播均从 `MpvShell-veyra-fence-fix-20261121-192253-5e3395` 最终目录启动。使用默认解复用缓存。用户刷新后的同一媒体签名地址通过 HTTP 206 范围校验，总长度为 4,495,033,665 B。为了避免签名写入正式播放器的历史和日志，播放地址采用本机回环 HTTP 转发，同一内网源仍处理请求。本机转发验证了两处 32 B 范围的偏移、状态与总长。测试通过目标窗口先在无音轨样片上确认静音，再打开用户片源，样片阶段不纳入正式计时。HeapSummary 钩子只向受测进程加载，候选文件保持封包校验所用内容。[候选身份](../../../artifacts/p3-02-memory/native-backport-20261121/candidate-identity.json) · [新地址预检](../../../artifacts/p3-02-memory/native-backport-20261121/stream-preflight.json)

### 同进程两轮停播

PID 8220 从同一片源先后播放 481.99、480.21 秒，分别保持停止状态 180.89、180.25 秒。应用以退出码 0 结束，日志确认窗口资源和渲染资源均已释放。两个停播窗口均为停播后第 40–110 秒，每个指标有 7 个同 PID、同阶段的有效样本。以下为中位数，单位为 MiB。

| 指标 | 第一停 | 第二停 | 增量 |
|---|---:|---:|---:|
| 进程私有字节 | 490.37 | 499.58 | +9.21 |
| 进程工作集 | 497.13 | 509.96 | +12.82 |
| 默认堆已分配 | 248.16 | 248.45 | +0.29 |
| 默认堆已提交 | 296.57 | 366.63 | +70.06 |
| .NET 堆已提交 | 37.30 | 41.86 | +4.55 |

正式重建版的默认堆已分配量增幅较此前未修复的默认缓存组的 9.59 MiB 明显降低，也与之前的单点隔离结论一致。原版对照和本次的应用自动化与采样启动方式略有差别。本次默认堆已提交量与进程私有字节仍增加，两种统计口径分别报告，不能直接相加。[正式两轮记录](../../../artifacts/p3-02-memory/native-backport-20261121/release-stream/repeated/playback-summary.json) · [停播窗口复算](../../../artifacts/p3-02-memory/native-backport-20261121/release-stream/repeated-analysis.json)

### 连续播放与资源趋势

北京时间 19:50 至 21:06，由独立进程 PID 12800 连续播放 4,561.52 秒，媒体位置由 0.167 秒推进至 4,561 秒。采到 2,233 次位置推进并记录到 109,200 帧呈现。应用日志无提前结束或播放失败，进程与资源采样均退出 0。长播中核对了实际加载的四个原生模块，路径和散列均与候选清单一致。应用正常释放渲染和窗口资源，防睡眠守护退出，本机转发端口停止监听。两项实播均清除了仅由测试产生的播放历史。Windows 应用崩溃、挂起、目标进程 .NET 异常、系统电源转换及显示驱动重置查询均为 0。[长播运行记录](../../../artifacts/p3-02-memory/native-backport-20261121/release-stream/continuous/playback-summary.json) · [进程模块核对](../../../artifacts/p3-02-memory/native-backport-20261121/release-stream/continuous/loaded-modules.json) · [Windows 事件](../../../artifacts/p3-02-memory/native-backport-20261121/release-stream/continuous/windows-events.json)

按实际播放阶段计时，预热 15 分钟后使用四个连续 15 分钟窗口。外部资源和进程内默认堆各采集 457 条，每个统计窗口各有 90 条，窗口内最大间隔约 10.02 秒。原始资源样本无计划点遗漏，其中 3 条 GPU 计数器值缺失，私有字节和所列内存指标均齐全。以下为中位数，单位为 MiB。

| 播放时段 | 进程私有字节 | 工作集 | 默认堆已分配 | 默认堆已提交 | .NET 堆已提交 |
|---|---:|---:|---:|---:|---:|
| 15–30 分钟 | 1,360.58 | 675.54 | 385.54 | 421.02 | 49.70 |
| 30–45 分钟 | 1,415.51 | 720.14 | 404.21 | 438.85 | 78.66 |
| 45–60 分钟 | 1,459.48 | 669.49 | 407.36 | 455.39 | 95.90 |
| 60–75 分钟 | 1,480.80 | 662.91 | 416.03 | 463.59 | 109.14 |
| 首尾窗口差 | +120.23 | −12.63 | +30.49 | +42.57 | +59.44 |

私有字节三个相邻窗口分别增加 54.93、43.97、21.33 MiB，Theil–Sen 斜率为 +168.09 MiB/h。旧版同片源记录为 +102.20 MiB、+118.01 MiB/h。旧版以资源采样起点划窗，本轮以确认播放起点划窗，两轮软件版本也不同。可确认私有字节增长在新候选上重现。工作集后两段下降，线程、句柄和 GDI/USER 对象窗口中位数持平，专用显存约 799–800 MiB。默认堆和 .NET 堆的提交量均增加，后续需用同进程的内存区域和调用栈证据定位增长来源。[正式复算](../../../artifacts/p3-02-memory/native-backport-20261121/release-stream/formal-analysis.json) · [旧版长播参考](P3-02-02-real-stream-soak-20261120.md)

## 封包与结论

正式便携 ZIP 逐项校验 695 个文件，源码快照校验 313 个文件。封包脚本再次验证四个原生 DLL 及 libmpv Client API 2.5。扫描测试报告、日志和样本等 21 份文本，片源签名标记为 0。[候选 ZIP](../../../artifacts/p3-02-memory/native-backport-20261121/release-source/artifacts/fence-candidates/MpvShell-veyra-fence-fix-20261121-192253-5e3395.zip) · [ZIP 校验](../../../artifacts/p3-02-memory/native-backport-20261121/release-source/artifacts/fence-candidates/MpvShell-veyra-fence-fix-20261121-192253-5e3395.verification.json) · [实播退出与封包核对](../../../artifacts/p3-02-memory/native-backport-20261121/release-stream/formal-verification.json)

RTX 3070 / D3D11 上，正式重建的 libmpv 已修复此前识别的每帧同步对象泄漏。约 76 分钟连续播放及正常退出已验证，长播进程私有字节增长保持待定位。修复提交保存在本地候选分支 `codex/libmpv-fence-backport`，主工作区同步了对应改动。
