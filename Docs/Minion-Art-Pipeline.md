# 小人美术资源执行流程

> 日期：2026-11-09　分支：`feature/pico-swan`
> 适用范围：金币矿车玩法里所有小人（敌人和友军）的模型、配件和动画。玩法设计见 [CoinHeist-GameDesign.md](CoinHeist-GameDesign.md) §6、§7。
> 状态：流程已定。阶段 0（动画重定向验证）已完成，Blender 和 Unity 两段都跑通，结果见 §4 阶段 0。

## 1. 已定的三条原则

| 议题 | 决定 | 原因 |
|---|---|---|
| 动画来源 | Mixamo 动作在 **Blender 里重定向**到小人骨架，导出成 Generic 动画；不把模型改成 Unity Humanoid | 自带的 7 个动画是 Generic 的，改成 Humanoid 很可能全部失效；在 Blender 里还能顺手修正手臂插进身体的问题 |
| 配件范围 | **只做刚性配件**（帽子、武器、背包、盾牌、金币袋），直接挂在骨骼上；不做会变形的衣服 | 衣服要蒙皮，还要跟着胖瘦 blendshape 变形，成本高。身体靠颜色和脸区分，肩带画在贴图或 shader 上 |
| 试点 | 先用**拾荒者**走完全流程，通过后再批量做 | 配件只有一个麻袋，动作只有跑、弯腰捡、背着跑，最便宜 |

## 2. 素材现状（已核对）

- 模型：`Assets/Pack_PartyCharacters/Models/capsule_character.fbx`，Generic 导入，FBX 内不带动画。
- 骨架：19 根骨骼，命名与 Mixamo 相同但没有 `mixamorig:` 前缀。有 Hips、Spine、Spine1、Spine2、Head，左右各有 Shoulder、Arm、ForeArm、Hand、UpLeg、Leg、Foot。**没有脖子、手指、脚趾**。
- 自带动画 7 个：Idle、Jump、Lose、Win、fall、running default、running moving hat。
- Unity 小人编辑器（`CharacterCustomizerWindow`）能改：身体材质、脸、帽子、体型 blendshape。不能加配件。
- 小人在游戏里的缩放：普通 0.14 倍（约 25 cm 高），大块头约 0.2 倍。

## 3. 总流程图

```mermaid
flowchart TD
    A0([开始：一类小人的角色设定]) --> A1

    subgraph S0[阶段 0 · 一次性验证]
        V1[从 Mixamo 下载 2 个测试动作<br/>Without Skin · 30 fps] --> V2[Blender 重定向到小人骨架]
        V2 --> V3{效果可用？<br/>不穿模、不抖}
        V3 -- 否 --> V4[调整重定向方法<br/>或改用 Unity Humanoid]
        V4 --> V2
    end
    V3 -- 是 --> A1

    subgraph S1[阶段 1 · 角色外形]
        A1[Unity 小人编辑器做基础版<br/>身体颜色 · 脸 · 帽子 · 体型] --> A2[截图：正面 / 侧面 / 3/4]
        A2 --> A3[Codex 出整体设计图<br/>基础版 + 配件]
        A3 --> A4{用户审核}
        A4 -- 不通过 --> A3
        A4 -- 通过 --> A5[Codex 拆分配件白底图<br/>每件正、侧两视图 + 挂点标注]
    end

    subgraph S2[阶段 2 · 配件建模]
        A5 --> B1{配件类型}
        B1 -- 规则硬表面<br/>剑 盾 镐 炸药 麻袋 --> B2[Blender 手工建模<br/>低多边形 + 调色板]
        B1 -- 有机或复杂造型 --> B3[先问用户是否用 Tripo 额度]
        B3 --> B4[Tripo 生成] --> B5[Blender 减面<br/>改成调色板颜色]
        B2 --> B6[导出 FBX → Unity]
        B5 --> B6
        B6 --> B7[挂到骨骼：Head / Hand / Spine2 / Hips]
    end

    subgraph S3[阶段 3 · 动画]
        C0[列出这类小人需要的动作] --> C1{逐个动作分档}
        C1 -- 1 现成的 --> C2[直接用自带动画]
        C1 -- 2 上下半身可拆 --> C3[分层叠加<br/>下半身原动画 + 上半身固定姿势]
        C1 -- 3 物理感的 --> C4[程序化：代码控制]
        C1 -- 4 Mixamo 有 --> C5[下载 → Blender 重定向<br/>→ 修手臂穿模 → 导出]
        C1 -- 5 简单且没参照 --> C6[直接写关键帧生成]
        C1 -- 复杂且没参照 --> C7[改角色设计绕开]
        C7 --> C0
    end

    B7 --> C0
    C2 --> D1
    C3 --> D1
    C4 --> D1
    C5 --> D1
    C6 --> D1

    subgraph S4[阶段 4 · 组装和验收]
        D1[做成 Prefab<br/>Animator + 配件 + 状态机] --> D2[编辑器里逐个动作截图检查]
        D2 --> D3[装到 Swan 上看]
        D3 --> D4{用户验收}
        D4 -- 不通过 --> D5[回到出问题的阶段]
    end
    D4 -- 通过 --> E([完成，做下一类小人])
```

