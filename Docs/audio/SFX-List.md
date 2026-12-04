# Hands Off My Gold! 音效列表

> 整理：2026-11-24。依据：`Assets/Scripts` 下现在的代码（场景 `WallBreak_MR.unity`），不是设计文档里已经作废的部分。
> 代码位置一栏是"在哪一行加播放调用"，由代码清点得到，接线时要再核对一次行号。

## 0. 现状和前提

- **游戏现在完全没有声音。** 项目里没有自己的音频文件（仅有的 24 个是 Photon 等第三方示例）。
- 唯一已经接好的播放代码是破墙：`BreachDirector.poundClip / breachClip`（`BreachDirector.cs:95, 341-352`），两个槽在场景里都是空的。
- `WallBreak_MR.unity` 的文本里找不到 AudioListener，也找不到任何 AudioSource。相机是不是从预制体里带了 AudioListener **还没确认**，接线前要先查。
- 没有统一的播放器。需要先写一个（见 §19），否则下面的表接不进去。
- 旧的法术音效代码（`MagicManager` 的 fire/wind/water/earth 四个槽）是多人版遗留，场景里没有引用，不用管。

**表里各栏的意思**

| 栏 | 含义 |
|---|---|
| 变体 | 要做几个不同的版本，播放时随机选，避免重复感 |
| 循环 | "是"表示首尾要能无缝衔接 |
| 空间 | 3D = 从物体的位置发出；2D = 贴在耳边（界面、提示） |
| 级别 | P0 = 没有它核心玩法就像静音；P1 = 明显加分；P2 = 有时间再做 |

**来源一栏**（2026-11-24 拆分，条数 / 文件数）

| 来源 | 条数 | 文件 | 说明 |
|---|---|---|---|
| AI | 148 | 270 | 用 ElevenLabs 生成（技能 `elevenlabs-sfx`）。包括全部人声（用户 2026-11-24 定：人声纯 AI 生成）、金币、环境声 |
| 包·界面 | 26 | 26 | Kenney 的 Interface Sounds（100 个）和 UI Audio（52 个）。0.1 秒左右的点击、刻度、提示，成套的包更干净、互相也更统一 |
| 包·乐句 | 13 | 13 | Kenney 的 Music Jingles（86 个，分钢片琴、拨弦、萨克斯、8-bit、打击五种）。有旋律的短句，音效模型做旋律不稳 |

- 包已下载到 `~/Assets/CallMeMerlin/Audio/packs/`（项目外），全部是 CC0，每个包里有 `License.txt`。挑出来用的文件再拷进工程。
- 金币原计划用包，但下载的 RPG Audio 里只有 2 个金币录音，不够，改成 AI 生成。同一条的几个变体用同一句提示词生成；不同条之间音色不统一的话，退路是只生成一组金币声、其余在代码里变调。
- 环境声原计划用 Freesound 的录音，改成 AI 生成循环（接口支持无缝循环）。
- 人声每次生成嗓音都不一样，提示词里对嗓音的描述要逐字相同，并且准备好重做。

**整体风格**：低多边形玩具感。木头、铁皮、金币、卡通拟声。小人的人声是高音调的含糊嘟囔，不说真实的话，不吓人。这是 MR 游戏，声音出现在玩家真实的房间里，所以素材要**干**（不带混响、不带空间感），短促，低频不要重。

**文件规格**：WAV，48 kHz，16 bit。3D 音效用单声道；2D 的环境声和提示音可以立体声。文件名用表里的名字加变体序号，例如 `coin_into_wagon_03.wav`。

---

## 1. 环境声

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| AMB-01 | amb_desert_town | 第一次有墙洞之后，一直到本局结束 | 很轻的沙漠风、远处小镇的零星动静。音量低，只是让墙洞外面"有地方" | 30 s | 1 | 是 | 2D | P1 | `ArenaPortal.cs:169` | AI |
| AMB-02 | amb_night_market | 走进商店到走出商店 | 夜晚：虫鸣、轻风、偶尔的木风铃。没有人群（夜市里只有商人） | 40 s | 1 | 是 | 2D | P0 | `NightMarket.cs:123`（进）、`:145`（出） | AI |
| AMB-03 | amb_torch | 传送门两边的火把 | 小火苗燃烧 | 6 s | 1 | 是 | 3D | P1 | `ShopPortal.cs:344` | AI |
| AMB-04 | amb_portal_hum | 传送门立着的时候，从门口发出 | 低的魔法嗡鸣，带一点闷着的夜市声 | 8 s | 1 | 是 | 3D | P2 | `ShopPortal.cs:129` | AI |

## 2. 火车和铁轨

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| TRN-01 | train_run_loop | 火车在走 | 小蒸汽机车的"哧—哧—"。音高和音量跟车速走 | 4 s | 1 | 是 | 3D | P0 | `TrackRunner.cs:137`（读 `Velocity`） | AI |
| TRN-02 | train_wheel_clack | 车轮每转一圈 | 铁轮压过枕木的"咔嗒"，轻 | 0.1 s | 3 | 否 | 3D | P1 | `WheelSpin.cs:77` | AI |
| TRN-03 | train_depart | 发车（开局、每个车站停完） | 短汽笛两声，加一口蒸汽 | 1.2 s | 1 | 否 | 3D | P0 | `TrackRunner.cs:173`、`RoomTrackSpawner.cs:64`、`TrackRebuilder.cs:188` | AI |
| TRN-04 | train_brake | 进站停车 | 金属刹车的吱声，接泄气 | 1.0 s | 1 | 否 | 3D | P0 | `TrackRunner.cs:202` | AI |
| TRN-05 | train_arrive_finish | 到终点 | 一声长汽笛加铃 | 1.5 s | 1 | 否 | 3D | P0 | `TrackStations.cs:273` | AI |
| TRN-06 | wagon_rattle | 矿车被晃（大块头落上去、炸药在车里炸、锤子砸到车） | 木箱和铁皮哐啷一下 | 0.5 s | 2 | 否 | 3D | P1 | `WagonShake.cs:16` | AI |
| TRN-07 | track_piece_pop | 铁轨一节一节长出来（每关开局，2.4 秒内几十节） | 木块"哒"，越往后音越高。每秒最多播 12 次，不能每节都播 | 0.1 s | 4 | 否 | 3D | P0 | `RoomTrackGenerator.cs:424` | AI |
| TRN-08 | track_piece_remove | 关卡结束拆铁轨 | 同上但往下走，带一点抛起来的"咻" | 0.15 s | 4 | 否 | 3D | P1 | 同上（`Motion.Dismantle`） | AI |
| TRN-09 | track_complete | 铁轨铺完，火车可以走了 | 短的上行三音 | 0.6 s | 1 | 否 | 3D | P1 | `RoomTrackGenerator.cs:460` | 包·乐句 |
| TRN-10 | station_pop_in | 装金币站、终点门架弹出来 | 木结构"嘭"加弹簧 | 0.4 s | 1 | 否 | 3D | P1 | `PopIn.cs:25` | AI |
| TRN-11 | station_shrink | 车站缩小消失 | "啾"的一下 | 0.35 s | 1 | 否 | 3D | P2 | `ShrinkAway.cs:10` | AI |
| TRN-12 | driver_cheer | 司机高兴（站点倒完金币、到终点、打倒车上的小偷） | 小人嗓音的欢呼 | 0.6 s | 3 | 否 | 3D | P2 | `TrainDriver.cs:77, 85, 180` | AI |
| TRN-13 | driver_gasp | 小偷跳上车，司机吓一跳 | 短促的"啊！" | 0.3 s | 2 | 否 | 3D | P2 | `TrainDriver.cs:161` | AI |
| TRN-14 | driver_sad | 金币被偷，司机难过 | "呜…" | 0.6 s | 2 | 否 | 3D | P2 | `TrainDriver.cs:173` | AI |

