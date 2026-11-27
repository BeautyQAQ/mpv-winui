# P3-02 Matroska 临时索引增长定位

## 原片与基线

流媒体通过原有的内网源读取，范围校验和文件头检查得到相同的 4,495,033,665 字节。容器为 Matroska，含一条 3840×1608 24 fps HEVC Main 10 HDR 视频、六条音轨及一条 ASS 字幕。基线沿用界面通知修复 `e032ef8`，只加数值型解复用缓存诊断，libmpv 与上一轮正式候选一致，保持默认前向／回看缓存 150／50 MiB。[原片格式](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/real-cache-default-20261122/stream-format.json) · [诊断版身份](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/cache-probe-source/artifacts/cache-probe-identity.json)

源文件在偏移 4,494,975,750 处有一个 Cues 元素，元素内容为 57,908 字节。2,630 个定位点有序，Cluster 偏移都在文件范围内，头、中、尾抽样指向真实 Cluster。这是 SeekHead 中唯一位于首个 Cluster 之后的条目。锁定 libmpv 在这种情况下为避免远程打开时的跳转而延迟读取 Cues。顺序播放时会对各轨关键帧建立增量索引，索引独立于解复用数据包缓存。[原片 Cues 校验](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/ebml-probe/original-stream-cues.json)

## 两次重分配的证据

同一进程 PID 3884 的两段原生 HeapTrace 各识别出一次具有相同调用栈的大块重分配，Windows 默认堆提交的相邻读数增量与各自的请求净增逐字节一致。同期 .NET 提交量未变，实际解复用缓存总量分别减少约 0.17、0.43 MiB。

| 实际播放秒数所在采样间隔 | 请求字节数变化 | 请求净增 | 默认堆提交量增加 |
|---|---:|---:|---:|
| 755–765 | 8,388,624 → 16,777,232 | 8 MiB | 8 MiB |
| 1,995–2,005 | 16,777,232 → 33,554,448 | 16 MiB | 16 MiB |

精确链接映射及实际 DLL 指令把返回地址 `0x3C956` 对应到 `demux/demux_mkv.c:1020`，即 `cue_index_add` 对 `mkv_d->indexes` 的 32 字节元素数组扩容。两窗分别处理 4,822,777 和 5,310,178 条目标事件，各两个采样切点准确，捕获、消费和实时缓冲丢失均为 0。两窗晚切点各有一处未决地址碰撞，整窗保持部分结果标记，结论限定于能分别匹配旧请求和新请求大小的这两次重分配。[单次重分配复算](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/real-cache-default-20261122/index-reallocation-evidence.json) · [精确链接映射校验](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/exact-native-link-map/native-map-verification.json)

基线播放 2,281.32 秒，随后停播 180.74 秒，应用和采样器均退出 0。停播第 40–100 秒的进程私有字节中位数为 493.78 MiB，默认堆活动分配为 256.60 MiB。首个内存地图观察器因播放器原子换写状态文件时的共享冲突中止，保留已采到的四个有效切点，修正后新增观察器采齐三个停播切点。主采样和两个 HeapTrace 不依赖该观察器。[基线播放与停播](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/real-cache-default-20261122/continuous/playback-summary.json) · [基线复算](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/real-cache-default-20261122/heap-cache-comparison.json)

## Cues 预读试验

新代码在首块探测后预读唯一被延迟的 Cues，保留首个回退定位点，并恢复播放读位。诊断补丁默认关闭，专用测试 DLL 在独立目录启用。应用及托管 DLL 均与基线逐字节一致，运行时只替换 libmpv 和对应散列清单。验证使用同一个原片、同一缓存配置。[诊断补丁](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/cues-prototype/mpv-matroska-opt-in-preload-cues.patch) · [试验二进制身份](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/cues-trial-identity.json)

基线和试验 DLL 各测试尾部有效、前置有效、缺失、尾部损坏四种本地 Cues 布局。测试器确认有效尾部组在启用时预读，其余组按原本的读取或回退路径播放。每次测试均完成向前及向后精确跳转，16 次落点均在 0.2 秒容差内。初版测试器误设锁定 DLL 未编译的脚本选项，第二版对无时长直播容器使用了超过初始时长估计的目标位置，复验按实际媒体语义调整了入口和目标。[本地矩阵最终回执](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/cues-fixture-results-v3/fixture-results.json)