## 4. 各阶段说明

### 阶段 0：动画重定向验证（只做一次）

目的是在批量下载之前，确认"Mixamo → Blender → 小人骨架 → Unity Generic 动画"这条线走得通。

1. 从 Mixamo 下载 2 个测试动作（一个投掷、一个晕眩），格式 FBX，Without Skin，30 fps。
2. 在 Blender 里导入小人 FBX 和动作 FBX，按骨骼名对应（去掉 `mixamorig:` 前缀），复制旋转并修正两套骨架静止姿势的差别。
3. 导出，在 Unity 里播放，检查：手臂有没有插进身体、脚有没有滑、有没有抖动。

**通过标准**：两个动作在 Unity 里播放自然，手臂不穿过身体。不通过就调整方法；实在不行，退回到 Unity Humanoid 方案并重做自带的 7 个动画。（结果：通过，不需要退回。）

**2026-11-09 验证结果（只做了 Blender 这一段）**

测试动作：Mixamo 的 Throw Object 和 Dizzy Idle（X Bot，FBX，With Skin，30 fps）。脚本是 `~/Assets/CallMeMerlin/Mixamo/retarget.py`，用无界面的 Blender 运行；输出在 `~/Assets/CallMeMerlin/Mixamo/retargeted/`。

![重定向测试：上两行是 Throw Object 的正面和侧面，下两行是 Dizzy Idle](art-pipeline/retarget-test-throw-dizzy.jpg)

| 项 | 结果 |
|---|---|
| 骨骼对应 | 19 根骨骼全部按名字对上；两套骨架都是 T-pose，但朝向相差 180°，脚本里已处理 |
| 比例 | 小人腿长是 X Bot 的 0.74 倍，胯部位移按这个比例缩放 |
| 手臂穿模 | 直接套用时手臂垂下会埋进身体；脚本里把下垂的上臂向外撑开 25° 后解决 |
| Dizzy Idle（上半身小幅晃动） | **可用** |
| Throw Object（先深弯腰捡东西再投） | **部分可用**：投掷那一段可以；深弯腰时胶囊身体会对折，手臂横过身体时仍会穿模 |

结论：
- 这条线走得通，站立类、上半身小幅度的动作效果好。
- **深弯腰、手臂横过身体的动作不适合胶囊身材**。选动作时避开，或者只截取其中一段（Mixamo 下载前可以用 Trim 裁剪）。"弯腰捡东西"建议改成档 5 自己做一个小幅度的下蹲。
- 每个动作有三个可调参数：上臂外撑角度（25°）、脊柱弯曲保留比例（0.5）、头部转动保留比例（0.3）。

**2026-11-09 Unity 段的验证结果**

![Unity 里采样的结果：第 1–2 行 Throw Object，第 3–4 行 Dizzy Idle；每组上面是正面、下面是侧面](art-pipeline/retarget-test-unity.jpg)