火车没有冒烟、没有汽笛的动画，TRN-03 到 TRN-05 是纯声音。

## 3. 装金币站和金币

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| COIN-01 | bucket_tip | 翻斗翻过去 | 木头吱呀，拉杆"咔" | 0.7 s | 1 | 否 | 3D | P0 | `CoinStation.cs:127` | AI |
| COIN-02 | coin_pour | 20 枚金币倒下来 | 一串金币倾泻 | 1.6 s | 1 | 否 | 3D | P0 | `CoinStation.cs:137` | AI |
| COIN-03 | bucket_return | 翻斗翻回来 | 吱呀回位，"咚"一声到位 | 0.9 s | 1 | 否 | 3D | P1 | `CoinStation.cs:158` | AI |
| COIN-04 | coin_into_wagon | 一枚金币进了车里的金币堆（站点倒的、玩家扔回的、收集者抛回的、磁铁放下的） | 清脆的"叮"。连续进的时候音高逐枚升高。这是全游戏最重要的正反馈 | 0.2 s | 6 | 否 | 3D | P0 | `WagonCoins.cs:64` | AI |
| COIN-05 | coin_hit_floor | 金币落在地上弹跳 | 金币落硬地的叮当 | 0.2 s | 5 | 否 | 3D | P0 | **没有现成位置**，要给 `Coin.cs` 加碰撞回调 | AI |
| COIN-06 | coin_hit_rim | 金币砸到车沿 | 金币磕铁皮 | 0.15 s | 3 | 否 | 3D | P1 | 同上 | AI |
| COIN-07 | coin_hover | 手靠近一枚能拿的金币 | 极轻的一点闪亮 | 0.1 s | 1 | 否 | 3D | P2 | `CoinGrabber.cs:205` | 包·界面 |
| COIN-08 | coin_pickup | 手捏起金币 | 金币被拿起的"叮" | 0.15 s | 3 | 否 | 3D | P0 | `CoinGrabber.cs:269` | AI |
| COIN-09 | coin_throw | 松手扔出金币 | 很轻的"咻"，音量随手速 | 0.2 s | 2 | 否 | 3D | P1 | `CoinGrabber.cs:288` | AI |
| COIN-10 | coin_spill | 一把金币从车里撒出来（大块头落车、爆炸、麻袋被打破） | 一小把金币飞散 | 0.6 s | 2 | 否 | 3D | P0 | `WagonCoins.cs:220, 244`、`Scavenger.cs:288` | AI |
| COIN-11 | coin_vanish | 地上的金币超时消失 | 轻的"噗" | 0.15 s | 1 | 否 | 3D | P2 | `Coin.cs:290` | AI |
| COIN-12 | coin_stolen | 小人带着金币逃出墙洞 | 下行的两个音，表示"丢钱了" | 0.5 s | 1 | 否 | 2D | P0 | `MinionDirector.cs:1446` | 包·乐句 |
| COIN-13 | wagon_empty | 车里的金币被偷到 0 | 更重的一声警示 | 0.8 s | 1 | 否 | 2D | P1 | `MinionDirector.cs:617` | 包·乐句 |

## 4. 墙

每关 8 个洞，每个洞撞三下、间隔 1.3 秒；车站 2 那一波同时有 3 个洞在撞。

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| WALL-01 | wall_pound | 墙外撞第一、二下 | 隔着墙的沉闷重击，带掉灰和小碎屑 | 0.6 s | 3 | 否 | 3D | P0 | `BreachDirector.cs:288`（`poundClip` 槽已有） | AI |
| WALL-02 | wall_breach | 第三下，墙破开 | 砖石崩裂，碎块往屋里飞 | 1.2 s | 2 | 否 | 3D | P0 | `BreachDirector.cs:297`（`breachClip` 槽已有） | AI |
| WALL-03 | ceiling_breach | 天花板被撞开 | 同上，从头顶来，碎块往下掉 | 1.2 s | 1 | 否 | 3D | P1 | 同上（`h.ceiling`） | AI |
| WALL-04 | wall_crack | 玩家的法术、锤子、激光打在墙上 | 墙面开裂的"咔啦" | 0.3 s | 4 | 否 | 3D | P0 | `BreakableWall.cs:847` | AI |
| WALL-05 | wall_chunk_break | 墙块脱落（一次打击只播一声，不按块播） | 石块崩下来 | 0.5 s | 3 | 否 | 3D | P0 | `BreakableWall.cs:866, 658` | AI |
| WALL-06 | rubble_land | 墙块落地 | 碎石落地 | 0.3 s | 4 | 否 | 3D | P1 | **没有现成位置**，要给 `FragmentCleanup` 加碰撞回调 | AI |
| WALL-07 | town_reveal | 本局第一个洞打开，露出墙外的小镇 | 短的提示音，之后 AMB-01 淡入 | 1.0 s | 1 | 否 | 2D | P1 | `ArenaPortal.cs:169` | 包·乐句 |

## 5. 小人：通用

