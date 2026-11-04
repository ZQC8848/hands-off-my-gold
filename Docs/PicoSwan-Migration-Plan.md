# Call Me Merlin：PICO Swan MR 迁移与 Refine 计划

> 分支：`feature/pico-swan`（从 `1db68b1c` 切出，早于 Meta 线，不含任何 Meta SDK 改动）
> 起草：2026-10-26
> 状态：P0 的 SDK 安装已完成（`52983023`），其余待开始
> **设计来源**：Obsidian `Ideas/PICO Vibe Lab/Idea：Call Me Merlin Refine（MR 塔防 · 邪恶小精灵破墙 · PvE）.md`（英文提交版 `Submission V1 (EN)/01 P1 Call Me Merlin Refine.md`）。玩法设计以那篇为准，本文只写工程上怎么落地、按什么顺序做。

## 1. 目标与已定决策

把 Call Me Merlin 从 VR 竞技场里的手势魔法 PvP，改成 PICO Swan 上的**单人 MR 塔防 PvE**：邪恶小精灵撞破真实墙壁冲进房间，想打碎房间中央的水晶；玩家用"画图形选元素 + 手势姿态释放"的魔法守住它，也可以轰开墙把躲在后面的精灵打出来。这是 PICO Vibe Lab 的 P1 项目，目标 5★，需要上架 PICO Store。

| 议题 | 决定 | 来源 |
|---|---|---|
| 模式 | **MR 塔防为主**；没有场景数据时退回原 VR 竞技场 | 用户 2026-10-26、Refine 笔记 |
| 玩法 | PvP → **单人 PvE**；保留 Photon Fusion 架构，多人合作留到以后 | Refine 笔记 2026-10-22 |
| 破墙 | 方案 B：墙后有敌人，轰开才能打到；破墙暂不设收益 | Refine 笔记 |
| 元素克制 | 采用；顺带评估替换难画的水元素三角形 | Refine 笔记 |
| 怪物美术 | Party Game Character Pack（已购，Single Entity 授权）扩展 | Refine 笔记 |
| 开发模式 | **PICO XR（原生）** | 2026-10-26 |
| 目标设备 | **PICO Swan，已到手**（USB 识别为 "Pico Space Pro"）；`business_type = toC` | 2026-10-26 |
| 包名 | 沿用 `com.SAO.CallMeMerlin`（需要时可以改） | 用户 2026-10-26 |
| 手势检测 | 继续用 XR Hands（`StaticHandGesture` + 现有手型资源），由 PICO 的 XR Hands provider 供数 | 建议，P2 真机验证后定 |
| Meta 线代码 | 不合并 `feature/quest-mr`，只搬与 SDK 无关的手势状态机修复 | 建议 |
| 帧率 | 原生刷新率（笔记按 72 Hz / 13.9 ms 预算；Swan 实际刷新率【待核实】） | Vibe Lab 总览 |

**5★ 的打磨重点**（来自笔记）：开场破墙序列、命中和击杀反馈、敌人辨识度、清晰的教程、真机上稳定的原生刷新率。

## 2. 现状盘点（读代码和项目设置得到的事实）

**这个分支已经有的（`52983023`）。**
- PICO Unity SDK 6.1.1（`com.bytedance.pico.xr`）、SpatialAdapter 6.1.0、PICO 的 glTF exporter 和 USD fork、PICO MCP Extensions、AI Assistant 2.17.0-pre.1、`com.unity.pipeline` 0.9.0-exp.1。
- Active Build Target 已切到 Android，编译 0 错误。
- SDK 生成了 `PXR_Loader.asset`、`PXR_Settings.asset`、`PXR_ProjectSetting.asset`，但**还没有启用**。

**XR 配置还是 Quest 的。** Android 和 Standalone 的 XR loader 都只有 `Open XR Loader`。Android 上启用的 OpenXR feature 是 `MetaQuestFeature`、`OculusTouchControllerProfile`、`HandTracking`、`LogitechMxInkControllerProfile`。`AndroidMinSdkVersion` 29。

