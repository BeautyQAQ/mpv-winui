# P3-02 小缓存下的停播内存增量

前一轮用前向 16 MiB、回看 4 MiB 的解复用缓存隔离了大部分停播基线。第二次停播时，进程私有字节仍比第一次增加 18.07 MiB，Windows 默认堆已分配字节增加 9.61 MiB。两轮 11 秒短测能够定位 Matroska 缓冲及 NVIDIA 路径，8 分钟轮次的剩余分配需要同进程、同时间范围的证据。[前一轮调查](P3-02-04-native-memory-20261120.md)

## 深走查与播放尾段

在同一诊断程序、RTX 3070 和相同 HTTP 片源上保留小缓存，连续运行两轮各约 8 分钟播放与 3 分钟停播观察。两轮均通过应用自己的停止命令卸载媒体，保留窗口。默认堆走查只在已确认卸载的阶段启用，条目上限从 10 万增加至 200 万，持锁检查预算为 200 毫秒。本轮不发出堆优化请求。周期采样与上轮保持 10 秒间隔。

每轮末段独立附加目标 PID 的 Windows HeapTrace，断开后便进入自然停播的统计窗口。每份追踪以末次播放、首次停播及停播约 20 秒三个样本为同轮截点。两个追踪窗口之间有间隔，地址生命周期无法跨窗关联。每个窗能直接核对窗内发生的分配、释放和重分配。开窗前已创建、在窗内才释放的块，通常只能确认释放次数和释放方调用栈。只有重分配的事件能够在某些情况下补回旧尺寸。

PID 32368 的有效播放分别为 489.92、489.89 秒，末段解复用缓存中位数分别为 19.52、19.52 MiB。自然停播窗口内，进程私有字节从 287.67 增到 337.11 MiB，默认堆已分配从 64.79 增到 73.09 MiB，默认堆已提交从 111.21 增到 129.89 MiB。另一组先前对照的私有字节增量为 18.07 MiB，整进程的增量随轮次变化较大。两次实验都看到约 8–10 MiB 的默认堆已分配增量。[播放摘要](../../../artifacts/p3-02-memory/native-followup/residual-cache16/memory-summary.json) · [自然窗口与走查](../../../artifacts/p3-02-memory/native-followup/residual-cache16-analysis.json)

两轮停播约 51 秒时的默认堆走查均完整，分别枚举 259,391、345,425 个堆条目，持锁约 18、22 毫秒。表中为第二轮减去第一轮。

| 已占用块大小 | 净增块数 | 净增 MiB |
|---|---:|---:|
| 0–64 B | 26,241 | 0.812 |
| 65–256 B | 36,202 | 3.518 |
| 257–1,024 B | 12,050 | 3.965 |
| 大于 1,024 B | 22 | 0.320 |
| 总计 | 74,515 | 8.615 |

不超过 1 KiB 的占用块贡献 96.3% 的字节增量。更晚的完整停播走查复现了这一分布。停播约 51 秒时，走查得到的空闲块由 41.08 增至 49.39 MiB，堆区域已提交同时增加 18.68 MiB。块大小统计反映停播两截面的占用情况。

两份尾段记录各在首个停播样本约 29 秒前开始，并覆盖到停播约 20 秒。分别回放 7,351,712、7,189,149 条目标堆事件，采集和索引均报告零丢失。这两段里，同一 Matroska 缓冲栈在停止时仍留下约 12 MiB，另有同一 WinUI 分配栈各留下约 0.8 MiB。后者是这两段内新分配的存活量，跨整个 8 分钟轮次的增量需要连续计账。[第 1 轮尾窗](../../../artifacts/p3-02-memory/native-followup/residual-cache16-tail1-etl/decoded/heap-replay.json) · [第 2 轮尾窗](../../../artifacts/p3-02-memory/native-followup/residual-cache16-tail2-etl/decoded/heap-replay.json) · [采样与事件审核](../../../artifacts/p3-02-memory/native-followup/audit-residual-cache16.json)

微软匹配符号将 WinUI 栈定位到 `BindingExpression::SourceChanged → UpdateTarget → GetValue`，最后从属性提供器重新读取绑定值，并经 CRT `aligned_malloc` 分配。该栈两轮首停时分别保留 816,990、840,987 B，各自到约 20 秒停播尾点均无变化。两个窗口都观察到这条栈主要在播放和卸载过程中分配。WinUI 与 CRT 之间有三个未映射帧，无法由调用栈直接识别某一个托管 getter。[二进制和符号映射](../../../artifacts/p3-02-memory/native-followup/residual-winui-symbols/summary.json)