同屏最多 25 个敌人。受击、倒地这几个声音要限制同时播放的数量。

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| MIN-01 | minion_leap | 小人起跳（跳进墙洞、跳上车、跳下车、上下桌子） | 短的卡通"咻" | 0.3 s | 3 | 否 | 3D | P1 | `Minion.cs:1019, 538`、`Thief.cs:139, 160` | AI |
| MIN-02 | minion_land | 小人轻落地 | 软的"啪嗒" | 0.15 s | 3 | 否 | 3D | P1 | `Minion.cs:1101, 520` | AI |
| MIN-03 | minion_hit | 小人被打中但没倒 | 软的"啵"加一声短叫 | 0.25 s | 5 | 否 | 3D | P0 | `Minion.cs:1201` | AI |
| MIN-04 | minion_death | 小人被打倒 | 卡通的"嗷—"，接倒地 | 0.6 s | 4 | 否 | 3D | P0 | `Minion.cs:1190` | AI |
| MIN-05 | minion_poof | 倒地后缩小消失 | "啵" | 0.2 s | 2 | 否 | 3D | P1 | `Minion.cs:722` | AI |
| MIN-06 | minion_knockdown | 被吹倒、被撞倒、在地上滑出去 | 滑倒的"哧"加闷响 | 0.4 s | 2 | 否 | 3D | P1 | `Minion.cs:1213` | AI |
| MIN-07 | minion_dizzy | 晕眩期间 | 转圈的小星星声 | 1.5 s | 1 | 是 | 3D | P2 | `Minion.cs:226` | AI |
| MIN-08 | minion_patter | 房间里有小人在跑 | 一群小脚快步跑。只用一个声源，音量随在跑的小人数量变 | 3 s | 1 | 是 | 3D | P1 | **没有现成位置**（没有脚步事件），要在 `MinionDirector` 里统计 | AI |
| MIN-09 | minion_land_hard | 被扔出去重重摔在地上 | 更重的"咚"加一声哎哟 | 0.4 s | 2 | 否 | 3D | P0 | `Minion.cs:1554` | AI |
| MIN-10 | minion_bounce | 被扔出去撞到墙、火车、别的小人 | 弹一下的"嘣" | 0.2 s | 2 | 否 | 3D | P1 | `Minion.cs:1494, 1467` | AI |
| MIN-11 | minion_train_bump | 被火车撞开 | 轻的"嘟"一下 | 0.2 s | 1 | 否 | 3D | P2 | `Minion.cs:1241` | AI |
| MIN-12 | enemies_vanish | 火车到终点，所有敌人一起冒烟消失 | 一大团烟的"噗—"，只播一次 | 0.8 s | 1 | 否 | 2D | P0 | `MinionDirector.cs:322` | AI |
| MIN-13 | minion_burn | 被火系法师点着，每 0.5 秒一下 | 小的"嗞" | 0.2 s | 2 | 否 | 3D | P2 | `Minion.cs:261` | AI |

## 6. 小人：人声

代码里没有人声系统。小人每次换表情都会走 `MinionFace.SetBase / Flash`（`MinionFace.cs:50, 61`），可以在那里按表情统一触发。

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| VOX-01 | vox_sneaky | 小偷开始冲向矿车 | 压低的坏笑 | 0.5 s | 4 | 否 | 3D | P1 | `Thief.cs:132` | AI |
| VOX-02 | vox_gloat | 小偷拿到金币、举过头顶 | 得意的"嘿嘿！" | 0.5 s | 4 | 否 | 3D | P0 | `Thief.cs:313` | AI |
| VOX-03 | vox_yelp | 被手抓住、被扔出去 | 受惊的尖叫 | 0.4 s | 4 | 否 | 3D | P0 | `Minion.cs:1259, 1429` | AI |
| VOX-04 | vox_struggle | 被抓在手里的整个期间 | 挣扎的哼唧 | 2 s | 1 | 是 | 3D | P1 | `Minion.cs:1281` | AI |
| VOX-05 | vox_sad | 空手离开 | 泄气的"唉" | 0.5 s | 2 | 否 | 3D | P2 | `Thief.cs:178`、`Scavenger.cs:111` | AI |
| VOX-06 | vox_cheer | 过关时雇佣兵庆祝 | 一小群欢呼 | 1.0 s | 3 | 否 | 3D | P1 | `Minion.cs:627` | AI |
| VOX-07 | vox_brute_grunt | 大块头受击、起跳 | 低沉的闷哼（和普通小人区分开） | 0.4 s | 3 | 否 | 3D | P1 | `Thief.cs:139` + `Minion.cs:1201`（按类型换） | AI |

## 7. 各类敌人

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| THF-01 | thief_take_coin | 小偷在车上拿起金币 | 金币被抓走的一声，比 COIN-08 更"贼" | 0.2 s | 2 | 否 | 3D | P0 | `Thief.cs:313` | AI |
| BRT-01 | brute_slam | 大块头落在车上 | 很重的"咚"（同时播 TRN-06 和 COIN-10） | 0.5 s | 1 | 否 | 3D | P0 | `Thief.cs:156` | AI |
| SPR-01 | sprint_loop | 飞毛腿（还穿着鞋）和冲锋手在冲刺 | 很快的小碎步加风声 | 1.5 s | 1 | 是 | 3D | P1 | `SprintFx.cs:93` | AI |
| SPR-02 | shoes_off | 飞毛腿第一次被打，鞋飞掉 | 两声"啵、啵" | 0.3 s | 1 | 否 | 3D | P1 | `Thief.cs:451` | AI |
| BMB-01 | fuse_loop | 炸药点着之后，直到爆炸 | 引信"嘶嘶"。音高随剩余时间升高，越接近爆炸越急 | 1.5 s | 1 | 是 | 3D | P0 | `Bomb.cs:131`（音高读 `Fuse`，`:268`） | AI |
| BMB-02 | bomb_warning | 炸药手站定点火，地上出现红色抛物线的那 1 秒 | 上升的警示音 | 1.0 s | 1 | 否 | 3D | P0 | `Bomber.cs:130` | AI |
| BMB-03 | bomb_throw | 炸药出手 | 投掷的"呼" | 0.3 s | 1 | 否 | 3D | P1 | `Bomber.cs:224` | AI |
| BMB-04 | bomb_land | 炸药落进车里的金币堆 | "咚"加金币被压动 | 0.3 s | 1 | 否 | 3D | P0 | `Bomb.cs:298` | AI |
| BMB-05 | explosion | 爆炸（车里、半空、地上、手里） | 卡通的"嘭！"，不要真实爆炸那种吓人的低频 | 1.0 s | 3 | 否 | 3D | P0 | `BombFx.cs:23` | AI |
| BMB-06 | bomb_knocked | 炸药被手拍飞、被法术崩出车 | 金属罐被弹开的"当" | 0.2 s | 1 | 否 | 3D | P2 | `Bomb.cs:220, 237` | AI |
| SCV-01 | sack_coin_in | 拾荒者、收集者把金币装进麻袋 | 闷在布袋里的"叮" | 0.2 s | 2 | 否 | 3D | P1 | `Scavenger.cs:148`、`Collector.cs:187` | AI |
| GSE-01 | goose_honk | 鹅从天花板的洞飞进来；巡航时偶尔 | 傻乎乎的"嘎！" | 0.5 s | 4 | 否 | 3D | P0 | **没有现成位置**；进房间是 `Goose.cs:128`，巡航的随机叫要新加 | AI |
| GSE-02 | goose_flap | 鹅在飞 | 扑翅声。播放速度按状态变（带人 1.5 倍、被抓 2.2 倍） | 1 s | 1 | 是 | 3D | P1 | `Goose.cs:328` | AI |
| GSE-03 | goose_hit | 鹅被打下来 | 惨叫的"嘎—"加一团羽毛 | 0.6 s | 2 | 否 | 3D | P0 | `Goose.cs:368` | AI |
| GSE-04 | goose_ground | 鹅落地 | 软的落地声加羽毛"噗" | 0.4 s | 1 | 否 | 3D | P1 | `Goose.cs:395` | AI |
| GSE-05 | goose_panic | 鹅被抓在手里 | 连续的急叫 | 1.5 s | 1 | 是 | 3D | P2 | `Goose.cs:195` | AI |