**PICO SDK 被宏挡住了。** PICO XR 的运行时代码（包括手部 subsystem）整体包在 `#if PICO_MS_SDK || ENABLE_PICO_XR_SDK` 里。SDK 安装时只给 **Standalone** 加了 `ENABLE_PICO_XR_SDK;PICO_SPATIALIZER`，Android 还没有。不补上的话，Android 包里没有 PICO 运行时。

**PICO 对 XR Hands 的支持。** `PXR_Loader` 在定义了 `XR_HANDS` 时会创建名为 "PICO Hands" 的 `XRHandSubsystem`（`Runtime/Scripts/Hand/PXR_HandSubsystem.cs`）。所以现有的 `StaticHandGesture` 检测器、Photon 的 `XRHandsHardwareHand` 和 `XRHandsSynchronization` 读的都是这一个通用接口，手势层不用重写。精度和关节坐标系要真机验证。

**PICO 的 MR 接口**（在 SDK 源码里确认存在，行为和权限要求待真机验证）：
- 透视：`EnableVideoSeeThrough`，`PXR_ProjectSetting.videoSeeThrough`；
- 房间扫描：`StartSceneCaptureAsync`，以及 `GetSceneSemanticLabel`、`GetSceneBox`（带语义标签的墙、地板、家具）；
- 平面和空间网格：`PXR_PlaneSubsystem`、`GetSpatialMeshDataInfo`，`planeDetection` 和 `spatialMesh` 开关；
- 环境深度：`GetEnvironmentDepthTextureId`，`environmentDepth` 开关；
- 对应的 MCP building block：`pico_xr_vst`、`pico_xr_plane`、`pico_xr_spatial_mesh`。

**手势与玩法代码**（与 Quest 计划第 2 节相同，这个分支没改过）。
- 5 种静态姿势（Seal、PalmOpen、Fist、ThumbsUp、GunPoint）通过 UnityEvent 调用 `HandInput`；
- 法术代码通过 `HandInput.GetJointPosition(HandJoint)` 读关节；
- `GestureRecognition.cs` 是 17 个模板的 2D 轨迹识别，与 XR SDK 无关；
- 四层架构：感知 → 路由（`MagicManager`）→ 触发（`SpellBehaviour`）→ 效果（`ISpellEffect`）。法术通过 `Runner.Spawn` 生成，用 `AutoDestroy` 销毁（这是笔记里 GC 尖峰的来源）。

**Rig 与输入。** 硬件 rig 是 Photon `XRShared/HardwareRig` + `XRHandsRigParts` + `XRITIntegration`，手柄走通用的 `<XRController>` 绑定。

**adb 状态（2026-10-26 检查）。** macOS 的 USB 列表里能看到 PICO 设备（"Pico Space Pro"，USB 2.0），但设备没有暴露 ADB 接口，`adb devices` 是空的。需要在头显上打开 USB 调试（见 P0）。另外，`pico-cli doctor` 报 Android SDK 未安装；Unity 自带的 adb 在 `/Applications/Unity/Hub/Editor/6000.3.5f2/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb`。

## 3. 目标架构

```
硬件层     Photon HardwareRig + PICO XR Loader（PXR_Loader）
           PXR_ProjectSetting：handTracking、videoSeeThrough、sceneCapture / spatialMesh
               │
平台层     IRoomProvider ── PicoRoomProvider（场景扫描：墙 / 地板 / 家具 + 空间网格）
            （新增）     └─ FakeRoomProvider（编辑器里的假房间，无头显也能迭代）
           IPlatformServices ── 权限校验、排行榜（PICO Platform SDK）
               │
MR 层      MR Rig：VST 透视、只写深度的遮挡网格、墙面破洞（stencil）
（新增）   WallBreach：墙外世界、破口 mesh、风格化碎块
               │
输入层     "PICO Hands" XRHandSubsystem → StaticHandGesture → HandInput（唯一接口）
               │
玩法层     MagicManager → SpellBehaviour → ISpellEffect   （+ 双手宽容窗口、元素克制）
（新增）   CrystalDefense：水晶、波次导演、敌人 AI（NavMesh + steering）、元素克制表
               │
网络层     Fusion：单人走本地模式（GameMode.Single，需核实），多人架构保留不删
```