## 两轮连续调用栈

使用同一个逐 PID HeapTrace 会话，实时消费堆事件和分配调用栈，复用先前通过离线 ETL 验证的重分配归并和生命周期账本。只保存截点聚合、事件丢失和开销计数。两轮之间会话持续开启，比较首次确认各轮停播之后第 50 秒的账本。采集窗口从播放器启动进入首次播放之前开始。开启追踪前的存活块和直接虚拟内存仍在账本范围之外。

真实短测先处理 9,580,760 条事件，四个相位截点准确对齐，系统、解码和实时缓冲区丢失计数均为零。观察进程占用约 22.4 秒 CPU，观察到的私有字节峰值约 785 MiB。长轮使用相同的采集和计账逻辑。[真实短测](../../../artifacts/p3-02-memory/native-followup/residual-live-smoke-trace/heap-replay.json)

原版 libmpv 的小缓存组 PID 32276 连续追踪两轮，共处理 370,974,577 条目标堆事件。两次停播切点均准确落在首个停播样本后 50 秒，系统、解码和实时缓冲区丢失均为零，无时间倒退和未决地址碰撞。账本内默认堆存活量从 70,770,673 增到 80,407,321 B，净增 9,636,648 B（9.19 MiB）。附近的独立 HeapSummary 样本报出 +8,627,275 B。独立采样比账本截点早约 1.2 秒，且计入追踪开始前的堆状态，两个读数用来对照量级。

| 分配栈首个非通用分配器模块 | 默认堆净增 |
|---|---:|
| D3D11 | 4,136,078 B |
| NVIDIA 用户态驱动 | 2,921,498 B |
| ANGLE `libGLESv2.dll` | 2,165,117 B |
| 三项合计 | 9,222,693 B（净增的 95.7%） |
| libmpv | 605,968 B |
| WinUI | −12,563 B |

最大的 D3D11 调用栈在第一停有 11,967 块，全部原样留到第二停，又新增 11,983 个 344 B 块，无释放或重分配。另外三条 NVIDIA / ANGLE 栈有同样的旧块保留量和新增长数量。Matroska 原 6,288 块在第二轮期间整批替换，WinUI 的属性绑定回算栈也几乎整批替换。短窗里见到的 WinUI 调用能留下分配，这次整轮比较显示该路径净减 10,947 B。[连续账本](../../../artifacts/p3-02-memory/native-followup/residual-live-long-trace/heap-replay.json) · [独立复核](../../../artifacts/p3-02-memory/native-followup/residual-live-long-trace/roadmap-independent-audit-final.json)

## 未回收的每帧同步对象