## 8. 雇佣兵

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| ALY-01 | ally_spawn | 买下的雇佣兵出现在柜台上 | 一声亮的"噔！" | 0.5 s | 1 | 否 | 3D | P1 | `MinionDirector.cs:195` | AI |
| ALY-02 | mage_cast | 法师出手（每个法师每 2.5 秒一次） | 小的魔法"咻" | 0.3 s | 2 | 否 | 3D | P1 | `Mage.cs:232` | AI |
| ALY-03 | mage_hit_fire | 火系弹命中 | 小火苗"噗" | 0.3 s | 1 | 否 | 3D | P1 | `MageBolt.cs:66` | AI |
| ALY-04 | mage_hit_wind | 风系弹命中 | 一小阵风 | 0.3 s | 1 | 否 | 3D | P1 | 同上 | AI |
| ALY-05 | mage_hit_water | 水系弹命中 | 水花"哗" | 0.3 s | 1 | 否 | 3D | P1 | 同上 | AI |
| ALY-06 | mage_hit_earth | 土系弹命中 | 小石头"嗒" | 0.3 s | 1 | 否 | 3D | P1 | 同上 | AI |
| ALY-07 | charger_charge | 冲锋手发现目标、低头开冲 | 短吼（之后接 SPR-01） | 0.4 s | 2 | 否 | 3D | P1 | `Charger.cs:162` | AI |
| ALY-08 | charger_headbutt | 头槌撞上 | 头盔撞击的"咚" | 0.3 s | 2 | 否 | 3D | P1 | `Charger.cs:205` | AI |
| ALY-09 | collector_toss | 收集者把金币抛回车里 | 轻的抛掷声（落进车里用 COIN-04） | 0.2 s | 1 | 否 | 3D | P2 | `Collector.cs:235` | AI |

## 9. 玩家徒手和道具的通用声

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| HND-01 | hand_grab | 抓住小人、鹅、炸药 | 软的"啾" | 0.15 s | 2 | 否 | 3D | P0 | `MinionGrabber.cs:246` | AI |
| HND-02 | hand_throw | 把抓着的东西扔出去 | "呼"，音量随手速 | 0.3 s | 3 | 否 | 3D | P0 | `MinionGrabber.cs:157` | AI |
| HND-03 | hand_punch | 快速挥手打中小人、鹅 | 卡通的"梆" | 0.2 s | 3 | 否 | 3D | P0 | `MinionGrabber.cs:212` | AI |
| HND-04 | wand_bonk | 用法杖的杆敲到小人 | 木棍敲头 | 0.2 s | 2 | 否 | 3D | P1 | 同上（`armed` 为真时） | AI |
| TOOL-01 | tool_grab | 握住任何一件道具（法杖、锤、弓、墨镜、修复枪、磁铁） | 握住把手的一声 | 0.15 s | 2 | 否 | 3D | P0 | `Wand.cs:329`、`StoneHammer.cs:275`、`ThunderBow.cs:334`、`LaserVisor.cs:305`、`RepairGun.cs:285`、`CoinMagnet.cs:244` | AI |
| TOOL-02 | tool_release | 松手，道具留在原地悬浮 | 轻的"呜"一下 | 0.2 s | 1 | 否 | 3D | P1 | `Wand.cs:298`、`StoneHammer.cs:253`、`ThunderBow.cs:315`、`LaserVisor.cs:341`、`RepairGun.cs:259`、`CoinMagnet.cs:219` | AI |
| TOOL-03 | tool_appear | 买完后道具出现在面前；开局法杖出现 | 闪亮的出现声 | 0.5 s | 1 | 否 | 3D | P1 | `ShopItem.cs:449`、`Wand.cs:286` | AI |

## 10. 法杖

火杖开局就有，风杖在商店买。两只手可以各拿一根，所以下面的声音可能同时有两份。

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| WND-01 | fire_charge_loop | 按住扳机蓄力（火杖 1.2 秒蓄满） | 火焰聚集的呼呼声，音高随蓄力升高；蓄满后保持最高 | 1.5 s | 1 | 是 | 3D | P0 | `Wand.cs:382-391` | AI |
| WND-02 | charge_full | 蓄满的那一下（法阵放大到 2 倍） | 明亮的"锵" | 0.3 s | 1 | 否 | 3D | P0 | `Wand.cs:386` | AI |
| WND-03 | fire_shoot | 没蓄满松开，发一枚火球 | 火球"嘭—咻" | 0.3 s | 3 | 否 | 3D | P0 | `Wand.cs:852` | AI |
| WND-04 | fire_impact | 火球打中小人、墙、地面，或者飞到头炸开 | 小的火焰爆开 | 0.4 s | 3 | 否 | 3D | P0 | `SpellTrigger.cs:118, 174` | AI |
| WND-05 | fire_beam_start | 蓄满后松开，光束喷出 | 喷射的起音 | 0.4 s | 1 | 否 | 3D | P0 | `Wand.cs:533` | AI |
| WND-06 | fire_beam_loop | 光束持续的 1.5 秒 | 持续的火焰喷射 | 1.5 s | 1 | 是 | 3D | P0 | `Wand.cs:362` | AI |
| WND-07 | fire_beam_end | 光束结束 | 收尾的"呼…" | 0.4 s | 1 | 否 | 3D | P1 | `Wand.cs:612` | AI |
| WND-08 | beam_sizzle | 光束烧到东西，每 0.2 秒一次 | "嗞" | 0.2 s | 2 | 否 | 3D | P1 | `Wand.cs:598` | AI |
| WND-09 | fire_fly_loop | 火球在飞（最多 1.3 秒） | 很轻的燃烧尾音 | 1 s | 1 | 是 | 3D | P2 | `ProjectileVfx.cs:46` | AI |
| WND-10 | charge_cancel | 蓄力途中松开握键，取消 | 泄掉的"噗" | 0.2 s | 1 | 否 | 3D | P2 | `Wand.cs:405` | AI |
| WND-11 | wind_charge_loop | 风杖蓄力（0.8 秒蓄满） | 风越转越快 | 1 s | 1 | 是 | 3D | P1 | `Wand.cs:382-391` | AI |
| WND-12 | wind_shoot | 风杖点射 | 一小股风"嗖" | 0.25 s | 3 | 否 | 3D | P1 | `Wand.cs:852` | AI |
| WND-13 | wind_impact | 风弹命中 | 一下气流拍击 | 0.3 s | 2 | 否 | 3D | P1 | `SpellTrigger.cs:118, 174` | AI |
| WND-14 | wind_blast | 风杖蓄满松开，扇形阵风（3.3 米） | 一大阵风"呼——" | 1.2 s | 1 | 否 | 3D | P1 | `Wand.cs:629` | AI |
| WND-15 | wind_fan_loop | 风杖顶上的扇叶在转 | 小风扇，音高随转速 | 1 s | 1 | 是 | 3D | P2 | `Wand.cs:409` | AI |