- **走 FBX 导入这条路不行。** Blender 导出的 FBX 在 Unity 里骨架根节点的缩放是 1（素材包原来是 0.01），朝向也差 180°，动画一播模型就被放大 100 倍。
- **改成了 JSON 中转，已跑通。** `retarget.py` 现在导出 JSON：每帧每根骨骼相对静止姿势的世界旋转增量，加上胯部位移。Unity 里的 `Assets/Editor/Minions/MixamoClipBuilder.cs` 把它乘到小人预制体的静止姿势上，生成 `.anim`，放在 `Assets/Minions/Animations/`。
- 生成的动画只有 19 根骨骼的局部旋转和 Hips 的局部位置（79 条曲线），结构和素材包自带的动画一样，**模型导入设置不用改，自带的 7 个动画不受影响**。
- 两个动作在带帽子的小人预制体上采样，姿势和 Blender 里一致，手臂在站立姿势下不穿模。
- **帽子不会和身体脱开（更正）。** 第一次截图里帽子看起来离开了身体，是截图方法的问题：编辑器里连续采样截图时，身体的蒙皮网格晚一步更新，帽子（普通的子物体）是当前帧，两者错开了。让蒙皮每次渲染都重算之后，帽子在所有帧都贴在头上。结构上，帽子是 `Head` 骨骼下的刚性子物体（`Head/customize_objects/帽子`，不蒙皮），身体顶部的顶点 100% 绑定在 `Head` 上，所以两者一定一起动。
- **真正的限制是身体会对折。** 素材包自带的 7 个动画从不转动 `Head` 骨骼（实测 0°），而 Mixamo 的动作会转（Throw Object 最大 59°，Dizzy Idle 29°）。`Head` 骨骼的轴心在身体中上部（高 1.56，身体顶在 2.33），它一转，胶囊的上半截就跟着折过去。小幅度（Dizzy Idle）看起来是歪头，可以接受；大幅度（Throw Object 的深弯腰）身体折成两截，不好看。重定向时应该把 `Head` 的旋转按比例减弱，和脊柱一样处理。
- **已加上头部减弱参数（默认保留 30%）并重新生成。** 对比如下：Dizzy Idle 的帽子和上半身基本保持直立，晃动由胯部和脊柱完成，干净很多；Throw Object 投掷后段身体不再折成两截。Throw Object 开头的深弯腰仍然是整个身体趴下去，那是胯部的动作，这个参数管不到，这一段应该在 Mixamo 里裁掉。

![头部旋转减弱前后对比](art-pipeline/retarget-head-damping.jpg)
- **还没验证**：用 Animator 在运行时播放和过渡（现在只用 `SampleAnimation` 逐帧采样检查过），以及缩放到 0.14 倍后在真机上的样子。

### 阶段 1：角色外形

- 基础版只用编辑器已有的选项：身体颜色、脸、帽子、体型。
- 给 Codex 的图要带上小火车或金币做比例参照，提示词里写明"小人约 25 cm 高，配件要粗大、轮廓清楚"。
- 整体图由用户审核，通过后才拆分配件。
- 拆分图要求：每个配件单独一张白底图，正面和侧面两个视图，标出挂在身体的哪个位置。

### 阶段 2：配件建模

| 配件类型 | 做法 | 面数目标 |
|---|---|---|
| 规则硬表面（剑、盾、镐、炸药、麻袋、箱子） | Blender 手工建模，用 `lowpoly_builder.py` 和 `TrainPalette.png`，和火车同一套风格 | 几十到三百面 |
| 有机或复杂造型（动物头套、怪异帽子） | Tripo 生成，再在 Blender 里减面、改成调色板颜色 | 减到五百面以内 |

- Tripo 每次生成可能消耗额度，**用之前先问用户**。
- 所有配件共用火车的调色板材质，不新增材质，方便合批。
- 配件是骨骼的刚性子物体，不蒙皮。挂点：头（帽子）、手（武器、金币）、Spine2（背包、麻袋）、Hips（腰带上的东西）。
- Blender 源文件放在 `~/Assets/CallMeMerlin/Models/`，导出的 FBX 放在 `Assets/Train/Models/` 或新建的 `Assets/Minions/Models/`。

### 阶段 3：动画

每个动作按成本从低到高归到一档，能用低档的就不用高档的：

