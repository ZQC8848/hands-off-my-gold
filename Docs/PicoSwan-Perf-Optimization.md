# Call Me Merlin · PICO Swan 特效性能优化

> 对应迁移计划 `Docs/PicoSwan-Migration-Plan.md` 的 P4「特效性能」。本文记录 2026-11-03 第一次真机测试的基线数据、瓶颈分析和优化方案；以后每轮优化后的复测结果追加在第 7 节。
> 标注约定：「(推断)」表示由数据推得但还没有直接验证；「【待确认】」表示需要用户拍板或查文档核实。

## 1. 结论摘要

第一次真机测试覆盖了 4 个元素 × 4 种法术，共 16 个特效。主要有四点结论。

**持续掉帧来自 GPU。** Beam 和 Shield 期间，CPU 侧各阶段（脚本、渲染提交、手部追踪、物理）的耗时和空闲时几乎一样，变化的只有 GPU 时间。FireBeam 让 GPU 帧时间从空闲时的 6.2ms 涨到 57ms，涨了 9 倍。Beam 同屏的粒子最多只有 160 个左右，脚本每帧也只更新几个 transform，所以开销集中在片元着色和 overdraw 上：光束被拉伸到很长，起点贴近眼睛，又是多层半透明叠加。

**每次施法都触发了两次，这是一个 bug。** `NetworkRig.prefab` 的 `SpellSystem/HandInput_Left` 和 `SpellSystem/HandInput_Right` 上各挂了一个 MagicManager，两份配置完全一样，都订阅了左右两只手。结果是一个手势出两发 Fireball，Blast 也同时出现两个。这既是玩法 bug，也直接把这两类法术的开销翻了倍。master 分支上的 Quest 版本也有同样的问题。

**首次施放的卡顿主要来自 Vulkan 管线首次编译。** 测试期间 `CreateGraphicsPipelineImpl` 出现了 19 次，合计 105ms，单次最长 47ms；另有 14 次 `Shader.CreateGPUProgram`，单次最长 19ms。`Instantiate` 单次最长 11.8ms。这类卡顿可以用预热消除。

**空闲时卡在预算线上，问题在 CPU。** 空闲时 GPU 只用 6.2ms，主线程实际工作却约 7.9ms，再加上抖动，有 34% 的帧超出 90Hz 的 11.1ms 预算。不过这次是 Development build，测量脚本本身也有开销，需要用 Release build 重测才能下结论。

另外，测试的 221 秒里，GPU 有 162 秒（73%）停在 726 MHz，只有 45 秒在最高频 902 MHz。GPU 已经是瓶颈，却没有跑满频率，说明 PICO 的性能档位可能没开到最高 (推断)。

## 2. 测试条件

| 项目 | 内容 |
|---|---|
| 设备 | PICO Swan（B3110），Adreno 840，PICO OS 6.2.0，刷新率 90Hz，帧预算 11.1ms |
| 构建 | Development APK（`PicoBuild.BuildDev`），PICO Unity SDK 6.1.1，XR 模式，Vulkan，URP |
| 场景 | `Assets/Scenes/DemoXRHands_MR.unity`：DemoXRHands 改成离线 MR 版，passthrough 开启，前方 2.5m 放一个稻草人，40×40m 地面碰撞体 |
| 测试流程 | 先空闲 15 秒作为基线。然后按火（画圆）、土（画方）、风（画线）、水（画三角）的顺序，每个元素依次施放 Projectile ×3、Blast ×3、Beam ×2（各保持 3 秒）、Shield ×2（各保持 3 秒），两次施放间隔约 3 秒 |
| 采集 | ① 头显端 `PerfCaptureRecorder` 逐帧写 CSV，记录帧时间、FrameTimingManager 的 CPU 时间和同屏的 `BaseVfx` 名单；② `pico-cli perf trace record`，录 600 秒 Perfetto trace（其中含 Unity profiler 标记）；③ logcat 里的 `[Perf] spawn/end` 和 `法术激活` 日志 |
| 数据位置 | `Builds/perf/20261103_163852/`：`trace.perfetto-trace`（4.25 GB）、`markers.log`、`device_files/perf_20261104_084054.csv`。`Builds/` 在 .gitignore 里，不进仓库 |
| 分析脚本 | `Tools/perf/`，用法见其中的 README |