两条原则：
1. **`HandInput` 的公开方法仍是输入层唯一接口**，PICO 只负责供数。
2. **PICO 专有的 MR 功能全部放在 `IRoomProvider` 和 MR 层后面**。玩法代码只拿"墙、地板、家具、可走区域"，所以编辑器里能用假房间开发，也方便以后做 Quest 版（Vibe Lab 总览"MR 基础"的设计）。

## 4. 分阶段计划

顺序按"先打掉最大的平台风险，再堆玩法"排。MR 能力验证（P2）放在玩法之前，因为它决定了 MR 塔防能不能成立，还是要退回 VR 竞技场。

### P0 准备（0.5 天）

1. **接通 adb。**
   - 头显上：设置 > 通用 > 开发者模式，打开 **USB 调试**。如果找不到开发者模式，按 PICO 文档的方式先开启。
   - 重新插线，戴上头显，在弹出的授权框里点"允许"（建议勾选"始终允许"）。
   - 电脑上用 Unity 自带的 adb 跑 `adb devices -l`，或者 `pico-cli doctor --fix` 装好 Android SDK 后用 `pico-cli device list`，确认设备是 `device` 状态而不是 `unauthorized`。
   - 线材最好用支持数据传输的 USB-C 线，避免只能充电的线。
2. **合入手势状态机修复。** 只搬 Quest 线 `2170686b` 里的两个文件。我确认过它们只依赖 Fusion 和 UnityEngine，不涉及 Meta SDK：
   ```bash
   git checkout 2170686b -- Assets/Scripts/Gesture/HandInput.cs Assets/Scripts/Manager/MagicManager.cs
   ```
   改动内容：Enter 前先退出旧姿势、Exit 只在当前姿势匹配时生效；只检查姿势发生变化的那只手；只有 `Execute` 成功才停止匹配。
3. **核实 Vibe Lab 时间线**：V2–V4 各自的提交日期和最终截止日期；office hours 至少参加 2 场（10/29、11/2、11/5、11/9 都有场次）。

**验收：** `adb devices` 能看到 Swan；修复合入后编译 0 错误；时间线写进第 7 节。

### P1 启用 PICO XR，VR 竞技场在 Swan 上跑起来（1 天）

1. **切换 loader。** XR Plug-in Management 的 Android 页签启用 PICO，取消勾选 OpenXR；Standalone 页签保持 OpenXR 不动，方便编辑器调试。
2. **补宏。** 确认 Android 的 Scripting Define Symbols 里出现了 `ENABLE_PICO_XR_SDK`（并保留 `PICO_SPATIALIZER`）。启用 loader 后 SDK 应该会自动加；没加就手动补。
3. **`PXR_ProjectSetting`。** 打开 `handTracking`；立体渲染保持 Multiview；刷新率先用系统默认。MR 相关开关留到 P2。
4. **Player Settings。** 包名沿用 `com.SAO.CallMeMerlin`；Target API Level 设成 PICO Store 的要求；Graphics API 以 PICO 文档推荐为准。
5. **打包上真机。** 打包 `Turtorial.unity`，安装到 Swan（Build And Run，或 `pico-cli app install <apk>`）。崩溃时用 `pico-cli log -b crash -n 200` 收集日志。
6. 用 `pico_xr_status` 检查 SDK 状态。

**验收：** 原来的 VR 竞技场能在 Swan 上启动，头部追踪正常，能看到自己的手，logcat 没有 PXR 报错。

### P2 MR 能力验证 spike（1–2 天，关键风险）

用一个独立的测试场景，回答 Refine 笔记第 7 节和 DevRel 问题清单里的几个平台问题。结论决定 P6 和 P7 的做法，也可能决定退回 VR 竞技场。