| 档 | 做法 | 例子 |
|---|---|---|
| 1 | 直接用自带动画 | 跑、跳、倒地、庆祝、沮丧 |
| 2 | 分层叠加：下半身用原动画，上半身换固定姿势（Avatar Mask 或在 LateUpdate 里覆盖手臂旋转） | 举着金币跑、背着麻袋跑 |
| 3 | 程序化：代码控制 | 受击压扁回弹、击退、跳车抛物线、晕眩摇晃 |
| 4 | Mixamo 下载后在 Blender 重定向 | 投掷、弯腰捡东西、坐地晕眩 |
| 5 | 直接写关键帧生成 | 简单的单个动作，比如挥一下手臂 |
| — | 复杂的全身动作且没有参照 | 改角色设计绕开，不硬做 |

**Mixamo 选动作时的限制**：小人没有手指和脖子，避开靠手指（抓握、指向）和靠头颈（点头、转头）表现的动作。

**Mixamo 文件管理和命令**：原始下载放在 `~/Assets/CallMeMerlin/Mixamo/raw/`，重定向后的 JSON 放在 `~/Assets/CallMeMerlin/Mixamo/retargeted/`，都不进 git；生成的 `.anim` 放进 `Assets/Minions/Animations/`。

```bash
/Applications/Blender.app/Contents/MacOS/Blender -b --python ~/Assets/CallMeMerlin/Mixamo/retarget.py -- <动作.fbx> <输出.json> <预览图.png> <上臂外撑角度，默认 25> <脊柱弯曲保留比例，默认 0.5> <头部转动保留比例，默认 0.3>
```

然后在 Unity 里调用 `MixamoClipBuilder.Build(json 路径, 是否循环)`。

### 阶段 4：组装和验收

- 每类小人一个 Prefab：Animator、配件、对应的 `MinionArchetype` 数值。
- 编辑器里先逐个动作截图自查，再装到 Swan 上，由用户戴头显验收。
- 上真机时顺带测一次帧时间（同屏 15 个小人的目标见设计文档 §10.9）。

## 5. 试点：拾荒者

| 项 | 内容 |
|---|---|
| 行为 | 不上车，只捡散落在地上的金币，捡到 1 枚就跑向墙洞 |
| 基础版 | 马桶搋子帽（pump），棕色身体 |
| 配件 | 一个麻袋（Blender 建模，已完成），挂在 Spine2 |
| 动作 | 跑（档 1）、弯腰捡（档 4，Mixamo；不行就档 5）、背着麻袋跑（档 2）、被打倒（档 1 fall）、受击（档 3） |

### 5.1 试点进度（2026-11-09）

| 步骤 | 状态 | 说明 |
|---|---|---|
| 基础版 | 完成 | `Assets/Minions/Prefabs/Scavenger.prefab`（素材包 pump 预制体的变体）：棕色身体（Brown 1）+ 马桶搋子帽 + 原来的惊讶脸。敌人不用蓝色系身体，避免和友军混淆 |
| 整体设计图 | 通过（用户 2026-11-09） | `~/Assets/generated/CallMeMerlin/minions/scavenger-concept.png`：右肩背一个打补丁的麻袋，袋口露出金币 |
| 配件拆分图 | 完成 | `~/Assets/generated/CallMeMerlin/minions/scavenger-sack-breakdown.png`（Codex，正、侧、背三视图，红点是抓握点） |
| 麻袋建模 | 完成 | Blender 手工建模（脚本 `~/Assets/CallMeMerlin/Models/build_sack.py`，源文件 `minion_sack.blend`），604 个三角面，用火车的调色板材质；导出为 `Assets/Minions/Models/Sack.fbx` |
| 挂到小人身上 | 完成 | 麻袋挂在上胸骨骼 `Spine2` 下（不挂在手上）：拽麻袋的手臂姿势相对上胸是固定的，所以麻袋跟着上胸走就一直在手里。位置和朝向是 `MinionClipAuthor` 里的 `SackGrip`、`SackHang` 两个常量 |
| 分层叠加验证（档 2） | **通过** | 不需要 Avatar Mask：覆盖层的动画里只放右臂的曲线，其余骨骼自然沿用基础层。用 Animator 实际播放验证过：腿在跑，右臂保持举起 |
| 拽麻袋姿势 | 完成 | `Pose_CarrySack.anim`；右臂用两段 IK 算出来，指尖正好够到袋口 |
| 下蹲捡东西（档 5） | 初版 | `PickUp.anim`，约 0.6 秒；下蹲时脚会离地约 9 cm（按 0.14 倍缩放后约 1.3 cm），待修 |
| Animator | 完成 | `Scavenger.controller`：基础层 Idle、Run、Jump、Fall、PickUp、Dizzy（代码里用 CrossFade 切换），第二层 Carry 是覆盖层 |
| 行为代码（寻路、捡金币、撤离） | 编辑器里跑通 | 见设计文档 §10.3 的实现状态；真机还没测 |