几点测量上的注意：

- FrameTimingManager 在 Swan 上不返回 GPU 时间（CSV 里全是 0），它的 CPU 时间也和总帧时间几乎相同，无法用来区分瓶颈。区分 CPU 和 GPU 要靠 trace。
- trace 和 CSV 用启动时那一帧 5980ms 的卡顿对齐。对齐后逐帧帧时间的误差中位数是 0.004ms，可以认为一一对应。
- 「GPU fence 等待」取自 trace 里 `gpu_frame_end` 线程的 `Fence Checker wait` 切片，表示等 GPU 完成这一帧所花的时间，这里近似当作 GPU 帧耗时 (推断)。
- 测试中 Fireball、Blast 都是双份，原因见第 1 节的重复触发 bug。下文的特效组合名就是同屏特效的实际名单。

## 3. 基线数据

### 3.1 各特效的帧时间与 GPU 时间

只统计"同屏只有这一种特效"的帧。主线程 CPU 分段的单位都是 ms。

| 同屏特效 | 帧数 | 帧时间 | XR 等待 | 脚本 | 渲染提交 | 手部 | GPU fence 平均 | GPU fence P95 |
|---|---|---|---|---|---|---|---|---|
| 空闲 | 12346 | 11.6 | 3.7 | 1.95 | 1.59 | 0.86 | **6.2** | 8.2 |
| FireBeam | 123 | 60.6 | 43.7 | 1.95 | 1.89 | 1.23 | **57.3** | 80.0 |
| WindBeam | 61 | 30.6 | 18.6 | 2.76 | 2.27 | 1.59 | 23.5 | 40.6 |
| WaterBeam | 298 | 26.8 | 17.2 | 1.81 | 2.02 | 1.16 | 21.0 | 33.9 |
| FireShield | 338 | 20.9 | 11.7 | 1.96 | 1.78 | 1.10 | 16.6 | 26.9 |
| EarthBeam | 211 | 19.0 | 9.4 | 2.06 | 2.04 | 1.19 | 14.4 | 21.5 |
| FireBlast ×2 | 607 | 15.0 | 6.1 | 2.08 | 1.48 | 0.98 | 9.7 | 37.8 |
| StoneBullet | 467 | 13.0 | 4.4 | 2.12 | 1.80 | 0.98 | 8.3 | 20.9 |
| EarthBlast | 532 | 11.2 | 3.0 | 1.83 | 1.86 | 0.93 | 8.2 | 11.0 |
| Fireball ×2 | 681 | 11.3 | 3.9 | 1.92 | 1.43 | 0.93 | 6.8 | 9.5 |
| WaterBullet | 345 | 11.4 | 3.8 | 1.92 | 1.53 | 0.90 | 7.1 | 12.0 |
| WindBullet | 204 | 11.1 | 3.4 | 2.13 | 1.56 | 0.89 | 7.0 | 10.4 |

「XR 等待」是 `EarlyUpdate.XRUpdate`，即 PICO 的 xrWaitFrame 帧节拍等待。GPU 越慢，它等得越久。

几种叠加情况：

- FireBeam 加上 4 个 FireBlast 同屏时，帧时间 68.9ms，GPU fence 65ms，P95 达到 114ms。
- WaterBlast ×2 加 WaterBullet ×2 时，帧时间 17.8ms。
- StoneBullet ×3 时，帧时间 17.3ms。

### 3.2 首次施放的尖峰

下表是每次施放后 6 帧内最慢的那一帧，以及它慢在哪里。

| 施放 | 最慢帧 | 主要耗时 |
|---|---|---|
| FireBlast（第 1 次） | 89ms | XR 等待 32ms（GPU） |
| FireBlast（第 2 次） | 63ms | 等上一帧 present 55ms |
| FireBeam（第 1 次） | 97ms | 等渲染线程拿到 swapchain 图像 88ms（GPU） |
| FireBeam（第 2 次，与 Blast 叠加） | 186ms | 同上，93ms |
| FireBlast（与 Beam 叠加） | 229ms | 等 present 110ms，加 XR 等待 48ms |
| FireShield（第 1 次） | 58ms | 等渲染线程 45ms |
| WaterBlast（第 1 次） | 52ms | 透明物体绘制时两次 `CreateGraphicsPipelineImpl`（19ms、16ms），加 `Instantiate` 11.8ms |
| WaterBeam / WindBeam / EarthBeam（第 1 次） | 38–65ms | 以等 GPU 为主 |
| 各种 Bullet、EarthBlast | 16–24ms | 轻微 |