1. **透视**：打开 `videoSeeThrough`，相机清屏颜色的 alpha 设为 0；关闭 URP HDR 和后处理；检查 PixPlays 透明粒子会不会把透视"打穿"（alpha 写入问题）。
2. **房间数据**：
   - 调用 `StartSceneCaptureAsync`，确认玩家是否必须先做房间扫描；
   - 读出语义标签（墙、地板、桌子、沙发等）和场景盒子、平面，在空间里画出来，看是否和真实墙面对齐；
   - 打开空间网格，看网格质量和更新频率。
3. **透视里挖洞**：在一面真实墙上用 stencil 挖一个洞，洞里显示一个虚拟场景，确认合成效果。这也是 DevRel 问题第 4 条：stencil 还是 alpha。
4. **遮挡**：用只写深度的 shader 渲染房间网格，验证虚拟物体走到真实家具后面会被挡住；再试一下 `environmentDepth`，看能不能做手的动态遮挡。
5. **权限和流程**：记录需要哪些权限，以及首次启动时的系统弹窗流程。

**验收：** 写一份结论（追加到本文第 8 节）：能拿到哪些数据、精度如何、是否需要房间扫描、挖洞用哪种方案、遮挡是否可用。**如果墙面数据不可用，就决定 MR 塔防退回"虚拟墙壁 + 透视"或 VR 竞技场。**

### P3 手势与识别修复（1–2 天）

1. **确认手部数据**：provider 是 "PICO Hands"，26 个关节都有数据；对齐关节坐标系和手腕 pivot。
2. **调手势阈值**：调整 5 种姿势的手型阈值（`HandAsset/HandPose`），只调资源，不改代码。
3. **双手宽容窗口**：Beam 和 Shield 这类双手法术，允许左右手进入姿态的时间差在 150–200 ms 以内。改在 `MagicManager` 的双手匹配里。
4. **水元素三角形**：放宽拐角判定，或者换成更容易画的图形（和元素克制设计一起定）。
5. **Spellbook 捏合**：确认 XR Hands 的捏合数据在 PICO 上可用。

**验收：** 每种姿势做 20 次，识别率 ≥ 95%，误触发 ≤ 1 次；Beam 和 Shield 在松开后 100% 能关闭，按住时一次就能触发。

**退路：** "PICO Hands" 的质量不够时，先试 `highFrequencyHand` 或 `adaptiveHand`，再考虑改用 PICO 原生手部 API（约多 2–3 天）。

### P4 单人化与特效性能（2 天）

1. **单人本地模式**：验证 Fusion 2 `GameMode.Single` 能否跑通现有的生成、伤害和特效路径。如果不行，把生成和伤害抽到接口后面，单人版不依赖网络。去掉 PvP 相关的流程和 UI。
2. **特效性能**（笔记第 1 节）：
   - **瞬时卡顿**：加载阶段用 `ShaderVariantCollection.WarmUp()` 预热；法术特效全部改用对象池复用，替换掉 `Runner.Spawn` 加 `AutoDestroy`。
   - **持续掉帧**：逐个特效降级，包括减少粒子数和尺寸、去掉 soft particles 和扭曲、删除粒子光源、贴图改成 ASTC、shader 换成 URP Particles Unlit 加法混合。
   - **测量**：用 Metrics HUD 和 `pico-cli` 的 profiler 逐个法术记录 GPU/CPU 帧时间、首次释放卡顿和 GC，写进 `Docs/PicoSwan-Perf-Optimization.md`（2026-11-03 已有第一轮真机基线和优化方案）；必要时用 RenderDoc for PICO 抓帧。
   - Swan 是双 4K 屏，填充率压力大。可以依次尝试 Render Scale、FFR 或 ETFR、Super Resolution。
3. **性能 HUD**：屏幕上显示帧时间、draw call 和粒子数，供后续各阶段使用（Vibe Lab 总览"性能工具"）。

**验收：** 最重的法术（Beam、Blast）连放时稳定在原生刷新率；首次释放不卡顿；产出优化前后对比数据，可以直接放进作品集。