## 11. 石之锤

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| HMR-01 | hammer_swing | 锤头速度超过 1.3 m/s | 沉重的"呜—"，音量随速度 | 0.5 s | 3 | 否 | 3D | P1 | `StoneHammer.cs:311` | AI |
| HMR-02 | hammer_hit | 锤头打中小人 | 石头砸中软东西的"嘭" | 0.3 s | 3 | 否 | 3D | P0 | `StoneHammer.cs:399` | AI |
| HMR-03 | hammer_slam | 锤头砸在地面、家具、墙上 | 石头砸硬面的重击，力度越大越响 | 0.5 s | 3 | 否 | 3D | P0 | `StoneHammer.cs:472` | AI |
| HMR-04 | hammer_shockwave | 砸地后冲击波圈扩散的 0.5 秒 | 低的扩散"嗡" | 0.5 s | 1 | 否 | 3D | P1 | `StoneHammer.cs:490` | AI |
| HMR-05 | stone_blast | 砸得够重（3.2 m/s 以上），石刺破地而出 | 石头破土加碎石滚落 | 1.2 s | 2 | 否 | 3D | P0 | `StoneHammer.cs:483` | AI |
| HMR-06 | hammer_ready | 0.7 秒冷却结束，锤头重新发光 | 很轻的一声亮音 | 0.2 s | 1 | 否 | 3D | P2 | `StoneHammer.cs:303` | AI |

## 12. 雷电弓

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| BOW-01 | bow_string_grab | 另一只手抓住弓弦 | 弦被捏住的"铮" | 0.15 s | 1 | 否 | 3D | P1 | `ThunderBow.cs:362` | AI |
| BOW-02 | bow_draw_click | 拉弦过程中的 10 个刻度 | 棘轮"咔"，音高随拉开的程度升高 | 0.05 s | 1 | 否 | 3D | P0 | `ThunderBow.cs:401` | AI |
| BOW-03 | bow_charge_loop | 拉着弦，雷电箭在凝聚 | 电流噼啪，音高随拉开程度 | 1.5 s | 1 | 是 | 3D | P0 | `ThunderBow.cs:394` | AI |
| BOW-04 | bow_arrow_ready | 箭凝聚完成（0.4 秒后） | 清亮的"叮" | 0.2 s | 1 | 否 | 3D | P1 | `ThunderBow.cs:399` | AI |
| BOW-05 | bow_release | 放箭 | 弓弦"嘣"加一声雷的脆响 | 0.6 s | 3 | 否 | 3D | P0 | `ThunderBow.cs:453` | AI |
| BOW-06 | bow_fizzle | 拉得太少就松手，箭散掉 | 小火花"啪" | 0.2 s | 1 | 否 | 3D | P1 | `ThunderBow.cs:458` | AI |
| BOW-07 | arrow_hit | 箭命中小人或表面 | 电击"滋啪" | 0.3 s | 3 | 否 | 3D | P0 | `ThunderBow.cs:617, 562` | AI |
| BOW-08 | chain_zap | 闪电跳到下一个小人（最多 3 次，播放时每跳错开约 60 毫秒） | 短促的电弧 | 0.2 s | 3 | 否 | 3D | P0 | `ThunderBow.cs:657` | AI |
| BOW-09 | thunder_orb | 落点炸开雷电球（0.45 秒） | 一声小雷 | 0.6 s | 2 | 否 | 3D | P0 | `ThunderBow.cs:674` | AI |
| BOW-10 | arrow_fly_loop | 箭在飞 | 带电的"嘶" | 1 s | 1 | 是 | 3D | P2 | `ThunderBow.cs:574` | AI |

## 13. 激光墨镜

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| VSR-01 | visor_on | 在脸前松手戴上，画面变红 | 设备启动的"嗡—嘀" | 0.5 s | 1 | 否 | 2D | P0 | `LaserVisor.cs:331` | AI |
| VSR-02 | visor_off | 摘下 | 关机的下行音 | 0.4 s | 1 | 否 | 2D | P1 | `LaserVisor.cs:361` | AI |
| VSR-03 | visor_near_face | 拿着墨镜靠近脸，可以松手了 | 很轻的"嘀" | 0.1 s | 1 | 否 | 2D | P2 | `LaserVisor.cs:322` | 包·界面 |
| VSR-04 | laser_start | 按下 A / X 开始发射 | 激光起音 | 0.3 s | 1 | 否 | 2D | P0 | `LaserVisor.cs:393` | AI |
| VSR-05 | laser_loop | 激光持续发射（连续 4 秒会过热） | 持续的激光嗡鸣，音高随热量升高，让玩家听得出快过热了 | 2 s | 1 | 是 | 2D | P0 | `LaserVisor.cs:406`（读 `Heat`） | AI |
| VSR-06 | laser_stop | 松开按键 | 短的收尾 | 0.2 s | 1 | 否 | 2D | P1 | `LaserVisor.cs:438` | AI |
| VSR-07 | laser_burn_loop | 激光照到的那个点 | 灼烧的"嗞——" | 1 s | 1 | 是 | 3D | P1 | `LaserVisor.cs:545, 549` | AI |
| VSR-08 | laser_overheat | 过热，强制停火 | 报警"哔哔"加蒸汽喷出 | 0.8 s | 1 | 否 | 2D | P0 | `LaserVisor.cs:397` | AI |
| VSR-09 | laser_ready | 冷却到可以再发射（约 2 秒后） | "嘀"一声就绪 | 0.2 s | 1 | 否 | 2D | P1 | `LaserVisor.cs:391` | AI |
| VSR-10 | laser_lock | 准星吸到一个小人身上 | 极轻的锁定音 | 0.1 s | 1 | 否 | 2D | P2 | `LaserVisor.cs:512` | 包·界面 |

## 14. 墙壁修复枪

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| RPG-01 | repair_beam_on | 按下扳机，扫描光锥喷出 | 短的展开声 | 0.2 s | 1 | 否 | 3D | P1 | `RepairGun.cs:303` | AI |
| RPG-02 | repair_scan_loop | 光锥开着但没照到洞 | 低的待机嗡鸣 | 2 s | 1 | 是 | 3D | P1 | `RepairGun.cs:311` | AI |
| RPG-03 | repair_work_loop | 正在补墙 | 更亮、更忙的工作声 | 2 s | 1 | 是 | 3D | P0 | `RepairGun.cs:402` | AI |
| RPG-04 | brick_fly | 一块墙块飞回去（每秒 12 块） | 小的"咻" | 0.3 s | 3 | 否 | 3D | P1 | `BreakableWall.cs:742` | AI |
| RPG-05 | brick_seat | 墙块归位 | 砖块"咔"地卡进去 | 0.15 s | 4 | 否 | 3D | P0 | `BreakableWall.cs:801` | AI |
| RPG-06 | repair_done | 画面里的洞补完了 | 完成的两音 | 0.4 s | 1 | 否 | 3D | P1 | `RepairGun.cs:397` | 包·乐句 |
| RPG-07 | repair_blocked | 洞口旁边有敌人，补不了 | 短的"嘟" | 0.2 s | 1 | 否 | 3D | P2 | `RepairGun.cs:413` | 包·界面 |
| RPG-08 | repair_low_energy | 能量低于 15% | 间歇的提示"嘀" | 0.2 s | 1 | 否 | 3D | P1 | `RepairGun.cs:320` | 包·界面 |
| RPG-09 | repair_depleted | 能量用完，枪变成一团烟消失 | 断电的下行音加"噗" | 0.6 s | 1 | 否 | 3D | P0 | `RepairGun.cs:446` | AI |