整个测试期间的一次性开销：

| 项目 | 次数 | 合计 | 单次最长 |
|---|---|---|---|
| `CreateGraphicsPipelineImpl`（Vulkan 管线编译） | 19 | 105ms | 47ms |
| `Shader.CreateGPUProgram` | 14 | 23ms | 19ms |
| `Instantiate` | 1864 | 444ms | 11.8ms |
| `GC.Collect` | 22 | 57ms | 3.2ms |

`Instantiate` 调用了 1864 次，远多于施法次数，来源还没查清。

### 3.3 GPU 频率

测试的 221 秒里，GPU 频率的分布如下：

| 频率 | 时长 | 占比 |
|---|---|---|
| 902 MHz（最高） | 45.1s | 20% |
| 826 MHz | 6.4s | 3% |
| 726 MHz | 162.4s | 73% |
| 500–646 MHz | 7.2s | 3% |

### 3.4 相关 prefab 的结构

以下数据取自 `Version_URP` 下的 prefab。maxP 是 `maxParticles` 的总和，不是实际同屏数量。

| 特效 | 粒子系统 | mesh 粒子 | 碰撞 | Shader |
|---|---|---|---|---|
| FireBeam | 14 | 7 | 无 | PixPlays/Ubershader、ParticleEmmisionUnlitShader、URP Particles/Unlit |
| WaterBeam | 14 | 7 | 无 | 同上 |
| WindBeam | 12 | 6 | 无 | 同上 |
| EarthBeam | 13 | 7 | 1 个 World 碰撞 | 同上，另有 Particles/Simple Lit |
| FireShield | 4 | 3 | 无（开了 noise 和 trails 模块） | PixPlays/Ubershader、Ubershader 1、Particles/Unlit |
| FireBlast | 6 | 2 | 无 | Particles/Unlit、Ubershader |
| StoneBullet | 18 | 10 | 4 个 World 碰撞 | 混用 Unlit、Simple Lit |

光束长度由 `BeamBehaviour` 沿手的方向做射线决定。NetworkRig 上设置的 `maxBeamDistance = 45`（脚本默认值是 15）。MR 场景里除了地面没有其他碰撞体，所以光束基本都会拉满 45m。

## 4. 瓶颈分析

**Beam 和 Shield：片元着色和 overdraw。** 依据有三点。第一，GPU fence 时间随特效涨了 2–9 倍，而 CPU 各阶段几乎不变。第二，同屏粒子数很少，CPU 端的粒子模拟和几何生成都不贵。第三，开销和屏幕覆盖面积相关：Beam 从手边出发，起点离眼睛很近，本体是被拉长的 mesh 粒子，最长 45m；Shield 是包住玩家的球体，从内部看就是满屏。几种 Beam 之间的差异（Fire 57ms，Earth 14ms）应该来自各自子系统的层数、尺寸和 Ubershader 的功能开关 (推断)。这需要逐层关掉子系统测试，或用 RenderDoc 抓帧确认。

**Beam 的 overdraw 主要来自起点和终点的大球，而不是光束本体（2026-11-03 拆 prefab 得到）。** 四个 Beam 的结构相同：
- `BeamBody` 是被拉长的光束本体；
- `BeamCast` 在起点，`BodyTip` 在光束前端，`Hit` 在命中点。

最贵的是起点的 `BeamCast/Cast`：
- 它是 300 面的球形 mesh 粒子，每秒发射 20 个，每个存活 1 秒，同时约有 20 个叠在一起；
- 直径 FireBeam 5m，WindBeam 3.5m，Water 和 Earth 各 3m；
- 光束起点在两手之间，离眼睛只有三四十厘米，所以相机等于泡在这 20 个大球里面，每个球都覆盖满屏，两只眼各画一遍。

FireBeam 还多两层：
- `BeamCast/FireBlast (1)`：每秒 50 个、存活 0.5 秒、2m 的火焰面片，同时约 25 层，也贴在手边；
- `BeamCast/Flash`：4.6m 的闪光。