### P5 PvE 核心：水晶、敌人、波次（3–4 天）

1. **水晶**：放在地板或桌面上（由 `IRoomProvider` 给出位置），有血量和被攻击的反馈；开局检查水晶周围是否有足够的空地。
2. **精灵角色管线**：在 Party Game Character Pack 基础上做邪恶变种（帽子、配色、发光眼、体型 blend shape），加卡通、溶解、受击闪白 shader，补充攻击、破墙、预警、硬直动画。素材包不能进公开仓库（Single Entity 授权）。
3. **敌人 AI**：状态机为生成 → 寻路到水晶 → 攻击水晶 → 被打时转向玩家。地面敌人用运行时 `NavMeshSurface`，根据房间网格烘焙，家具作为障碍；飞行敌人用 steering 加避障。
4. **敌人类型**：先做冲锋型、飞行型、护盾型、分裂型（潜伏型放在 P6，Boss 放到扩展）。
5. **元素克制表**：冰怕火、火怕水、石头只吃风等，具体数值另定。
6. **波次导演**：控制每波的敌人组合、节奏和间歇，难度递增。
7. **打击感**：攻击前有预警动作，受击有硬直和闪白，死亡化成烟或糖果，配音效。
8. **性能**：敌人池化，同屏 15–20 只（实测后再定），GPU skinning。

**验收：** 在 VR 竞技场或假房间里，能完整打完 3 波以上；同屏上限的敌人加法术同时出现时不掉帧。

### P6 MR 塔防：破墙（3–4 天，依赖 P2 的结论）

1. **`IRoomProvider` 和 PICO 实现**：输出墙（平面加朝向）、地板、家具盒、房间网格；编辑器里的 `FakeRoomProvider` 读一个预设房间。
2. **墙外世界**：每面墙外侧放一个风格化的暗黑森林。
3. **破洞**：在墙面上用 stencil 写入洞形遮罩，只有洞里显示墙外世界；洞边缘加一圈参差的破口 mesh。洞的位置和大小由法术命中点决定。
4. **风格化碎块**：拿不到相机画面，所以碎块不追求和真实墙面同色，而是做成发光的魔法碎片。
5. **静态遮挡（洞前面的真实物体要挡住洞）**：只扫描一次房间，不做持续更新。用只写深度（`ColorMask 0`）的 shader 先画一遍房间网格，网格来源有三种（2026-11-03 讨论，**待定**）：

   | 方案 | 做法 | 主要代价 |
   |---|---|---|
   | A. Box3D 合并 | 家具盒子加墙、地板、天花板，用 `Mesh.CombineMeshes` 合成一个网格 | 盒子是实心的：桌子底下、椅子腿之间的空隙也会挡住精灵和墙洞；没有杂物 |
   | B. 空间网格快照 | 启动时调用一次 `QueryMeshAnchorAsync`，合成一个静态网格，然后停掉网格子系统 | 覆盖范围受系统扫描程度限制（文档称约 5 m）；墙、天花板、地板的三角形要按顶点语义标签剔掉，否则会挡住洞 |
   | **C. 结合（倾向）** | 遮挡用 B，玩法（寻路、碰撞、水晶摆放）用 Box3D | 维护两套数据 |

   倾向 C 的依据：P2 中 app 启动几秒就拿到 66 块网格（约 8.3k 三角形），当时并没有重新扫描，说明系统缓存着已扫描的房间网格，取一次就够。未核实：5 m 的覆盖范围在这个约 8 × 13 m 的房间里是否成立；按标签剔除墙面三角形的精度够不够。