试验版通过 HTTP 206 从偏移 4,494,975,750 读取尾索引，再从偏移 43,633 恢复播放。该请求出现在首个播放采样前。基线和试验版分别播放 2,281.32、2,281.89 秒，再停播 180.74、180.43 秒。各采 247 条资源数据，无计划点漏采，应用与采样器均退出 0。两组均记录 54,600 帧、1658×1084 HDR 渲染面，渲染资源、防睡眠、本机转发均正常释放。Windows 崩溃、挂起及显示驱动重置查询为 0。[原片 A/B 核验](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/cues-ab-verification.json)

试验版两个对应的 HeapTrace 窗处理了 4,795,797 和 5,185,721 条目标事件，零事件丢失、零地址碰撞，没有记录到基线的两次大块重分配。下表比较第 5–7 分钟与第 34:10–35:10 的中位数差值，单位为 MiB。[两组差值复算](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/matroska-cues-ab-deltas.json)

| 指标 | 基线 | 试验版 |
|---|---:|---:|
| 进程私有字节增加 | 39.19 | 21.77 |
| 默认堆活动分配增加 | 29.98 | 6.34 |
| 默认堆提交增加 | 46.79 | 21.31 |
| 晚段实际缓存总量 | 199.92 | 200.01 |
| 停播 40–100 秒私有字节 | 493.78 | 472.68 |

该片源的两处阶跃已在预读试验中消失，剩余增长仍需观察。顺序两次运行从进程启动到首次确认播放为 15.18、20.52 秒，样本包含当前网络和启动准备的变化。尾部首次读取额外产生两个范围请求，正式启用前需要验证 HTTP 故障恢复。

## HTTP 故障与独立连接修订

首次 Cues 请求返回 `503` 及 `Content-Length: 0` 时，第一版试验的原播放连接在回到旧读位后仍处于 EOF。改用不带 Content-Length 的同状态响应时可以启动，随后显式跳转重新读取 Cues 并通过。锁定 FFmpeg 的 `http_seek_internal` 出错路径恢复了连接、偏移和读取缓冲，同时保留了更新后的文件长度。测试器也改为把音视频均为 EOF 的重启判失败，避免把短时显示的跳转目标误算为实播。[故障复验](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/cues-seek-smoke/fault-recheck-20261122-160150/)

修订版为 HTTP(S) Cues 预读使用独立连接。核对文件长度后，只有声明内容不超过 1 MiB、读齐并通过解析的索引才会生效。原播放连接与读位不参与预读。源码默认关闭，隔离试验运行时才开启。正常响应和首次 503 均通过。单次失败组正常启动，显式跳转重新请求索引得到 206，随后准确跳到第 21、6 秒。对持续 503，两版均正常启动，后续显式跳转触发旧路径时仍可能失败，锁定原版同条件可复现。[修订版补丁](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/cues-prototype-v2/mpv-matroska-preload-cues-v2.patch) · [单次 503 验证](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/cues-isolated-once-503/verification.json) · [持续 503 原版对照](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/cues-seek-smoke/locked-stock-persistent-503-20261122-160606/locked-control-comparison.json)

修订版 PID 36436 在原片播放前通过第二条 HTTP 连接取得尾部 Cues，随后连续播放 901.78 秒、停播 120.12 秒，采样 103 条，无遗漏。第一处扩容前后的窗口中，默认堆活动分配中位数由 360.28 变为 361.39 MiB，提交量均为 394.98 MiB，实际总缓存由 199.32 变为 199.57 MiB。播放器、采样器、防睡眠和本机转发正常收尾。此次覆盖第一处扩容，第二处扩容的规避由第一版 38 分钟对照验证。修订版重新通过了四类本地素材的前后跳转，保存在隔离试验目录，正式候选尚未启用。[修订版原片复验](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/real-cues-isolated-20261122/verification.json) · [对应窗口复算](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/real-cues-isolated-20261122/heap-cache-comparison.json) · [修订版本地矩阵](../../../artifacts/p3-02-memory/native-backport-20261121/growth-profiling/cues-isolated-fixture-results/fixture-results.json)