命中点也很重：
- FireBeam 的 `Hit/Hit` 是 10m 的球，每秒 40 个；
- `Hit/Flash` 是 8m 的球，四个 Beam 里有三个带这一层。

这个结构和数据对得上：起点的球越大，GPU 时间越高（Fire > Wind > Water ≈ Earth）。这些特效原本是给第三人称、远距离观看设计的，放到第一人称 VR 里，从手边发出，overdraw 就成倍放大了 (推断)。

**首次施放：管线编译、实例化和 GPU 过载叠加。** 一部分尖峰直接落在 `CreateGraphicsPipelineImpl` 和 `Instantiate` 上，属于 CPU 侧的一次性开销。另一部分尖峰（90–230ms）表现为主线程等渲染线程、渲染线程等 swapchain 图像，本质上是 GPU 积压，发生在 FireBeam 和多个 FireBlast 叠加时。重复触发 bug 把这种叠加放大了一倍。

**空闲：CPU 侧余量不足。** 主线程每帧约 7.9ms 的实际工作里，有三块比较突出：脚本约 1.95ms，渲染提交约 1.6ms，`PlayerSendFrameStarted` 约 1.0ms。Development build 和测量脚本都会让这个数字偏高：`PerfCaptureRecorder` 每帧调用 `FindObjectsByType<BaseVfx>`，`PassthroughAdditiveAlphaFix` 每 0.25 秒扫描一遍所有 ParticleSystemRenderer、TrailRenderer 和 LineRenderer。

## 5. 优化方案

### P0：确定性高、改动小，先做

1. **删掉重复的 MagicManager。** 在 `NetworkRig.prefab` 里只保留一个 MagicManager，建议挂在 `SpellSystem` 上，并确认 Quest 联网版本没有逻辑依赖两个实例。改 prefab 要通过 Unity editor 来做，不手改 YAML。
   **已实施（2026-11-03）**：删掉了 `HandInput_Right` 上的那份，保留 `HandInput_Left` 上的；它本来就同时引用左右两只手，已核对两个引用都有效。
   *预期*：Fireball 和 Blast 的数量减半，叠加时的大尖峰也随之减少；同时修好"一次出两发"的玩法 bug。
2. **预热特效和管线。** 场景加载时，把 16 个特效各实例化一次，放在视野外或用不可见的方式播放一帧，让 Vulkan 管线和 shader 程序提前编译；再用 ShaderVariantCollection 收集这些变体，在加载阶段调用 `WarmUp()`。如果 PICO 或 Unity 提供 Vulkan PSO 缓存，也一并启用【待确认：查 Unity 6000.3 的 PSO tracing 和 GraphicsStateCollection 在 Android Vulkan 上是否可用】。
   **已实施（2026-11-03）**：新增 `Assets/Scripts/Spell/SpellVfxWarmup.cs`，挂在 `NetworkRig.prefab` 根节点上，每次启动应用只运行一次。做法是：
   - 用反射收集 rig 下所有 `ISpellEffect` 组件里序列化的 `BaseVfx` 字段，共 16 个 prefab，以后新增特效不用改列表；
   - 用 rig 自带的 Fader 把画面压黑；
   - 在相机前 1.5m 把 16 个特效各播放 0.6 秒，播放前静音，并先调用 `PassthroughAdditiveAlphaFix.PatchHierarchy`，保证编译出来的是运行时真正使用的混合状态；
   - 然后销毁这些实例，画面淡入。

   ShaderVariantCollection 和 PSO 缓存暂时没做，先看复测里 `CreateGraphicsPipelineImpl` 还剩多少。
   *预期*：去掉 19 次管线编译和第一次 `Instantiate` 带来的 20–50ms 卡顿；加载时间增加 1–2 秒。

### P1：针对 GPU 的主力优化

3. **限制光束长度。** 把 `maxBeamDistance` 从 45m 降到 **10m**（2026-11-03 已定）。接入空间网格之后，光束会更早打到真实的墙面。
4. **削减 Beam 的 overdraw。** 逐个 Beam 关掉子系统做 A/B 测试，找出最贵的几层后：
   - 删除或合并装饰层；
   - 把本体做窄做淡，减少叠加层数；
   - 起点沿手的方向前移 20–30cm，不要贴着眼睛；
   - 排查 Ubershader 开了哪些功能（扭曲、depth fade、多次贴图采样）。

   FireBeam 优先，因为它是其他 Beam 的 2–4 倍。