6. **真实的手（像 Vision Pro 一样抠出真手，不显示虚拟手模型）**：
   - **已核实（2026-11-03）**：PICO 把这个能力叫 **Upper limb visibility**，`UpperLimbRenderMode`（Default / Visible / Hidden），会实时分割出手臂和手持物体。但它**只在 Spatial SDK（Kotlin）的 Stage 里提供**（本地文档 `spatial-sdk_content-layout-and-presentation_upper-limb-visibility.md`）。Unity SDK 6.1.1 的源码和文档里都没有这个功能。Swan 实测：PICO XR 模式下的 Turtorial 显示的是**虚拟手模型**，系统不会自动给 XR 应用套用真手。
   - **待试验**：在 Unity 打包时手动往 manifest 里加 `<meta-data android:name="pico.spatial.stage.upperlimb" android:value="1" />`（Spatial SDK 的 Stage 用的就是这个键，1 = 显示上肢），看系统会不会对 PICO XR 应用生效。文档没写这种用法，结果可能是生效，也可能被忽略。
   - **试验失败时的退路**：用 PICO Hands 的手部网格，放大约 5%，以最高优先级只写深度，让手后面的虚拟内容画不出来，透视里的真手就会露出来。局限是前臂和袖子不在网格里；追踪丢失时网格会消失；需要同时隐藏本地玩家的虚拟手模型。
   - 同时在 DevRel office hours 上问：Unity 什么时候开放 Upper limb visibility。
7. **开场序列**：墙上出现裂纹、传来砸墙声、精灵破墙而入。这也是宣传片的第一个镜头。
8. **墙洞即出生点**；**墙后潜伏的精灵**：墙上只显示影子或剪影，配方位声音提示，玩家用 Beam 或 Blast 轰开墙才能打到它。
9. **退路**：没有场景数据时，在边界处生成虚拟墙；或者直接进 VR 竞技场。

**验收：** 在一个真实房间里完整打一局：开场破墙、精灵从墙洞进来、绕开家具、被家具挡住时看不见、轰开墙把潜伏精灵打出来。

### P7 教程关（1–2 天）

按笔记第 2 节来做：
- **第一波就是教程**：先出一只不会还手的训练精灵，每次只教一个元素加一个姿态。
- **描红引导**：画图形时空中显示淡淡的模板轮廓；加一只用真实手部数据录制回放的"幽灵手"做示范；连续失败 3 次自动慢放演示。
- **教程兼做校准**：记录玩家画的图形，作为个人模板，或用来调整识别阈值。

**验收：** 没玩过的人不看说明，能独立学会全部姿态和至少三种元素。

### P8 上架 PICO Store 与打磨（2 天）

1. 在 PICO Developer Console 创建应用，拿到 App ID；接入权限校验（Entitlement Check）和排行榜，放在 `IPlatformServices` 后面。
2. 用 SDK 的 IconConfigurator 配置图标；准备商店素材和一分钟以内的短视频（V2–V4 都要交）。
3. 写隐私政策，覆盖手部追踪、透视和场景数据；如果保留 Photon Voice，还要写麦克风。
4. 舒适度和安全：坐着能玩，首次启动有空间检查和引导。
5. 对照 Store Review Guidelines 自查，然后打 Release 包（关闭 Development Build）提交审核。

**验收：** 提交审核成功；被打回的话，原因记进本文。

### 扩展（时间够再做）

Boss 战、更多元素和敌人、以 PICO 空间音频播放法术音效（`PICO_SPATIALIZER` 已启用）。合作多人（Fusion Host Mode）不在本次范围内。

## 5. 风险