![基础版：正面、侧面、3/4、背面](art-pipeline/scavenger-base.jpg)

![整体设计图（Codex 生成，待审核）](art-pipeline/scavenger-concept.jpg)

![麻袋拆分图](art-pipeline/scavenger-sack-breakdown.jpg)

![背着麻袋跑（Animator 实际播放的两帧）：正面、右侧、背面、背后 3/4](art-pipeline/scavenger-with-sack.jpg)

![下蹲捡东西：正面、侧面、背后 3/4](art-pipeline/scavenger-anim-pickup.jpg)

写姿势和关键帧动画的工具是 `Assets/Editor/Minions/MinionClipAuthor.cs`，菜单 Tools > Minions > Build Scavenger Animations 可以重新生成。

## 6. 动画清单

档位见 §4 阶段 3：1 = 直接用自带动画，2 = 分层叠加，3 = 程序化，4 = Mixamo 重定向，5 = 自己写关键帧。"状态"一栏里，"已有"指资源已经在项目里，"待做"指还没做。

### 6.1 所有小人通用的动作

| 动作 | 用在哪 | 做法 | 档 | 状态 |
|---|---|---|---|---|
| 站立 | 待机、车上停留 | 自带 `Idle` | 1 | 已有 |
| 跑 | 追车、撤离 | 自带 `running default`；不同小人用播放速度区分 | 1 | 已有 |
| 从墙洞进场 | 破墙后跳进房间 | 自带 `Jump` + 脚本位移 | 1+3 | 动画已有，脚本待做 |
| 跳上车 / 跳下车 | 起跳点 ↔ 乘客位 | 自带 `Jump` + 脚本抛物线（设计文档 §10.5） | 1+3 | 动画已有，脚本待做 |
| 受击 | 被法术打中但没倒 | 身体压扁回弹 + 闪白 + 击退位移 | 3 | 待做 |
| 被击飞下车 | 在车上被打中 | 自带 `fall` 前半段 + 脚本抛物线 | 1+3 | 动画已有，脚本待做 |
| 倒地消失 | 血量归零 | 自带 `fall`，停在最后一帧后缩小消失 | 1+3 | 动画已有，脚本待做 |
| 眩晕（Earth） | 被控制 1.5 秒 | `DizzyIdle`（Mixamo，头部 30%） | 4 | **已有**（本次生成） |
| 减速（Water） | 被控制 3 秒 | 跑步动画播放速度 × 0.5 | 3 | 待做 |
| 被吹走（Wind） | 击退 1.5 m | 自带 `fall` 前半段 + 位移 | 1+3 | 动画已有，脚本待做 |
| 着火（Fire） | 持续伤害 | 跑步加速 + 身上火焰粒子，不换动画 | 3 | 待做 |

### 6.2 各类小人专有的动作