## 15. 金币磁铁

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| MAG-01 | magnet_on | 按下扳机，球在 0.4 秒内展开 | 上行的磁力"嗡↑" | 0.4 s | 1 | 否 | 3D | P0 | `CoinMagnet.cs:376` | AI |
| MAG-02 | magnet_loop | 按着扳机 | 持续的磁力嗡鸣 | 2 s | 1 | 是 | 3D | P0 | `CoinMagnet.cs:268` | AI |
| MAG-03 | magnet_coin_snap | 一枚金币吸到磁极上 | 金币贴上金属的"叮"，吸得越多音越高 | 0.15 s | 4 | 否 | 3D | P0 | `CoinMagnet.cs:352` | AI |
| MAG-04 | magnet_full | 吸满 30 枚，球变红 | 低的"咚"，表示满了 | 0.3 s | 1 | 否 | 3D | P1 | `CoinMagnet.cs:310` | AI |
| MAG-05 | magnet_off | 松开扳机，球收回 | 下行的"嗡↓" | 0.2 s | 1 | 否 | 3D | P1 | `CoinMagnet.cs:261` | AI |
| MAG-06 | magnet_drop | 吸着的金币一起掉下去 | 一把金币松开的哗啦（落地、落车用 COIN-04/05） | 0.4 s | 2 | 否 | 3D | P0 | `CoinMagnet.cs:261-266` | AI |

## 16. 商店

进出商店现在是一帧之内硬切，没有过渡动画；SHP-02、SHP-03 要同时负责把环境声从白天换到夜晚。

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| SHP-01 | portal_rise | 传送门从地里长出来（0.7 秒） | 石头升起加魔法的亮音 | 0.8 s | 1 | 否 | 3D | P0 | `ShopPortal.cs:107` | AI |
| SHP-02 | portal_enter | 穿过门进入夜市 | 穿越的"呼—"，尾音落进夜晚 | 0.8 s | 1 | 否 | 2D | P0 | `ShopPortal.cs:232` | AI |
| SHP-03 | portal_exit | 走出夜市，门消失，下一关开始 | 反向的"呼—" | 0.8 s | 1 | 否 | 2D | P0 | `ShopPortal.cs:264` | AI |
| SHP-04 | portal_close | 30 秒没进门，门自己消失 | 门沉下去的声音 | 0.5 s | 1 | 否 | 3D | P2 | `ShopPortal.cs:248` | AI |
| SHP-05 | item_hover | 手伸进商品的球里 | 轻的一声亮音 | 0.1 s | 1 | 否 | 3D | P1 | `ShopItem.cs:368` | AI |
| SHP-06 | chain_tighten | 按住握键购买的 0.6 秒，锁链收紧、抖动 | 锁链越绷越紧，音高上升 | 0.6 s | 1 | 否 | 3D | P0 | `ShopItem.cs:372`（读 `Progress`） | AI |
| SHP-07 | chain_slack | 没按满就松手 | 锁链松回去 | 0.25 s | 1 | 否 | 3D | P2 | `ShopItem.cs:383` | AI |
| SHP-08 | purchase_ok | 购买成功：锁链崩断、球炸开消失 | 锁链断裂，泡泡"啵"，接一声收银的"叮！" | 0.8 s | 1 | 否 | 3D | P0 | `ShopItem.cs:403` | AI |
| SHP-09 | purchase_refused | 钱不够：锁链弹回，锁变红 | 锁链"哐"地弹回，加一声低的拒绝音 | 0.6 s | 1 | 否 | 3D | P0 | `ShopItem.cs:418` | AI |
| SHP-10 | pay_coin_land | 付款的金币一枚枚飞进商人的箱子（3 到 12 枚，间隔 45 毫秒） | 金币落进木箱 | 0.15 s | 3 | 否 | 3D | P1 | `ShopGoods.cs:708` | AI |
| SHP-11 | merchant_happy | 卖出东西，商人高兴 | 小人嗓音的"嘿！" | 0.5 s | 2 | 否 | 3D | P1 | `ShopGoods.cs:569` | AI |
| SHP-12 | merchant_sad | 钱不够，商人摇头 | "嗯—嗯" | 0.5 s | 2 | 否 | 3D | P1 | `ShopGoods.cs:576` | AI |
| SHP-13 | item_card | 靠近商品，说明卡片弹出 | 极轻的纸片声 | 0.1 s | 1 | 否 | 3D | P2 | `ItemCard.cs:112` | 包·界面 |

商人没有打招呼、告别的代码，要做的话需要新加。

## 17. 界面和流程

暂停菜单、房间检查、房间编辑都在游戏时间停住（`timeScale = 0`）时出现，这些声音不能受暂停影响。

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| UI-01 | ui_click | 点任何按钮 | 干净的"嗒" | 0.08 s | 1 | 否 | 2D | P0 | `GameUi.cs:246`、`RoomEditor.cs:762` | 包·界面 |
| UI-02 | ui_hover | 射线移到按钮上 | 更轻的一下 | 0.05 s | 1 | 否 | 2D | P1 | `GameUi.cs:268`、`RoomEditor.cs:669` | 包·界面 |
| UI-03 | ui_panel_open | 面板出现（暂停、房间检查、提示、结算） | 短的展开声 | 0.2 s | 1 | 否 | 2D | P1 | `PauseMenu.cs:106`、`RoomEditor.cs:134`、`ResultPanel.cs:113` | 包·界面 |
| UI-04 | ui_panel_close | 面板关掉、继续游戏 | 短的收起声 | 0.15 s | 1 | 否 | 2D | P2 | `PauseMenu.cs:114` | 包·界面 |
| UI-05 | ui_confirm_arm | 第一次点"重新扫描""退出"，按钮变红等确认 | 提醒的两连音 | 0.2 s | 1 | 否 | 2D | P1 | `PauseMenu.cs:198`、`ResultPanel.cs:142`、`RoomNotice.cs:143` | 包·界面 |
| UI-06 | ui_error | 房间不合格的提示出现；重新扫描失败 | 低的错误音 | 0.4 s | 1 | 否 | 2D | P1 | `RoomNotice.cs:94`、`PauseMenu.cs:225` | 包·界面 |
| UI-07 | hint_show | 一条新手提示出现 | 轻的"嘀" | 0.2 s | 1 | 否 | 2D | P1 | `GameHints.cs:188` | 包·界面 |
| UI-08 | hint_done | 玩家做到了提示的动作 | 上行的完成音 | 0.4 s | 1 | 否 | 2D | P0 | `GameHints.cs:85`（超时完成的那条 `:197` 不播） | 包·乐句 |
| UI-09 | game_start | 点 GOT IT，游戏正式开始 | 开场的短音 | 0.8 s | 1 | 否 | 2D | P1 | `RoomEditor.cs:198` | 包·乐句 |
| UI-10 | level_banner | "LEVEL n / 5" 横幅出现 | 关卡开始的号角短句 | 1.0 s | 1 | 否 | 2D | P0 | `LevelBanner.cs:52` | 包·乐句 |
| UI-11 | final_level | "FINAL LEVEL" 横幅 | 同上但更隆重 | 1.5 s | 1 | 否 | 2D | P1 | `LevelBanner.cs:49` | 包·乐句 |
| UI-12 | level_complete | 火车到终点，这一关结束 | 过关的短乐句 | 1.5 s | 1 | 否 | 2D | P0 | `ShopPortal.cs:78` | 包·乐句 |
| UI-13 | count_tick | 钱包数字、结算分数滚动，每跳一个数 | 极短的"嘀"。每秒最多播 20 次 | 0.03 s | 1 | 否 | 2D | P0 | `CoinHud.cs:111`、`ResultPanel.cs:80` | 包·界面 |
| UI-14 | count_done | 数字滚到头 | "叮！" | 0.3 s | 1 | 否 | 2D | P1 | `CoinHud.cs:108`、`ResultPanel.cs:76` | 包·界面 |
| UI-15 | run_complete | 五关打完 | 完整的胜利乐句 | 3 s | 1 | 否 | 2D | P0 | `GameRun.cs:143` | 包·乐句 |
| UI-16 | new_best | 结算显示 NEW BEST | 额外的一串亮音 | 1.0 s | 1 | 否 | 2D | P1 | `ResultPanel.cs:106`（等分数滚完再播） | 包·乐句 |
| UI-17 | startup | 开机黑幕淡出 | 很短的开场音 | 1.0 s | 1 | 否 | 2D | P2 | `StartupCurtain.cs:75` | 包·乐句 |