| 风险 | 影响 | 应对 |
|---|---|---|
| 墙面或房间数据有限，或必须先扫描房间 | MR 塔防的核心卖点做不成 | P2 先验证；退路是虚拟墙壁或 VR 竞技场 |
| PICO Hands 的手势质量不如 Quest | 识别率达不到 95% | 调阈值，加双手宽容窗口，开 `highFrequencyHand`，最后考虑原生 API |
| 透明特效把透视"打穿" | MR 下特效周围出现黑边或闪烁 | P2 就用 PixPlays 特效测试；P4 换成 URP Particles Unlit 时一并修 |
| Swan 的像素量导致 GPU 超预算 | 掉帧，拿不到 5★ | P4 的分级手段；同屏敌人加特效的预算在 P5 实测 |
| Fusion `GameMode.Single` 行为和预期不同 | 单人版仍依赖网络 | 把生成和伤害抽到接口后面 |
| Unity 没有开放 Upper limb visibility，手动加的 manifest 键也不生效 | 打墙时手被洞里的竞技场盖住，看起来像手伸进了墙里 | 退回手部网格只写深度（P6 第 6 项）；同时向 DevRel 要 Unity 接口 |
| PICO SDK 跟踪的是 `#main` 分支 | 上游更新可能悄悄带进破坏性改动 | 稳定后固定到具体 commit |
| AI Assistant 2.17.0-pre.1 是预览版 | 编辑器里的 MCP 不稳定 | 只影响开发工具，不影响 APK；出问题时重启编辑器 |
| 素材授权 | 上架或开源时违规 | PixPlays 确认是谁的账号买的、是否允许商业发布；Character Pack 不进公开仓库 |

## 6. 待确认问题

1. **Vibe Lab 时间线**：V2–V4 和最终截止日期，决定 P5–P8 能做到什么程度。
2. **Swan 规格**：原生刷新率、是否有眼动（决定能否用 ETFR），以及试用是否附带 NDA。
3. **平台能力**：P2 要回答的问题，也可以在 office hours 问 DevRel：墙和房间数据、是否必须先扫描房间、透视挖洞用 stencil 还是 alpha、手部追踪的范围。
4. **非技术**：和 Weibo Xu 商量参与方式、署名和奖金分配；确认 PixPlays 的授权。
5. **静态遮挡用哪种网格**：Box3D 合并、空间网格快照，还是两者结合（P6 第 5 项，目前倾向结合）。
6. **问 DevRel**：Unity 什么时候开放 Upper limb visibility；`pico.spatial.stage.upperlimb` 这个 manifest 键对 PICO XR 应用是否有效。

## 7. 时间线

| 日期 | 事项 |
|---|---|
| 2026-10-23 | V1 / Concept Lock 截止（vault 里有提交版文档，是否已发给 DevRel【待核实】） |
| 10/29、11/2、11/5、11/9 | DevRel office hours（整个活动期间至少参加 2 场） |
| 【待核实】 | V2、V3、V4 的提交日期（每次要交 APK、设计文档、一分钟以内的视频） |

## 8. 进度记录

| 日期 | 进展 |
|---|---|
| 2026-10-26 | 从 `1db68b1c` 切出分支。安装 PICO CLI 0.6.1，用 local scope 配置 Claude Code。安装 PICO SDK 6.1.1 等包，补上 init 漏掉的 USD fork，切到 Android；`unity-mcp` 已能列出 62 个工具（其中 10 个 `pico_xr_*`）。提交 `52983023` |
| 2026-10-26 | Swan 已到手。打开 USB 调试后 adb 连通：序列号 `PB311XHGKC220161G`，model `B3110`，product/device `swan`，PICO OS 6.2.0（Android 16，API 36），arm64-v8a，屏幕 4160×2176（合并后的双眼） |
| 2026-11-03 | 10-27 的 MR 破墙代码和 `.ai/` 文档都没有提交，已经丢弃（备份在本地 stash `4bb5eba6`）。讨论了 P6 的两个问题：①静态遮挡的网格来源（Box3D 合并、空间网格快照或两者结合，待定）；②真实的手：PICO 的 Upper limb visibility 只在 Spatial SDK 里提供；Swan 实测 Turtorial 显示的是虚拟手模型；计划试验手动在 manifest 里加 upperlimb 键 |
| 2026-11-03 | 第一次真机性能测试（16 个特效，Dev build）：Beam 和 Shield 是 GPU 瓶颈（FireBeam 的 GPU 时间 57ms，空闲时 6.2ms）；NetworkRig 上有两个 MagicManager，导致每次施法触发两次；首次施放卡顿来自 Vulkan 管线编译（19 次，最长 47ms）。数据、分析和方案见 `Docs/PicoSwan-Perf-Optimization.md`，脚本在 `Tools/perf/` |