5. **调整 Shield 的形状。** **暂时不改形状**（2026-11-03 决定）。先在保持全包围的前提下减少叠加层、降低不透明度、关掉 noise 模块；如果 GPU 时间仍然超标，再回来讨论形状。
6. **提高 GPU 性能档位。** 查 PICO SDK 中设置 CPU/GPU 性能档位的接口，比较默认档和最高档下的帧时间、GPU 频率和温度【待确认：具体 API 和 Swan 上可用的档位】。

**P1 实施记录（2026-11-03）**：第 3–6 项已经完成，直接改了 PixPlays 的 `Version_URP` 原版 prefab，原值可以从 git 找回。

- 光束：
  - NetworkRig 上 `BeamBehaviour.maxBeamDistance` 从 45 改为 10；
  - 新增 `sourceForwardOffset = 0.3`，光束起点沿发射方向前移 0.3m，射线也从新起点发出。
- Shield：形状和尺寸都不变，只降低正面、背面两层球和地面层的发射率，让同时叠加的层数从最多约 24 层降到约 2–4 层；FireShield 的 Embers 关掉了 noise 模块。
- 性能档位：新增 `Assets/Scripts/Rendering/PicoPerformanceLevel.cs`，挂在 NetworkRig 根节点上，启动时把 CPU 和 GPU 都设为 `SUSTAINED_HIGH`，并输出 `[PerfLevel]` 日志。没有用 `BOOST`，PICO 的注释提醒它要谨慎使用。

下表中，size 指 `startSize`，rate 指 `rateOverTime`，原来是曲线或双常数的，按同一比例缩放。

| 子系统 | 改动 |
|---|---|
| FireBeam/BeamCast/Cast | size 5.00->1.20 rate 20.0->6.0 life 1.00 |
| FireBeam/BeamCast/Flash | size 4.62->1.50 rate 10.0->10.0 life 0.20 |
| FireBeam/BeamCast/FireBlast (1) | size 2.00->0.80 rate 50.0->15.0 life 0.50 |
| FireBeam/BodyTip/Cast | size 3.00->1.00 rate 20.0->6.0 life 0.50 |
| FireBeam/BeamBody/BeamBody (1) | size 2.50->2.50 rate 20.0->8.0 life 1.00 |
| FireBeam/Hit/Hit | size 10.00->3.00 rate 40.0->10.0 life 0.50 |
| FireBeam/Hit/Flash | size 8.00->2.50 rate 20.0->10.0 life 0.15 |
| FireBeam/Hit/FireBlast | size 0.50->0.50 rate 50.0->20.0 life 1.00 |
| WindBeam/BeamCast/Cast | size 3.50->1.00 rate 20.0->6.0 life 1.00 |
| WindBeam/BeamCast/Flash | size 4.62->1.50 rate 10.0->10.0 life 0.20 |
| WindBeam/BodyTip/Cast | size 3.00->1.00 rate 20.0->6.0 life 0.50 |
| WindBeam/BeamBody/BeamBody (1) | size 2.50->2.50 rate 20.0->8.0 life 1.00 |
| WindBeam/Hit/Flash (1) | size 3.10->1.50 rate 10.0->10.0 life 0.20 |
| WaterBeam/BeamCast/Cast | size 3.00->1.00 rate 10.0->5.0 life 1.00 |
| WaterBeam/BeamCast/Flash | size 5.00->1.50 rate 10.0->10.0 life 0.20 |
| WaterBeam/BodyTip/Cast (1) | size 3.00->1.00 rate 20.0->6.0 life 0.50 |
| WaterBeam/BeamBody/BeamBody (1) | size 2.50->2.50 rate 20.0->8.0 life 1.00 |
| WaterBeam/Hit/Flash (1) | size 8.00->2.50 rate 20.0->10.0 life 0.15 |
| EarthBeam/BeamCast/Cast | size 3.00->1.00 rate 10.0->5.0 life 0.50 |
| EarthBeam/BeamCast/Flash | size 4.50->1.50 rate 10.0->10.0 life 0.20 |
| EarthBeam/BodyTip/Cast (1) | size 3.00->1.00 rate 5.0->5.0 life 0.50 |
| EarthBeam/Hit/Flash | size 8.00->2.50 rate 20.0->10.0 life 0.15 |
| EarthBeam/Hit/Smoke | size 3.00->3.00 rate 20.0->8.0 life 1.00 |
| FireShield/FrontSide | size 1.00->1.00 rate 2.0->1.0 life 2.00 |
| FireShield/FrontSide/BackSide | size 1.00->1.00 rate 2.0->1.0 life 2.00 |
| FireShield/FrontSide/GroundFire | size 1.10->1.10 rate 10.0->4.0 life 1.00 |
| FireShield/FrontSide/Embers | size 0.02->0.02 rate 20.0->20.0 life 1.00 noise off |
| WindShield/WindShield (2) | size 1.00->1.00 rate 6.0->1.0 life 2.00 |
| WindShield/WindShield (2)/BackSide | size 1.00->1.00 rate 6.0->1.0 life 2.00 |
| WindShield/WindShield (2)/GroundWind | size 1.10->1.10 rate 20.0->6.0 life 0.50 |
| WaterShield/WaterShield (2)/WaterParticles/GroundParticle | size 1.10->1.10 rate 30.0->6.0 life 0.50 |