现在的代码里没有倒计时、没有星级、没有失败画面（金币被偷光不算失败），这几样不需要声音。

## 18. 房间编辑器

| ID | 文件名 | 什么时候响 | 声音描述 | 时长 | 变体 | 循环 | 空间 | 级别 | 代码位置 | 来源 |
|---|---|---|---|---|---|---|---|---|---|---|
| EDT-01 | edit_select | 选中一面墙或一个方框 | 轻的"嗒" | 0.08 s | 1 | 否 | 2D | P1 | `RoomEditor.cs:841` | 包·界面 |
| EDT-02 | edit_drag_begin | 抓住一个手柄开始拖 | "咔"地抓住 | 0.1 s | 1 | 否 | 2D | P1 | `RoomEditor.cs:902` | 包·界面 |
| EDT-03 | edit_tick | 拖动时数值每变 1 厘米 | 极短的刻度声 | 0.03 s | 1 | 否 | 2D | P1 | `RoomEditor.cs:942` | 包·界面 |
| EDT-04 | edit_snap | 墙角吸到直角或原来的方向；方框转到和墙平行 | 磁吸的"咔哒"，要和刻度声明显不同 | 0.1 s | 1 | 否 | 2D | P1 | `RoomEditor.cs:521, 1015` | 包·界面 |
| EDT-05 | edit_invalid | 拖到不允许的位置（墙线交叉、墙太短） | 短的"嘟"。现在这里没有任何反馈 | 0.15 s | 1 | 否 | 2D | P1 | `RoomEditor.cs:556, 579` | 包·界面 |
| EDT-06 | edit_drag_end | 松开手柄 | 放下的轻响 | 0.08 s | 1 | 否 | 2D | P2 | `RoomEditor.cs:740` | 包·界面 |
| EDT-07 | edit_touch_snap | 手柄贴着真实表面按 A / X，面直接跳过来 | 更实的"啪" | 0.15 s | 1 | 否 | 3D | P1 | `RoomEditor.cs:752` | 包·界面 |
| EDT-08 | edit_box_add | 放下一个新方框 | "啵"地出现 | 0.2 s | 1 | 否 | 3D | P1 | `RoomEditor.cs:816` | 包·界面 |
| EDT-09 | edit_box_delete | 删除方框 | 反向的"啵" | 0.2 s | 1 | 否 | 2D | P2 | `RoomEditor.cs:414` | 包·界面 |
| EDT-10 | edit_undo | 撤销 | 倒退的短音 | 0.15 s | 1 | 否 | 2D | P2 | `RoomEditor.cs:386` | 包·界面 |
| EDT-11 | edit_done | 点 DONE 保存 | 确认的两音。保存后场景立刻重新载入，这个声音要放在不随场景销毁的声源上 | 0.4 s | 1 | 否 | 2D | P1 | `RoomEditor.cs:437` | 包·界面 |

---

## 19. 接线之前要做的代码

1. **一个统一的播放器**：按名字播放，3D 声源走对象池，每种声音限制同时播放的数量（金币、受击、墙块最需要），支持随机变体和随机音高。界面类声音不受暂停影响，并且能跨场景重载存活。
2. **确认相机上有 AudioListener。**
3. **新加四处触发点**，现在代码里没有：
   - 金币碰撞（COIN-05、COIN-06）：`Coin.cs` 加碰撞回调。
   - 墙块落地（WALL-06）：`FragmentCleanup` 加碰撞回调。
   - 小人脚步（MIN-08）：在 `MinionDirector` 里统计在跑的数量，驱动一个共用声源。
   - 鹅叫（GSE-01）：进房间时叫一声，巡航中随机叫。
4. **跟着数值变的循环声**（火车速度、引信剩余时间、蓄力、拉弓、激光热量、锁链进度）要每帧设音高或音量。
5. 小人、鹅、炸药都走对象池，挂在它们身上的循环声在回收时必须停掉。
6. 暂停时火车、倒金币这些循环声要一起暂停。

## 20. 不在这张表里、需要你决定的

- **背景音乐**：这张表只有音效。如果要音乐，最少是三段：关卡中、夜市、结算。
- 人声已定：纯 AI 生成（2026-11-24）。
- **免费包的授权**：游戏要上架商店，只用 CC0 或明确允许商用的包，并把每个文件的出处记下来。
- **墙外小人跑动的声音**：小人破墙前在墙外跑，现在只靠撞墙声预告，没有列隔墙的脚步声。

## 21. 来自免费包的文件（出处记录）

Kenney 的包，全部 CC0（https://kenney.nl）。用户 2026-11-24 从候选里选定。

| 工程里的文件 | 对应 | 出处 |
|---|---|---|
| `ui_click.wav` | UI-01 | UI Audio / `click1.ogg` |
| `count_tick.wav` | UI-13 | Interface Sounds / `tick_004.ogg` |
| `hint_done.wav` | UI-08 | Music Jingles / Pizzicato / `jingles_PIZZI04.ogg` |
| `level_banner.wav` | UI-10 | Music Jingles / Steel / `jingles_STEEL12.ogg` |
| `level_complete.wav` | UI-12 | Music Jingles / Pizzicato / `jingles_PIZZI15.ogg` |
| `coin_stolen.wav` | COIN-12 | Music Jingles / Pizzicato / `jingles_PIZZI05.ogg` |
| `run_complete.wav` | UI-15 | 不是包：ElevenLabs 音乐接口生成（5 秒，拨弦、钟琴、小号） |

**关卡背景音乐**（2026-12-03，用户选定；先试过 ElevenLabs 生成的 7 条，都没用）：

