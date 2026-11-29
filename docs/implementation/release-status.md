# 候选测试包与历史发布入口

> 当前 Windows x64 便携候选来自 2026-11-29 的干净主线 `4cf4847`。包内 DLL 固定素材回归与独立解压后的实窗验收均在 Windows 11 / RTX 3070 上通过。[候选验收](evidence/P3-03-03-veyra-candidate-20261129.md)

## 1. 当前候选及前次记录

### 当前主线便携候选（2026-11-29）

| 项目 | 验收记录 |
|---|---|
| Windows x64 自包含便携包 | [下载 Veyra 候选 ZIP](../../artifacts/candidates/MpvShell-veyra-candidate-20261129-202910-23ca6c.zip)，134,976,144 字节，695 个文件逐项核验 |
| ZIP SHA-256 | `E05DFA4207750B4C670EB32B217CAC136C0F79E2DFDBF09771B28B92F76F0368` |
| 冻结源码 | [源码 ZIP](../../artifacts/candidates/MpvShell-veyra-candidate-20261129-202910-23ca6c-source.zip)，329 个文件，干净提交 `4cf484774a11da2e5678d4e81fb3f0c4ddfd0d1d`，SHA-256 `3D06367DF6FFB387D4103A6124BBA0EDB72DBB507F484C7BF68CB76EB4BC401E` |
| 实测环境 | Windows 11 专业版 `10.0.26300`、RTX 3070、驱动 `32.0.16.2124`。保留已验证的 libmpv 同步对象修复 |
| 交付回归 | 固定素材 579 项通过、0 失败、2 项旧 Intel 专用场景跳过。[本轮验收](evidence/P3-03-03-veyra-candidate-20261129.md) |
| 包身份 | [逐项封包核验](../../artifacts/candidates/MpvShell-veyra-candidate-20261129-202910-23ca6c.verification.json) · [独立解压核验](../../artifacts/p3-veyra-candidate-20261129/post-seal-verification.json) |

完整解压后运行 `MpvShell.App.exe`。

### 1.1 同步对象修复候选（2026-11-21）