**FireBlast 与 StoneBullet 实施记录（2026-11-03，第三轮复测之后）**：第三轮里 Beam 已经降到和空闲时同一水平，FireBlast（单个时平均 14.9ms，54% 的帧超出预算）和 StoneBullet（15.1ms）成了最重的两个特效。

**FireBlast 的原因**：Fire 和 Wind 的 Blast 在掌心生成，离眼睛约 40cm。rig 上配的 radius 是 5，prefab 里的 `_RadiusFactor` 是 0.5，整个特效被放大 2.5 倍。每次施放都会从眼前炸开两组面片：40 个 3.25m 的 `FireBlastEnd`，加上 20 个 1.25m 的火焰面片。

**StoneBullet 的原因**：GPU 时间 11.4ms，空闲时是 6.25ms；物理碰撞只多 0.15ms，所以也是 GPU 问题。开销主要来自施放和命中时的两团烟雾，各 20 个 3m 面片，存活 1.5 秒，施放那一团贴在手边。

**改动**：
- `BlastBehaviour` 新增 `palmForwardOffset = 0.4`，不落地的 Blast（火、风）起点沿施法方向前移 0.4m；
- 下表的粒子参数改动，直接写在原版 prefab 上。StoneBullet 改的是它嵌套引用的 `StonebulletCast` 和 `StonebulletHit` 两个 prefab，组合 prefab 已核对同步了新值。

| 子系统 | 改动 |
|---|---|
| FireBlast/FireBlast (1)/FireBlastEnd | size 1.30->0.91 burst0 40->15 |
| FireBlast/FireBlast (1)/FireballCast/FireBlast | size 0.50->0.50 burst0 20->8 |
| StonebulletCast/Smoke (1) | size 3.00->2.01 burst0 20->6 |
| StonebulletCast/Flash (1) | size 2.00->1.00 |
| StonebulletCast/SmallRocksJoinParticles | size 0.20->0.20 collision High->Low |
| StonebulletHit/Smoke | size 3.00->2.01 burst0 20->6 |
| StonebulletHit/SmallRocksBurst | size 0.10->0.10 collision High->Low |
| StonebulletHit/BigRocksBurst | size 0.20->0.20 collision High->Low |
| StonebulletHit/SmallRocksBurstOpposite | size 0.10->0.10 collision High->Low |

**WaterBlast 实施记录（2026-11-03，第四轮复测之后）**：FireBlast 和 StoneBullet 修好以后，WaterBlast 成了最重的特效：单次施放平均 12.7ms、P95 22.7ms，连放两次 14.9ms、P95 32.7ms。

**原因**：WaterBlast 落在地上，起点不在眼前；但整个特效被放大约 2.1–2.5 倍（radius 5 × `_RadiusFactor` 0.42/0.5）。每次施放会爆出：
- 4 组侧面水花，共 120 个拉伸面片，每个约 2m，存活 1 秒；
- 10 个约 4m 的背面水花和 7 个约 2.5m 的源头水花，排在 Transparent 之后的队列 3001；
- 约 70 个水滴。