| 工程里的文件 | 出处 |
|---|---|
| `Resources/Music/music_level.wav` | *Gone Fishin'*，Memoraphile @ You're Perfect Studio，https://opengameart.org/content/gone-fishin 。页面列的授权是 CC-BY 4.0 / OGA-BY 3.0 / CC0（任选其一），按 CC0 使用；原文件名 `gone_fishin_by_memoraphile_CC0_0.mp3`（107.7 秒，作者标了可循环）。处理：整体降 11.7 dB（-14.3 → -26 LUFS，和夜市音乐一样响），转成 48 kHz WAV，没有裁剪。原文件在 `~/Assets/CallMeMerlin/Audio/downloads/gone-fishin/`。播放见 `LevelMusic.cs`。 |

## 22. 实现情况（2026-11-24）

- 播放器：`Assets/Scripts/Audio/Sfx.cs`（`Sfx.Play` / `Sfx.Play2D` / `Sfx.Loop` / `Sfx.Hold`），夜市环境 `NightAmbience.cs`，导入设置 `Assets/Editor/Audio/SfxImport.cs`。
- 音频文件在 `Assets/Resources/Sfx/`（按名字找，`_01`、`_02` 是变体）和 `Assets/Resources/Music/`。每个声音的音量、同时份数、最小间隔在 `Sfx.cs` 的表里改。
- P0 的 73 条已接到触发点（§19 第 3 条里的金币碰撞和鹅叫已加；墙块落地、小人脚步是 P1，没做）。
- 火车改成事件触发（`train_chuff`、`train_wheel_clack`，在 `WheelSpin.Advance` 里），不再有 `train_run_loop`。
- 夜市改成点状声音加音乐垫底，不再有 `amb_night_market`。
- 风杖还没有自己的音效，暂时借用火杖的（音高提高）。P1、P2 的其余条目没有文件，触发点也没接。
- 编辑器里验证过会触发的：火车、车站、金币、破墙、关卡横幅、过关、传送门升起、小偷拿金币、被偷走、敌人消失、火球发射、砸地、石爆、爆炸、夜市音乐和点状声音。
- 只编译过、没有实际触发过的：所有循环声（蓄力、光束、弓、激光、修复枪、磁铁、引信）、商店购买、界面点击、小人受击和倒地、鹅、徒手抓扔打。真机上都没听过。

第二批（2026-11-24，由 Claude 按第一批的风格挑的，用户还没逐个听过）：

| 工程里的文件 | 对应 | 出处 |
|---|---|---|
| `ui_hover.wav` | — | ui-audio / rollover2.ogg |
| `ui_panel_open.wav` | — | interface-sounds / open_001.ogg |
| `ui_panel_close.wav` | — | interface-sounds / close_001.ogg |
| `ui_confirm_arm.wav` | — | interface-sounds / question_002.ogg |
| `ui_error.wav` | — | interface-sounds / error_003.ogg |
| `hint_show.wav` | — | interface-sounds / pluck_001.ogg |
| `count_done.wav` | — | interface-sounds / confirmation_001.ogg |
| `coin_hover.wav` | — | interface-sounds / glass_005.ogg |
| `visor_near_face.wav` | — | interface-sounds / select_002.ogg |
| `laser_lock.wav` | — | interface-sounds / select_007.ogg |
| `repair_blocked.wav` | — | interface-sounds / error_008.ogg |
| `repair_low_energy.wav` | — | interface-sounds / error_004.ogg |
| `item_card.wav` | — | ui-audio / rollover4.ogg |
| `edit_select.wav` | — | interface-sounds / select_001.ogg |
| `edit_drag_begin.wav` | — | interface-sounds / toggle_001.ogg |
| `edit_tick.wav` | — | interface-sounds / tick_001.ogg |
| `edit_snap.wav` | — | interface-sounds / toggle_004.ogg |
| `edit_invalid.wav` | — | interface-sounds / error_001.ogg |
| `edit_drag_end.wav` | — | interface-sounds / back_001.ogg |
| `edit_touch_snap.wav` | — | interface-sounds / drop_001.ogg |
| `edit_box_add.wav` | — | interface-sounds / drop_002.ogg |
| `edit_box_delete.wav` | — | interface-sounds / minimize_007.ogg |
| `edit_undo.wav` | — | interface-sounds / back_003.ogg |
| `edit_done.wav` | — | interface-sounds / confirmation_002.ogg |
| `track_complete.wav` | — | music-jingles / Pizzicato jingles/jingles_PIZZI08.ogg |
| `wagon_empty.wav` | — | music-jingles / Pizzicato jingles/jingles_PIZZI14.ogg |
| `town_reveal.wav` | — | music-jingles / Pizzicato jingles/jingles_PIZZI13.ogg |
| `repair_done.wav` | — | music-jingles / Pizzicato jingles/jingles_PIZZI06.ogg |
| `game_start.wav` | — | music-jingles / Pizzicato jingles/jingles_PIZZI10.ogg |
| `final_level.wav` | — | music-jingles / Steel jingles/jingles_STEEL02.ogg |
| `new_best.wav` | — | music-jingles / Pizzicato jingles/jingles_PIZZI02.ogg |
| `startup.wav` | — | music-jingles / Pizzicato jingles/jingles_PIZZI12.ogg |

## 23. 第二批（P1、P2）的实现情况（2026-11-24）

- 清单 `Docs/audio/sfx-rest.json`：80 条、127 个文件，全部生成。另从 Kenney 包拷入 32 个界面音和乐句。`Assets/Resources/Sfx/` 现在共 321 个文件。
- 触发点已全部接上，除了下面这些：
  - `amb_desert_town`：没有生成。连续的环境底噪被否掉了（见火车和夜市的改动），墙外小镇只在第一次破墙时响一声 `town_reveal`。
  - `minion_patter`（一群小脚步）、`minion_dizzy`（晕眩）、`fire_fly_loop`、`arrow_fly_loop`、`wind_fan_loop`、`laser_burn_loop`、`charge_cancel`、`wind_impact`、`minion_train_bump`：文件已生成，触发点没接。前两个需要按小人数量统计或每个小人挂一个循环声；飞行类的要挂在特效物体上；激光灼烧改用了单发的 `beam_sizzle`。
- 编辑器里跑一关确认会触发的新声音：翻斗回位、金币磕车沿、金币消失、天花板破洞、碎块落地、小人起跳和落地、小偷坏笑、司机欢呼、惊讶和难过、车站弹出和缩走、铁轨拆除、铁轨铺完、露出小镇、开机音、提示出现、面板打开、传送门的火把和低鸣。
- 只编译过、没有实际触发的：道具的松手和出现、锤子挥动和冷却好、弓的搭弦、箭成形和散掉、墨镜摘下、靠近脸、锁定、冷却好、修复枪的扫描、补完、被挡和低电量、磁铁吸满和关闭、商店的悬停、锁链松开、付款、商人、雇佣兵的全部声音、鹅的扑翅和急叫、房间编辑器的全部声音、暂停菜单、结算的"叮"和新纪录。