实际加载的 libmpv 在 `ra_gl_ctx_submit_frame` 为每个提交帧调用 `glFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0)`，然后把返回值存入 `vsync_fences`。实际加载的 ANGLE 将其转换为 `D3D11_QUERY_EVENT`，精确匹配的 D3D11 PDB 将栈解析为 `CDevice::CreateQuery_Worker` 和 `ID3D11Query1` 的构造路径。[二进制、符号与源码复核](../../../artifacts/p3-02-memory/native-followup/residual-live-long-trace/render-fence-provenance.json) · [ANGLE Fence11](https://github.com/google/angle/blob/736ed80c7552a4b267bd54a282b971aa4555cb3e/src/libANGLE/renderer/d3d/d3d11/Fence11.cpp#L22-L40)

Veyra 使用 libmpv 的嵌入式 OpenGL 接口。应用在外部提交交换链，再调用 `mpv_render_context_report_swap`，后者只更新计数和唤醒线程。回收 `vsync_fences` 的等待和删除循环在 libmpv 的内部交换函数；外部呈现模式没有进入这条路径。因此该模式每帧创建的同步对象在两次媒体卸载之间累积。OpenGL 其他用途的同步对象有各自的释放路径。[每帧提交](https://github.com/mpv-player/mpv/blob/41f6a645068483470267271e1d09966ca3b9f413/video/out/opengl/context.c#L227-L248) · [内部交换回收](https://github.com/mpv-player/mpv/blob/41f6a645068483470267271e1d09966ca3b9f413/video/out/opengl/context.c#L268-L297) · [嵌入模式](https://github.com/mpv-player/mpv/blob/41f6a645068483470267271e1d09966ca3b9f413/video/out/opengl/libmpv_gl.c#L39-L50) · [外部呈现通知](https://github.com/mpv-player/mpv/blob/41f6a645068483470267271e1d09966ca3b9f413/video/out/vo_libmpv.c#L429-L437)

mpv 上游已在提交 `f74adc4243` 修复相同问题，只有存在内部交换回调才创建这组同步对象。原提交的补丁已针对项目锁定源码通过应用检查。正式修复可以回移该提交并从锁定源码重建原生依赖包。[mpv 上游修复](https://github.com/mpv-player/mpv/commit/f74adc4243bd9e1a8ee96d187c939e6232510650) · [原补丁验证记录](../../../artifacts/p3-02-memory/native-followup/residual-live-long-symbols/findings.md)

隔离副本只把上述创建及入队分支跳转到其已有的跳过路径，保留其余刷新和 OpenGL 同步；同步更新副本清单中的 DLL SHA-256。398 个文件逐项核验，变化限于隔离副本的这一个 DLL 及其加载清单。复测仍使用小缓存、同片源和同一套连续计账，测试包仅用于验证这个因果关系。[诊断副本清单与二进制差异](../../../artifacts/p3-02-memory/native-followup/fence-ab/build-provenance.json)

## 单点隔离结果

原版 PID 32276 和隔离版 PID 13284 都完成两轮，每轮有效播放约 490 秒，播放末段的缓存中位数均约 19.5 MiB。原版与隔离版会话日志都至少记录 23,700 次呈现，渲染尺寸和输出格式的采样分布一致。两个进程均正常关闭。下表取停播后第 40–110 秒自然窗口的中位数，单位为 MiB。

| 指标 | 原版 | 跳过每帧内部同步对象创建 |
|---|---:|---:|
| Windows 默认堆已分配 | 69.59 → 78.93（+9.34） | 61.62 → 61.77（+0.15） |
| Windows 默认堆已提交 | 114.67 → 137.07（+22.40） | 107.21 → 116.96（+9.76） |
| 进程私有字节 | 317.39 → 343.26（+25.86） | 294.62 → 325.47（+30.85） |
| .NET 堆已提交 | 38.01 → 57.62（+19.61） | 38.29 → 58.23（+19.95） |

两组 12 份停播走查均完整。早段走查的占用块增量由 75,039 块、10,240,178 B 降至 3,701 块、531,333 B。中段和末段也观察到同方向回落。默认堆活跃分配增量的降低得到周期采样和完整走查两套证据支持。隔离版两次停播的私有字节绝对水平较低，同一进程的私有字节仍逐轮增加。[匹配阶段比较](../../../artifacts/p3-02-memory/native-followup/fence-ab/stop-comparison.json) · [回归与系统事件](../../../artifacts/p3-02-memory/native-followup/fence-ab/run-audit.json)

隔离版长追踪处理 372,498,389 条目标堆事件，两个停播截点准确对齐，三项丢失和时间倒退计数均为零。第二处截点前出现一笔未决地址冲突，报告保留 `partial`。可见的 D3D11、NVIDIA、ANGLE 三类分配栈净增从原版 9,222,693 B 降至隔离版 294,378 B。隔离二进制的跳转直接避开已定位的创建调用点。完整堆走查的结论独立于这笔追踪冲突。[原长追踪](../../../artifacts/p3-02-memory/native-followup/residual-live-long-trace/heap-replay.json) · [隔离长追踪](../../../artifacts/p3-02-memory/native-followup/residual-fence-omit-trace/heap-replay.json)

同一隔离版再做两轮约 11 秒实播短复核，处理 9,964,792 条目标堆事件，四个截点准确对齐，零丢失、零时间倒退、零未决地址冲突。五个测试进程均正常退出，采集会话已释放，最近播放记录一致。[隔离短复核](../../../artifacts/p3-02-memory/native-followup/residual-fence-omit-smoke-trace/heap-replay.json) · [本轮退出和历史核对](../../../artifacts/p3-02-memory/native-followup/verification-residual.json)

本轮定位并验证了默认堆的主要泄漏路径。正式应用仍需以源码回移上游补丁、重建和核对原生包后复测。整进程私有字节逐轮增长以及前次 76 分钟播放后段的趋势，留待正式构建复核。