**改动**：只削减面片的数量和尺寸，水波本身的两个 mesh 没动，起点也没有前移。

| 子系统 | 改动 |
|---|---|
| WaterBlast/…/SideFoamSplashes/LeftStraightFoam | size 0.80->0.64 burst0 40->14 |
| WaterBlast/…/SideFoamSplashes/RightStreightFoam | size 0.80->0.64 burst0 40->14 |
| WaterBlast/…/SideFoamSplashes/LeftAngledFoam | size 0.70->0.56 burst0 20->7 |
| WaterBlast/…/SideFoamSplashes/RightAngledFoam | size 0.70->0.56 burst0 20->7 |
| WaterBlast/…/WaterWaveObj/WaveBackSplash | size 1.60->1.12 burst0 10->4 |
| WaterBlast/…/WaterWaveObj/WaveBackSplash/WaveBackSplashDrops | size 1.00->1.00 burst0 20->8 |
| WaterBlast/…/WaterWaveObj/WaveTopFoamDrops | size 1.00->1.00 rate 30->12 |
| WaterBlast/…/SourceSplash | size 1.00->0.80 burst0 7->3 |
| WaterBlast/…/SourceSplash/SourceDrops | size 1.00->1.00 burst0 20->8 |

### P2：CPU 侧和细节

7. **检查 URP 设置。** 确认 URP Asset 是否开了 Depth Texture 或 Opaque Texture，以及有没有特效依赖 soft particles。在移动端 tile GPU 上，每帧额外拷贝深度和颜色的代价很高。
8. **简化 StoneBullet。** 把 4 个 World 碰撞改成 Low quality 或直接关闭，把 Simple Lit 改成 Unlit。它在 3 个同屏时 P95 达到 25ms。
9. **对象池。** 法术特效复用实例，不再每次 Instantiate 和 Destroy。顺带查清 1864 次 `Instantiate` 来自哪里。
10. **降低测量工具的开销。** `PerfCaptureRecorder` 改成在 `BaseVfx` 生成和销毁时登记，不再每帧搜索；`PassthroughAdditiveAlphaFix` 改成在特效生成时处理一次材质。
11. **用 Release build 重测空闲状态。** 如果空闲时仍有明显的帧超出预算，再用 Unity Profiler 连真机，看脚本和渲染提交的热点。

### 放在最后：全局画质手段

12. **注视点渲染（FFR/ETFR）、Render Scale 0.9、MSAA 从 4x 降到 2x。** 这些只降低 GPU 负载，对空闲时的 CPU 问题无效。**可以接受轻微降低清晰度**（2026-11-03 已定），等 P0–P2 做完，再看还差多少。
13. **目标帧率定为 90Hz**（2026-11-03 已定），帧预算 11.1ms，不降到 72Hz。

## 6. 验收标准与复测流程

**验收标准**（延续迁移计划 P4，并量化）：

- 在目标刷新率下，空闲帧超出预算的比例低于 5%。
- 每个 Beam 和 Shield 单独存在时，GPU fence 平均值低于预算的 80%，即 8.9ms（90Hz）。
- 每种法术首次施放时，最慢的帧不超过 2 倍预算。
- 测试期间 `CreateGraphicsPipelineImpl` 的次数为 0（全部移到加载阶段）。
- 有优化前后的对比表，可以直接放进作品集。

**复测流程**：每完成一项优化，就用第 2 节的同一套测试流程重测一轮，把结果追加到第 7 节，这样能看出每项改动各贡献了多少。分析步骤：

1. 安装并启动 APK，后台运行录制脚本：等待应用启动，然后 `pico-cli perf trace record -a com.SAO.CallMeMerlin -t 600`，同时过滤 logcat，测试完拉回 CSV。
2. `python3 -I Tools/perf/csv_stats.py <perf_*.csv>` 看各特效的帧时间。
3. `trace_processor_shell -e trace.db <trace>` 导出 trace，然后运行 `Tools/perf/trace_frames.sql` 和 `join_trace_csv.py`，得到 GPU 时间和 CPU 分段。
4. 最终验收用 Release build。Development build 只用来定位问题。

## 7. 复测记录