| 项目 | 当前值 |
|---|---|
| 便携候选 ZIP | [Veyra Windows x64 修复候选](../../artifacts/p3-02-memory/native-backport-20261121/release-source/artifacts/fence-candidates/MpvShell-veyra-fence-fix-20261121-192253-5e3395.zip)，134,964,671 字节，校验 695 个文件 |
| ZIP SHA-256 | `298D9AF72DA3E27634503B52AA3FDB289097750A7DB743387EA060BF601C1AC4` |
| 冻结源码 | 本地分支 `codex/libmpv-fence-backport` 的干净提交 `b0da33cddc6474004e923f982fa8a541b91a600d`。[源码快照](../../artifacts/p3-02-memory/native-backport-20261121/release-source/artifacts/fence-candidates/MpvShell-veyra-fence-fix-20261121-192253-5e3395-source.zip)，313 个文件，SHA-256 `ED65FA8DD0855F937CA35EF673188C3BE67B1D145F310C7A2FE59B8BA6FF0552` |
| 环境及回归 | Windows x64 Release 自包含。Windows 11 `10.0.26300` / RTX 3070 / 驱动 `32.0.16.2124`。交付二进制 555 通过、0 失败、2 条件跳过，跳过明细见 [验证记录](evidence/P3-02-06-fence-backport-20261121.md#正式候选回归) |
| 实播及跟进 | 两轮停播间默认堆已分配增量 +0.29 MiB。连续播放约 76 分钟、457 条资源样本、应用和采样退出码均为 0。长播私有字节中位数首尾窗 +120.23 MiB。[验证记录](evidence/P3-02-06-fence-backport-20261121.md) |
| 封包 | [逐项核验报告](../../artifacts/p3-02-memory/native-backport-20261121/release-source/artifacts/fence-candidates/MpvShell-veyra-fence-fix-20261121-192253-5e3395.verification.json) |

完整解压后运行 `MpvShell.App.exe`。本地候选的验证范围为本机回归、同步对象修复及流媒体复验。

### 1.2 2026-11-20 前次 Veyra 候选（当时发布范围通过）

| 项目 | 当前值 |
|---|---|
| 便携候选 ZIP | [下载 Veyra Windows x64 候选](../../artifacts/candidates/MpvShell-veyra-candidate-20261120-151402-082bc4.zip)，134,964,584 字节，695 个文件全部通过封包和重新解压校验 |
| ZIP SHA-256 | `A178D024357C1B24EAE204ECC2EC9A6DB8808BD13D4198E76DF9A7CF332A1C6A` |
| 冻结源码 | 干净 `ac2fad81bced2267358a70e36b4206cb9c7b5027`。[源码快照](../../artifacts/candidates/MpvShell-veyra-candidate-20261120-151402-082bc4-source.zip)，312 个文件，19,575,419 字节，SHA-256 `B764F3CACD85A1E25735577FC40D000E0EF1771C2C6E038A3D21C6FBAE64B57D` |
| 配置与环境 | SDK `10.0.404`，Windows `win-x64` Release 自包含，Windows 11 `10.0.26300` / RTX 3070 / 驱动 `32.0.16.2124` |
| 包内功能 | Veyra 名称和标志，播放闲置时三栏联动隐藏，系统主题界面以及已有的旧 Intel HEVC 兼容修复 |
| 回归 | Debug 默认 560/0/11、固定素材 569/0/2。Release 默认 544/0/11、固定素材 553/0/2。交付二进制固定素材 553/0/2。数字依次为通过、失败、跳过，两项固定素材跳过均为旧 Intel 专用 |
| 短测与实窗 | 同源码 Debug 同进程 2 轮、24 动作及两项恢复场景通过。候选目录通过三栏隐藏和唤回、全屏、停止重播、换片、正常退出和重启历史恢复 |
| 后续 P3-02 | 同一 ZIP 解压版连续播放约 76 分钟，153 个资源样本齐全，退出 0。私有内存和工作集的区间中位数逐段上升。[流媒体长测](evidence/P3-02-02-real-stream-soak-20261120.md) |
| 封包及证据 | 4 份原生 DLL、35 份原生许可证来源、26 项 NuGet 许可证和 15 份随包素材通过校验。[本轮验收](evidence/P3-03-02-veyra-candidate-20261120.md) |

完整解压后运行 `MpvShell.App.exe`。包内 `Acceptance-20261120.md` 记录本轮验证范围，实窗日志和截图保存在包外。

### 1.3 2026-11-13 历史候选（当时发布范围通过）

| 项目 | 当前值 |
|---|---|
| 包名 / 最终目录 | `MpvShell-phase3-ui-candidate-20261113-233547-b4d96c`，位于 `artifacts/candidates/` |
| 主 ZIP | [下载新版 UI 候选](../../artifacts/candidates/MpvShell-phase3-ui-candidate-20261113-233547-b4d96c.zip)，134,898,994 字节，692 个文件条目核验通过 |
| ZIP SHA-256 | `AEB69F366E99272C5B5E177ECFE27EF4462992B51E06339938F5189D325F8BF9` |
| 源码 | 干净 `2d44dbd822e565640a1e94bba5bb3c8160e73b0c`，`sourceDirty=false`；本轮产品源码未改 |
| 配置与环境 | SDK 10.0.404、.NET 10.0.15 与 WinUI 自包含，Release `win-x64`；Windows 11 10.0.26300 / RTX 3070 / 驱动 32.0.16.2124 |
| 源码快照 | [305 文件源码 ZIP](../../artifacts/candidates/MpvShell-phase3-ui-candidate-20261113-233547-b4d96c-source.zip)，19,522,178 字节，SHA-256 `70A8653EA5B715E26540AFC74CFE0B402ECE92B588D7ECB9E5316049AB39751E` |
| 内容 | 系统主题 UI、图标控制条、链接 Flyout、Phase 2 功能和旧 Intel HEVC 兼容修复；旧 11 月 5 日候选不含本次 UI |
| 两配置回归 | 构建均 0 警告/错误；默认 Debug 558/0/11、Release 542/0/11，显式 567/0/2、551/0/2，194 项构建输入一致 |
| 实际候选 DLL | 551/0/2，4 份 TRX、退出 0；35 份临时替换文件恢复，候选 DLL SHA-256 `2E937F6C9733C8D06842C9B0D589C8D1030939667DB7B3A51A0265AAF9053F84` |
| 跳过评定 | 两项旧 Intel 专用场景在 RTX 3070 不适用；严格 runner `allCommandsPassed=false` 保留，命令均退出 0，独立本机范围评定通过 |
| 短测 / 恢复 | 同进程 2 份媒体×2 轮，共 4 次媒体流程/24 动作、23.857 秒通过；`playing` 及启动加载中关闭模式通过，正常释放和历史恢复 |
| 最终目录 GUI | 播放/暂停/跳转、1.5×、停止重播、EOF、媒体信息、换片、F11/Esc、最近记录重启恢复且不自动播放通过；两次播放中关闭均退出 0 |
| 主题 | 同进程空闲首页浅深色切换、分别重开的链接弹窗通过；水生/沙漠高对比度轨道面板悬停/选中可读，沙漠另验键盘焦点，无需产品修复；本轮未重测窄窗 |
| 清理与限制 | 原浅色/无高对比主题及不存在的历史恢复，无残留播放器；GUI 呈现丢帧 2/8 原样保留，不作为性能通过；长期及额外矩阵不扩展 |
| 封包 | 692 ZIP / 305 源码文件、4 原生 DLL、35 份原生许可来源、26 NuGet 包、15 合成素材核验通过；194 构建输入及 23 媒体/清单哈希一致 |
| 证据 | [本轮验收与支持范围](evidence/P3-03-01-ui-candidate-20261113.md)、`artifacts/p3-ui-release-20261113/` |

运行日志与用户状态文件在包外。包内 `Acceptance-20261113.md`、README 验收状态及后补仓库文档在源码冻结后整理，不在冻结源码快照中；产品和 194 项构建输入保持对应。P3-03 只在本轮发布范围通过，P3-02 长测和资源趋势仍暂缓；工程最低 Windows 版本声明不等于实机支持认证，详见 [支持范围](evidence/P3-03-01-ui-candidate-20261113.md#6-支持范围与已知限制)。

### 1.4 2026-11-05 历史候选：当时 RTX 3070 范围通过

| 项目 | 当前值 |
|---|---|
| 主 ZIP | [下载候选测试包](../../artifacts/candidates/MpvShell-phase3-candidate-20261105-193728-2dc25a.zip)，134,883,056 字节，692 文件 |
| ZIP SHA-256 | `25452445ABAEACA940EB82342C29265AE4015A9B1E854E5A87844388BE3F17FE` |
| 源码 | 干净 `28ffe46aa87aba4a8fedfcc7bdf9f606c41fc5c0`，`sourceDirty=false`；SDK 10.0.403、Release win-x64 自包含 |
| 源码快照 | [303 文件源码 ZIP](../../artifacts/candidates/MpvShell-phase3-candidate-20261105-193728-2dc25a-source.zip)，SHA-256 `B07664C3C34A60A2696CB114B1898CC874421196B6DCD599BD33C6B930566FEB` |
| 内容 | Phase 2 功能、旧 Intel HEVC 兼容修复；两小时长测及额外硬件范围不扩展 |
| 两配置显式复验 | Debug 563/0/2、Release 547/0/2，构建均 0 警告/错误；194 项输入一致 |
| 实际候选 DLL | 547/0/2，4 份 TRX、退出 0；35 份临时替换文件按原哈希恢复 |
| 跳过与首次失败 | 两项旧 Intel 专用场景在 RTX 3070 不适用；严格 runner 原始 false 保留，单列本机评定；首轮误启用旧 Intel TS 场景的 563/1/1、547/1/1 保留 |
| 短测 | 同进程 2 轮、4 套媒体、24 动作通过；两项既有恢复/关闭模式通过；历史恢复 |
| 最终目录 GUI | 实际画面、暂停/恢复/跳转、停止重播、1.5×、换片、F11/Esc、最近记录重启恢复且不自动播放通过；两次退出 0，第二次播放中关闭 |
| 封包 | 692 ZIP / 303 源码文件、4 原生 DLL、35 份原生许可来源、26 NuGet 包、15 合成素材核验通过 |
| 证据 | [本轮验收](evidence/P3-00-07-current-candidate-20261105.md)、`artifacts/p3-00-release-20261105/`；包内 `Acceptance-20261105.json` 关联外部证据哈希 |

本机日志与历史备份在包外。后补验收文档独立提交，不修改已冻结源码 ZIP；本轮通过不表示 P3-02 长测或 P3-03 最终阶段验收完成。

### 1.5 2026-11-03 历史候选：当时本机回归及 GUI 通过，整体待验证

| 项目 | 当前值 |
|---|---|
| 包名 | `MpvShell-phase3-candidate-20261103-170050-5f9ed2` |
| 最终目录 | `artifacts/candidates/MpvShell-phase3-candidate-20261103-170050-5f9ed2/` |
| 主 ZIP | [下载候选测试包](../../artifacts/candidates/MpvShell-phase3-candidate-20261103-170050-5f9ed2.zip)，134,880,974 字节，693 个文件条目逐项核验 |
| 主 ZIP SHA-256 | `050A3DBEC608F0DB27CD789D40C28333695DDEEA1CF99EB81EBE633194578861` |
| 配置与功能 | Release / `win-x64`，.NET 10.0.14 与 WinUI 自包含；包含 Phase 2 功能 |
| 来源 | 干净 `18a85abe57d34abe3f59b45e623b50536a714a6a`，`sourceDirty=false`，SDK 10.0.403；本轮未改产品代码 |
| 源码快照 | [290 文件源码 ZIP](../../artifacts/candidates/MpvShell-phase3-candidate-20261103-170050-5f9ed2-source.zip)，SHA-256 `083E7E75106B0DDED6B8650CFBB81760CCE4F605050234BA7154BA57326CC2D8`；发布及 GUI 后逐项核对与当时工作区一致 |
| 原生与内容核验 | 4 DLL / AMD64 / Client API 2.5、临时及最终目录各 3 次会话烟雾通过；35 份原生许可来源、26 个 NuGet 包和 15 份素材核验通过 |
| 最终目录 GUI | GTX 1060 5GB / UU / console：播放与暂停继续、停止重播、0.5×/2×/0.25×、换片、最近记录无参重启恢复及不自动播放通过；三轮正常退出 0、资源按序释放，无残留进程，用户历史按原字节恢复 |
| 退出状态 | 前两轮 EOF 后关闭；第三轮补齐播放中停止/换片/正常关闭，实际关闭位置约 5.167/8 秒 |
| 包内结果 | `GUI验收结果.md`、`gui-acceptance.json`、`Test-Notes.txt` 登记前两轮及明确限制；第三轮在封包后补测，同一目录/二进制，包和内容清单保持不变，详见仓库证据 |
| 日志 | `MpvShell-phase3-candidate-Logs-20261103-170800-4de6e67f.zip` 收集前两轮；第三轮日志直接写到 `artifacts/p3-00/gui-20261103-final/run3-logs/`，均在交付目录外 |
| 本机完整回归 | Debug/Release 构建各 0 警告/错误；默认各 525 通过/0 失败/9 条件跳过，显式各 534 通过/0 失败/0 跳过，189 项构建输入及 22 处媒体/清单哈希前后一致 |
| 回归修正 | runner 实际删除空环境变量；最近记录测试使用 UI 线程上下文；倍速用例等待联合属性状态并回读原生值。前三次完整轮失败保留；产品代码未改，更新的测试与候选构建时源码快照分别登记 |
| 实际候选 DLL | 换入交付 DLL、不重新构建，从解决方案入口完成 534 通过/0 失败/0 跳过，4 份 TRX、退出 0；35 份临时替换文件按原哈希恢复，113 项产品输入与原候选快照匹配 |
| 包外回归登记 | [11 月 3 日本机回归补充清单](../../artifacts/candidates/MpvShell-phase3-candidate-20261103-170050-5f9ed2.regression-20261103.json) 关联原 ZIP/源码哈希及证据；693 ZIP 与 290 源码条目复核通过，包内封包时说明和原 ZIP 不改写，用户历史未变、无残留进程 |
| 回归边界 | 上述为 GTX 1060 / UU / console 结果。11 月 4 日已回到 940M / Intel 原设备，原二进制独立轮和最新两配置显式轮均复现崩溃；另有 ProcDump 附加轮无活动超时及可读挂起转储，详见 [原设备复验](evidence/P3-00-04-940m-device-revalidation.md)。未将其他机器通过写成旧设备故障修复 |
| 当前结论 | 本机回归及最终目录 GUI 缺口已补齐；整体仍为待验证候选，不替代历史已通过包，不表示 P3-00 / Phase 3 全部通过 |
| 证据 | [本机回归与故障诊断](evidence/P3-00-03-current-machine-regression.md)、[最终目录 GUI 验收](evidence/P3-00-02-candidate-final-directory-gui.md)；原始证据分别在 `artifacts/p3-00/closure-20261103-current-machine/`、`artifacts/p3-00/gui-20261103-final/` |

旧 ZIP 未随 Git 到本机，因此从当前干净提交生成新身份。主 ZIP 与源码快照不是 10 月 28 日原包；本篇和后补验收记录也不在构建时源码快照内。

### 1.6 2026-10-28 历史候选：当时待验证

| 项目 | 当时登记值 |
|---|---|
| 包名 | `MpvShell-phase3-candidate-20261028-121903-72991b` |
| 候选目录 | `artifacts/candidates/MpvShell-phase3-candidate-20261028-121903-72991b/` |
| 主 ZIP | [下载候选测试包（待验证）](../../artifacts/candidates/MpvShell-phase3-candidate-20261028-121903-72991b.zip)，134,886,266 字节，约 135 MB |
| 主 ZIP SHA-256 | `1767214D187DB69C42E95076793C0B99965029BA31EC0E11A9778BA17DAC6E89` |
| 配置与功能 | Release / `win-x64`，.NET 与 WinUI 自包含；包含 Phase 2 停止/倍速、持久化最近记录、时间轴及界面改进 |
| 来源 | `b9e4d2b560f8a96f6b206bfb6fbe418ced8d29af` 加本轮工具/文档，`sourceDirty=true`；产品源码未改；SDK 10.0.403 |
| 源码快照 | [288 文件源码 ZIP](../../artifacts/candidates/MpvShell-phase3-candidate-20261028-121903-72991b-source.zip)，逐项核验通过，SHA-256 `834235CE62C1D6AB19664EB8242EB4FA9A5141F27D3BF8C28C08651B720FD66A` |
| 原生与发布烟雾 | 四 DLL 与锁定清单及 AMD64 一致，实际加载成功、Client API 2.5；临时/最终目录各 3 次会话创建销毁通过 |
| 内容核验 | 主 ZIP 694 条目、源码 288 文件、35 份原生许可来源、26 个 NuGet 包、15 份素材全部核验；188 项构建输入与基线及当前工作区一致 |
| 包内状态说明 | `baseline-summary.json`、`baseline-evidence-sha256.json`、`候选验证清单.md` 明确未通过完整验收，包旁附 `.verification.json` 和 `.sha256` |
| 本轮默认回归 | Debug/Release 构建均 0 警告/错误，各 525 通过、0 失败、9 跳过 |
| 本轮显式回归 | 两配置各记录 529 项通过后在原生渲染调用发生 `0xC0000005`，命令退出 1，整轮失败 |
| 最终目录 GUI | 进程及窗口创建；工具无法绑定窗口，未验证实际画面/操作。只强制清理本次测试进程，未完成正常退出与重启验证；用户历史已恢复 |
| 日志 | `MpvShell-phase3-candidate-Logs-20261028-122552-18c04814.zip`；本机运行日志已移出候选目录，不进入交付 ZIP |
| 当时结论 | 待验证候选，不替代历史已通过包；原生崩溃/独立性能挂起与当时 GUI/正常退出缺口保留；11 月 3 日新候选 GUI 结果见上表，不改写本包历史 |
| 证据 | [P3-00 基线与候选记录](evidence/P3-00-01-baseline-and-candidate.md)、`artifacts/p3-00/` |

候选工具使用 `publish-candidate.ps1` 与 `seal-candidate-package.ps1`，默认输出 `artifacts/candidates/`，包名及日志前缀与历史 Phase 1 区分。封包报告只能证明文件内容和来源一致，不能关闭显式回归失败或替代 GUI 验收。包内源码快照保留构建当时状态，后补结果文档不改变该身份。

### 1.7 2026-10-29 RTX 3070 历史候选：当时范围通过

以下登记在 11 月 5 日从本地历史工作补回，保留当时包身份和测试范围。该包不含后续连续探针或 11 月 4 日兼容修复，不替代上方当前候选，也不代表本次同步重新执行包验收。10 月 29 日对旧设备的关闭状态属于当时决定，11 月 4 日实际兼容修复及收口见最新设备记录。

| 项目 | 当前值 |
|---|---|
| 包名 | `MpvShell-phase3-candidate-20261029-193719-e7d814` |
| 候选目录 | [修复后候选目录](../../artifacts/candidates/MpvShell-phase3-candidate-20261029-193719-e7d814/) |
| 主 ZIP | [下载当前候选测试包](../../artifacts/candidates/MpvShell-phase3-candidate-20261029-193719-e7d814.zip)，134,879,664 字节，约 135 MB，692 个文件 |
| 主 ZIP SHA-256 | `61CF2DF93E76D70A95A5FA1EE15090BBAC961B29F5CFA4173F07C260E1BA121C` |
| 配置与功能 | Release / `win-x64`，.NET 与 WinUI 自包含；包含当前 Phase 2 功能 |
| 来源 | `4df49f5214116d655a3ac096ce566b4a707d89f5` 加 EOF 探针、runner 环境清理修复及构建时进行中的本轮证据文档，`sourceDirty=true`；SDK 10.0.403 |
| 源码快照 | [289 文件源码 ZIP](../../artifacts/candidates/MpvShell-phase3-candidate-20261029-193719-e7d814-source.zip)，SHA-256 `F2758F6955145193D6D676F850726FB9C1F714B863AB5445529D38D28E095193` |
| 源码清单 SHA-256 | `25DAECA912FBEAE96A1EF909DCFF730B52930BAB187C3264A6E40B58BDA5E347` |
| 应用 DLL SHA-256 | `9F5B643E3C82B978930EA4BACB8C795C4D9270C2D05C9730B9E00F28649C2889` |
| 原生与发布烟雾 | 四 DLL 锁定哈希/AMD64/实际加载、Client API 2.5，临时与最终目录各 3 次会话创建销毁通过 |
| 素材与许可 | 15 份合成功能素材、26 个 NuGet 包许可/通知/元数据；用户视频及较大性能输入不进入分发目录 |
| 最终采用的回归 | Debug/Release 默认各 525/0/9、显式各 534/0/0，构建均 0 警告/错误；所采用两轮的 188 项输入及已记录二进制互相比对一致，候选按自身发布/源快照/GUI 身份验收 |
| 首次失败边界 | 首次 EOF 可选属性读取失败、修复后 All 轮 Release 默认 524/1/9 均保留；原 All closure 仍为 false，不写成四轮首次通过 |
| 本机有限稳定性 | 11 项短生命周期及两份用户视频完整 EOF 通过，均正常退出/释放；EOF 是 Debug 探针结果，不代替最终 Release 目录 GUI 验收 |
| 最终目录 GUI | 实际画面、播放暂停/恢复、停止重播、1.5×、TS→MP4、F11/Esc、最近保存/无参重启恢复/从记录打开、视频区域空格共 8 项通过 |
| 正常退出与清理 | 两次 Alt+F4 正常关闭、exit0，渲染/会话/窗口按序释放；原用户历史不存在已恢复，剩余 MpvShell 进程 0 |
| 封包核验 | 692 个 ZIP 文件与目录逐项 SHA-256 一致，289 源码文件及 35 原生来源/26 NuGet 包/15 合成素材/4 DLL 核验通过；外部报告为同名前缀 `.verification.json` |
| 包内摘要 | `Acceptance-20261029.json` 保存本轮验收摘要及 7 份外部证据哈希，重算全部匹配；完整运行日志留在包外 |
| 当时结论 | P3-00 在本轮 RTX 3070 范围内通过；仍为当前功能基线候选，不代表 Phase 3 完成。S4/S5 本机 R1 通过不关闭 PERF-02 历史归因，短时测试不代表长时间稳定性 |
| 证据 | [RTX 3070 复测](evidence/P3-00-02-rtx3070-retest.md)、`artifacts/p3-00-retest-20261029/` |

源码快照保存构建时的工作区身份，后补 EOF/GUI/封包结果与当前入口文档不在冻结快照中，不修改已生成源码 ZIP。940M/Intel 历史崩溃及关联挂起跟进已完成（2026-10-29 按用户要求关闭）；历史失败事实保留，关闭状态不代表根因已修复，也未新增实验结论。两份用户视频仅作为本机测试输入，不随包分发。

修复前候选 `MpvShell-phase3-candidate-20261029-192208-33265b` 保留，来自干净 `4df49f5`、`sourceDirty=false`、288 文件源码快照；未作最终 GUI/主 ZIP 验收，不作为当时最终候选。其源 ZIP、应用 DLL 等完整身份见 [本轮记录 §7](evidence/P3-00-02-rtx3070-retest.md#7-候选目录与来源)。

## 2. 最近通过的历史包：Phase 1

| 项目 | 当前值 |
|---|---|
| 包名 | `MpvShell-phase1-20261018-120914-200896` |
| ZIP | 历史路径 `artifacts/phase-1/MpvShell-phase1-20261018-120914-200896.zip`，134,822,757 字节，约 135 MB；本次检出未找到该文件 |
| 解压目录 | `artifacts/phase-1/MpvShell-phase1-20261018-120914-200896/` |
| 配置 | Release / win-x64，.NET 10.0.13 与 WinUI 自包含，PDB、原生/托管许可证、三份 4K 样片及 P1-04 小样本 |
| 构建来源 | `d7522cba3e06c75ead25c91f700d10d9d5717ee5` + 构建时尚未提交的 P1-04 修复/测试和 P1-05 脚本，`sourceDirty=true`；SDK 10.0.402。实际输入由快照和哈希确定，不能仅检出基线提交替代 |
| 源码快照 | 历史 257 文件源码 ZIP `MpvShell-phase1-20261018-120914-200896-source.zip`，SHA-256 `70FDABC9B0613E4FE01F6F195BBB124A65B2F9D3919C833AABF4BF4323D66BB5`；本轮未重新核验 |
| ZIP SHA-256 | `BAD4D64F8157F71A12E78651822378F370383475E8220B453FB26ACC68BA90D7` |
| libmpv SHA-256 | `5E9D2D0DDED0A30D6B41AEB324D5200F84696BC7D9039B460DD680FC2804C705` |
| 清单 | `build-info.json`、`source-hashes.json`、`publish-verification.json`、`package-verification.json`、`package-content-sha256.json`、两类许可证来源清单；ZIP 旁附 `.sha256` |
| 本轮构建/回归 | Debug/Release 构建各 0 警告/错误；默认各 298 通过、9 跳过；显式素材各 307 通过、0 失败、0 跳过 |
| 发布验证 | 四原生 DLL 哈希/x64/加载、Client API 2.5；临时目录及最终目录各 3 次会话创建销毁通过；35 份原生许可、26 个依赖包的许可/元数据，691 个 ZIP 文件及 257 个源码快照文件全部核验 |
| 最终目录运行 | GTX 1060 5GB / 驱动 32.0.15.8266，RDP 会话；多轨与 HEVC HDR10 样片硬解到 EOF、退出码均 0、日志收集成功。Windows HDR 关闭，4K 片源实际输出 SDR tone-map，表面 1658×1084；已保存实际画面截图 |
| 待验证 | PERF-02 独立对照，跨屏、长期稳定性及其他硬件矩阵；本轮 RDP / 4K 离屏测量约 10.67 fps，为“已测量、未判定”，没有性能通过结论 |
| 证据 | [P1-05 发布与阶段验收](evidence/P1-05-01-release-and-phase-1-acceptance.md)、`artifacts/p1-05/` |

`TestMedia/4k/` 提供 HEVC HDR10、AV1 SDR、PQ 渐变；`TestMedia/p1-04/` 提供视频 HLS、多音轨/SRT/ASS、纯音频和纯视频样本。不附较大的 4K60 性能素材；后者的本轮输入哈希和结果单独保存在验收记录。`Start-Debug` 表示详细日志，实际仍为 Release，D3D11 调试层未启用。本包没有重新执行 RTX 3070 等外机矩阵。

## 3. 历史 Phase 1 包的测试与日志

1. 完整解压，阅读 `README-测试说明.md`；直接运行 `MpvShell.App.exe`，或将样片拖到 `Start-Debug.cmd` 记录详细日志。
2. 按用途测试包内样片、暂停/继续、seek、轨道与信息；记录显卡、表面分辨率、窗口/全屏、Windows HDR 以及远程/本机会话。
3. 关闭播放器并等待退出码，填写 `Test-Notes.txt`，运行 `Collect-Logs.cmd` 生成 `MpvShell-Phase1-Logs-*.zip`。
4. 远程自动化时保持桌面解锁且 RDP 窗口展开；锁屏或最小化时可能黑截图/输入拒绝，不据此判断播放器画面。

本机两次运行日志保存在 `artifacts/p1-05/gui-logs/` 与 `artifacts/phase-1/MpvShell-Phase1-Logs-20261018-122013-1d3c0849.zip`，不在交付 ZIP 内；它们不代表后续外机测试结果。

## 4. 生成与登记

新候选使用 PowerShell 7 的 `publish-candidate.ps1 -HdrMediaDirectory <已校验4K目录> -P104MediaDirectory <已校验P1-04目录> -PackageLabel phase3-candidate -PackageDate <登记日期yyyyMMdd>`。记录实际候选目录运行结果，将本机运行日志移到包外，再用 `seal-candidate-package.ps1 -PackageDirectory <目录>` 核对内容并封包。未完成 GUI 或存在回归失败时，入口必须保留“待验证候选”和具体限制，不能仅凭封包成功登记为已通过。

通用底层发布仍使用 PowerShell 7 的 `build/testing/publish-mvp.ps1`。Phase 1 用 `publish-phase1.ps1 -HdrMediaDirectory <已校验4K目录> -P104MediaDirectory <已校验P1-04目录>` 创建独立目录及源码快照；从最终目录完成验收并移出运行日志后，用 `seal-phase1-package.ps1 -PackageDirectory <目录>` 核对并封包，不覆盖已登记 ZIP。详细步骤见 [发布工具说明](../../build/testing/README.md#phase-1-发布与封包)。

原 `publish-rtx3070.ps1` 保留旧装配用途，不会自动生成本轮源码快照/托管许可集合；本轮采用通用候选脚本，Phase 1 入口仅保留兼容。素材由 `prepare-hdr-4k-media.ps1`、`prepare-p1-04-media.ps1` 等入口生成。许可与版本来源已记录，不承诺重新构建的二进制逐字节相同。

只有实际完成构建/回归、源码/原生/ZIP 哈希核验及最终目录播放与正常退出后，才登记为已通过包；待验证候选单列身份、失败和缺口。源码提交前进不代表包已更新；未运行的媒体/硬件场景保留未验证，不自动继承其他包结论。

## 5. 其他历史包与复测

- 10 月 2 日 GTX 1060 包 `MpvShell-gtx1060-20261002-015850-fd48b9`，源码 `d9dc4d4e9f651f05d420392bf002d61a2fab797a` + 当时文档改动，SDK 10.0.401，547,315,551 字节，ZIP SHA-256 `982657138616204895D8B8F0271B988F5F0B43866DAEA06CD53071B586803F5D`；旧包保留于 `artifacts/gtx1060/`。199 通过/5 跳过与用户 HDR→SDR 窗口/全屏复测只属于该历史身份，见 [发布记录](evidence/P1-01-04-gtx1060-test-package.md)和[用户收口](evidence/P1-01-05-gtx1060-user-acceptance.md)。
- 9 月 22 日包 `MpvShell-rtx3070-20260922-151754-5ea211`，源码 `1afdb995d5a70c0c43e5d5a1ae0e58daf32ac599`，ZIP SHA-256 `567F98EA79D3C29EC634EC18AE31650625D1EA9F42A1565744D4CAF40ECCBC02`，567,140,726 字节。装配与当时本机证据见 [历史发布记录](evidence/P1-01-02-rtx3070-test-package.md)。本次检出目录没有该旧包二进制。
- 用户提供的 `artifacts/MpvShell-RTX3070-Logs-20260922-214856-eb902692.zip` 已在 10 月 2 日复核：短时 4K 全屏 SDR/PQ 约 60 fps、窗口 HDR→SDR 约 60 fps、正常退出，用户目视无问题；开头丢帧与未验证边界见 [RTX 日志复核](evidence/P1-01-03-rtx3070-log-review.md)。不再将该轮 RTX 3070 测试记为未收到。
- 9 月 12 日 TS 修复包及更早产物的历史身份与清理范围见 [清理记录](artifacts-cleanup-2026-09-22.md) 和 [TS 修复证据](evidence/ts-seek-keyframe-2026-09-12.md)。历史路径表示当时产物，不保证在当前检出中存在。