| 小人 | 动作 | 做法 | 档 | 状态 |
|---|---|---|---|---|
| 普通小偷 | 在车上取金币 | 自带 `Win` 的前半段（抬手），金币飞到手上 | 1 | 已有 |
| 普通小偷 | 举着金币跑 | 下半身 `running default` + 上半身"双臂上举"固定姿势 | 2 | 姿势待做 |
| 飞毛腿 | 冲刺跑 | `running default` × 1.6 速度 + 上半身"前倾"固定姿势 | 2 | 姿势待做 |
| 大块头 | 重步走 | `running default` × 0.6 速度 + 每步落地时身体下沉一下 | 1+3 | 待做 |
| 大块头 | 落到车上 | `Jump` + 落地时矿车晃动、堆顶震出金币（`Spill`） | 1+3 | 接口已有，脚本待做 |
| 大块头 | 抱着 3 枚金币跑 | 下半身跑 + 上半身"双臂抱在胸前"固定姿势 | 2 | 姿势待做 |
| 拾荒者 | 捡地上的金币 | 小幅度下蹲再起来，单手往下够（约 0.5 秒） | 5 | 待做 |
| 拾荒者 | 背着麻袋跑 | 下半身跑 + 上半身"单手过肩拽着麻袋"固定姿势 | 2 | 姿势待做 |
| 稀有肥羊 | 满屋乱跑 | 自带 `running moving hat`（帽子会颠） | 1 | 已有 |
| 稀有肥羊 | 挑衅 | 自带 `Win` | 1 | 已有 |
| 炸药手 | 举着炸药站立 / 走 | `Idle` 或跑 + 右臂"单手举过头"固定姿势（`Pose_HoldBomb`，覆盖层） | 2 | 已做 |
| 炸药手 | 投掷 | 代码写的全身关键帧 `ThrowBomb`（0.62 秒：后仰蓄力 → 0.28 秒出手 → 随势下压 → 站直）。没用 Mixamo 的 `Throw Object`：自己写的出手时刻是确定的，方便和炸药脱手对齐 | 5 | 已做 |
| 雇佣兵（敌人时） | 晕眩等待招安 | 自带 `fall` 停在最后一帧（坐地），头顶价格 | 1 | 已有 |
| 雇佣兵 | 招安成功 | 自带 `Win` + 换成蓝色 + 金币特效 | 1+3 | 动画已有，脚本待做 |
| 友军（通用） | 罢工 | 自带 `Lose` 循环 + 变灰 | 1+3 | 动画已有，脚本待做 |
| 友军（通用） | 欠薪离开 | 跑向墙洞 | 1 | 已有 |
| 押车手 | 把敌人撞下车 | 身体向前冲一下再弹回（脚本位移）+ `Jump` 的起跳段 | 1+3 | 待做 |
| 冲锋手 | 冲锋 | 同飞毛腿的冲刺跑 | 2 | 同上 |
| 冲锋手 | 撞倒敌人 | 接触瞬间停顿 + 压扁回弹 | 3 | 待做 |
| 法师 | 施法 | 单臂抬起指向目标再放下（约 0.6 秒） | 5 | 待做 |
| 回收员 | 捡金币 | 同拾荒者 | 5 | 同上 |
| 回收员 | 把金币扔回车里 | 同炸药手的投掷段 | 4 | 同上 |
| 火车司机 | 坐在驾驶室 | 自带 `Idle` | 1 | 已有 |

### 6.3 需要新做的资源汇总

| 类别 | 内容 | 数量 |
|---|---|---|
| 上半身固定姿势（档 2） | 双臂上举、前倾、双臂抱胸、单手过肩、单手举过头 | 5 个姿势 |
| 自己写关键帧（档 5） | 下蹲捡东西、单臂施法 | 2 个短动画 |
| Mixamo（档 4） | `Dizzy Idle`（已有）、`Throw Object` 的投掷段（要重新裁剪下载） | 2 个 |
| 程序化（档 3） | 受击压扁回弹、击退、跳车抛物线、落地下沉、冲撞、缩小消失、播放速度控制 | 写在小人的移动和状态代码里 |

- 自带的 7 个动画全部用上，覆盖了大部分状态。
- **MVP（普通小偷 + 押车手）只需要 1 个新姿势**：双臂上举（举着金币跑）。其余都是自带动画加脚本。
- 试点拾荒者需要：1 个姿势（单手过肩）和 1 个档 5 动画（下蹲捡东西）。
- 分层叠加（档 2）已在试点里验证通过，做法见 §5.1：覆盖层的动画只含要覆盖的骨骼，不需要 Avatar Mask。

## 7. 表情

### 7.1 做法

- 素材包有 15 张脸，每张是一张 512×512 的透明贴图和一个材质，贴在身体网格的第 2 个材质槽上。**换表情就是换这个材质槽**，同一张脸的小人仍然共用材质。
- **表情由小人的状态代码决定，不绑在动画上**（用户 2026-11-09 定）：同一个跑步动画，追车和逃跑时表情不同。
- 组件 `MinionFace`（`Assets/Scripts/Minions/`）：
  - `SetBase(表情)`：常驻表情，跟着小人的状态走；
  - `Flash(表情, 秒)`：临时表情，到时间自动回到常驻表情（例如被打中 0.4 秒）；
  - 常驻表情如果配了闭眼版，每隔 2.2–5 秒眨一下眼（闭眼 0.11 秒）。