| 日期 | 构建 | 改动 | 空闲帧时间 / 超预算比例 | 最重特效 GPU fence | 首发最慢帧 | 备注 |
|---|---|---|---|---|---|---|
| 2026-11-03 | Dev | 基线 | 11.6ms / 34% | FireBeam 57.3ms | 229ms（FireBeam 与 Blast 叠加） | 每次施法触发两次；GPU 73% 时间在 726 MHz |
| 2026-11-03 | Dev | P0：删掉重复的 MagicManager，加特效预热 | 11.1ms / 33%（去掉预热段） | FireBeam 45.5ms，WindBeam 34.6ms | FireBeam 85ms，FireBlast 38ms（原来 89ms），WaterBlast 20ms（原来 52ms） | 每次施法只激活 1 次；>2ms 的管线编译全部落在启动后 0.45s 内的预热阶段（共 30 次，之后只有 <2ms 的零星编译）；这轮没有施放 Shield；GPU 在 902 MHz 的时间占 36% |
| 2026-11-03 | Dev | P1：Beam 和 Shield 削减 overdraw，光束限长 10m 并前移起点，CPU/GPU 设为 SUSTAINED_HIGH | 11.3ms / 39% | FireBlast 14.9ms（单个，P95 35ms）；Wind/Water/EarthBeam 都约 11.1ms，FireBeam 约 12.6ms | FireBlast 52ms | GPU fence：Wind/WaterBeam 约 9.2ms（上一轮 22–35ms），Fireball 加 FireBeam 同屏 11.1ms，FireBlast 10.1ms（P95 30ms），StoneBullet 11.1ms。日志确认系统默认档位是 POWER_SAVINGS，已切到 SUSTAINED_HIGH；但 GPU 在 902 MHz 的时间只占 38%（第一轮 20%、第二轮 36%），说明这个档位抬高的是频率下限，没有锁住最高频，效果不明显。这轮也没有施放 Shield |
| 2026-11-03 | Dev | FireBlast：起点前移 0.4m，削减面片数量和尺寸；StoneBullet：烟雾 20→6 个、3→2m，碰撞质量降到 Low | 11.3ms / 37% | 单个 FireBlast 11.6ms（P95 15.6ms，上一轮 14.9/35ms）；单个 StoneBullet 11.3ms（上一轮 15.1ms）；WaterBlast 12.7ms（P95 22.7ms），成了最重的 | 所有施放的最慢帧都 ≤24ms | 帧时间取自 CSV。连放 2–3 个 FireBlast 时平均 11.3–12.5ms；三发 StoneBullet 同屏时 11.8ms。这轮也没有施放 Shield |
| 2026-11-03 | Dev | WaterBlast：水花面片 120→42、大水花 17→7，尺寸缩到 0.7–0.8 倍，水滴减少 | 11.2ms / 41% | **WindShield 16.2ms（P95 23ms，98% 的帧超预算）**；FireShield 12.0ms；WaterShield 11.4ms；WaterBlast 单次 11.3ms、连放两次 11.5ms（上一轮 12.7/14.9ms） | 所有施放的最慢帧都 ≤25ms | 这轮第一次拿到 Shield 数据，EarthShield 没有施放。WindShield 开场时正面、背面各爆发 3 个球（FireShield 各 1 个），所以前 2 秒相机泡在 6 层满屏球里 |

## 8. 待确认问题

已定（2026-11-03）：**MR 模式下去掉 Shield 交互**。从球内部看出去，护盾每一层都是满屏 overdraw，WindShield 实测 16.2ms，FireShield 12.0ms。做法是：`SpellBehaviour` 新增 `AvailableInMR`（默认 true），`ShieldBehaviour` 返回 false；`PassthroughCamera` 提供静态的 `IsActive`；MagicManager 在 MR 下跳过不可用的法术，SpellVfxWarmup 也不再预热它们的特效。VR 模式不受影响。其他决定：光束最大长度 10m；Shield 暂时不改形状；目标帧率 90Hz；可以接受注视点渲染、Render Scale 这类轻微降低清晰度的手段。

仍待确认：

1. PICO SDK 中设置 CPU/GPU 性能档位的接口，以及 Swan 上可用的档位。
2. 1864 次 `Instantiate` 的来源。