- 对应表 `Assets/Minions/Faces/MinionFaces.asset`（`MinionFaceSet`）：19 个表情，各有一张睁眼的脸，其中 9 个配了闭眼版。所有小人共用。

### 7.2 新脸的来源

素材包的脸里眼睛和嘴之间有一段空行，可以切成上下两半。新脸分两种：

| 方式 | 得到的脸 | 说明 |
|---|---|---|
| 重组（现有眼睛 + 现有嘴） | 10 张闭眼版（6 号的闭眼 + 各自的嘴）、EvilGrin（2 号眼 + 15 号嘴）、AngryShout（2 号眼 + 5 号嘴）、DizzyScream（13 号眼 + 7 号嘴） | 风格和粗细完全一致，脚本生成 |
| Codex 画眼睛 + 现有嘴 | KnockedOut（叉叉眼）、CoinEyes（金币眼）、Crying（泪眼） | Codex 只画眼睛（一张图三对，绿底抠图），嘴仍用现有的，所以新画的部分尽量少 |

工具在 `Tools/minion_faces/`：

```bash
# 1. 把 Codex 画的一排眼睛切开、缩放到素材包里眼睛的大小
uv run --with pillow --with numpy python Tools/minion_faces/extract_eyes.py <透明图> XEyes:250 CoinEyes:280 TearEyes:235
# 2. 组合出所有新脸，输出到 Assets/Minions/Faces/
uv run --with pillow --with numpy python Tools/minion_faces/compose_faces.py
```

然后在 Unity 里点 Tools > Minions > Build Faces，生成材质和对应表。Codex 的原图在 `~/Assets/generated/CallMeMerlin/minions/face-eyes-new.png`。

![素材包自带的 15 张脸](art-pipeline/faces-sheet.png)

![重组和新画的 17 张脸](art-pipeline/faces-composed.png)

![全部 19 个表情和闭眼版贴在拾荒者身上的效果](art-pipeline/faces-on-minion.jpg)

### 7.3 表情对应表（草案，接行为代码时用）

| 情形 | 表情 | 情形 | 表情 |
|---|---|---|---|
| 敌人追车 | Sneaky | 眩晕（Earth） | Dizzy |
| 在车上偷金币 | EvilGrin | 眩晕时被打 | DizzyScream |
| 看到金币、偷到手 | Greedy | 减速（Water） | Strained |
| 得手后逃跑 | Gleeful | 着火（Fire）、被击飞 | Scared |
| 被法术打中（0.4 秒） | Hit | 被打倒 | KnockedOut |
| 友军待命、司机 | Calm | 招安成功的瞬间 | Wink |
| 友军干活 | Angry / AngryShout | 友军罢工 / 欠薪 | Sad / Crying |
| 到终点、庆祝 | Happy | 稀有肥羊挑衅 | Cool |

各类小人可以有自己的默认脸：拾荒者是 Surprised，大块头追车时用 Angry。

### 7.4 预览

打开 `Assets/Scenes/MinionPreview.unity`，点 Play。屏幕左边有按钮：切换动画（同时切到对应的表情）、开关背麻袋、"被打中"、以及全部 19 个表情。

## 8. 执行顺序

1. 阶段 0：动画重定向验证。
2. 列出全部小人的动画清单，每个动作标上档位（已列在 §6，待用户确认）。
3. 拾荒者走完阶段 1–4。
4. 试点通过后，按设计文档 §6.2 的开发顺序做其他小人：普通小偷 → 押车手 → 大块头、飞毛腿 → 炸药手。

## 9. 待定

- 拾荒者的帽子和身体颜色：暂定马桶搋子帽加棕色身体，等用户确认。
- Mixamo 动作的授权：Mixamo 的动作可以免费用在游戏里（包括商用），但不能把原始动作文件单独再分发，所以 `raw/` 目录不进 git。上架前再核对一次当时的条款。
