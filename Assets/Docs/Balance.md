# 配置来源与调参

`Resources/GameContent.json` 配置属性、内容规则和启用装置的数字 ID 列表。装置在 `Resources/Devices/<id>/` 下配置。`Resources/GameBalance.json` 配置血量、抽血档位、发射间隔、库存容量和战役规则。每日目标分、通关奖励和盘面引用配置在 `Resources/GameDays.json`。

`TestScene` 的 `PhysicsRoot/新盘面_局部X上坡_Z横向/玻璃罩碰撞_不遮挡操作` 限制弹珠飞离盘面。罩面平行盘面，内侧距离盘面 0.9 个世界单位、厚度 0.1，三个子对象补齐左右侧和上沿的碰撞边界，底部得分出口保持开放。罩体由不可见的静态 BoxCollider 构成，使用 Ignore Raycast 层，保留弹珠碰撞和装置操作。调整罩面高度时检查它与侧面子碰撞体的衔接。

布置阶段按住左键从盘面或背包拖动装置。拖到空位松开即可摆放，拖到左侧背包松开即可收回，拖到可接收装置上松开即可投入。拖动时按 `R` 旋转预览，右键或 `Esc` 取消。位置必须通过盘面边界、障碍物和装置间距检查，松在无效位置会退回原处。移动保留耐久、配对和 Lua 状态。即使没有待放置的新装置，只要仍拥有装置，商店结束后也会进入布置阶段。

允许出售时，布置阶段的红色售出区显示预计返还。松手后按装置实付的血肉残料乘以 `Campaign.SellRatio` 后向下取整并返还。出售成套装置会移除整套并结算一次。场景入口为 `DeviceEditCanvas/DeviceSellArea`，可用菜单 `Marbles ECS/UI/配置装置移动与售出区` 给其他场景配置相同界面。

## 属性的唯一入口

装置占地由装置 Prefab 根节点下的 `PlacementVolume/SphereCollider` 确定。默认球体按当前显示的模型顶点拟合；可在 Prefab 中编辑 SphereCollider 的 `Center`、`Radius` 或子对象缩放。球心偏移随装置朝向旋转，缩放按 SphereCollider 的最大轴规则计算。装置间距使用球体在盘面上的圆形占地，最小球心距离为两半径之和加 `PlacementClearance`（当前 0.15；同 LinkGroup 仍使用 GroupClearance）；固定障碍检测使用球体的实际世界中心，盘面边界也使用占地圆。这个 Collider 不渲染、运行时保持禁用，不参与弹珠物理或 Lua 接触，也不因耐久耗尽而丢失占地。

在 `GameContent.json` 的 `Attributes` 中按 `Id` 查找，修改 `DefaultValue`。`MinValue/MaxValue` 是装置等效果结算后的属性上下限。

机器倍率、全局倍率的合并上限读取对应属性 `MaxValue`。

| 调整内容 | 配置来源 | 旧字段或说明 |
|---|---|---|
| 弹珠半径 | `BALL_RADIUS` | `Marble.MinRadius / MaxRadius` |
| 弹珠质量 | `BALL_MASS` | `Marble.MassPerBlood` |
| 基础价值 | `BALL_BASE_VALUE` | `Marble.BaseScore` |
| 单位投入耗血 | `BLOOD_COST` | `Marble.BloodCostMultiplier` |
| 发射速度 | `BALL_LAUNCH_SPEED` | `Marble.LaunchSpeed`、控制器 `BallLaunchSpeed` |
| 弹性 | `BALL_BOUNCE` | `Marble.BaseRestitution` |
| 球的生命周期 | `BALL_LIFETIME` | `Marble.MaxLifeSeconds` |
| 机器倍率 | `MACHINE_MULT` | `Marble.LauncherScoreMultiplier` |
| RUSH | `GameBalance.Rush` 和每日 `productionFeatures` | 按普通来源实际入账的生产分统计，落底、待开奖分数和残料不计入 |
| 赌博转盘 | `GamblingWheelRules`：八档等概率，2 秒起步、最短 0.2 秒 | 旧输/返还/双倍/四倍规则、概率和赌池修正均停用 |

最终 `BALL_RADIUS` 直接作为世界半径。最低档默认半径为 `0.10`，直径为 `0.20`。高档位以 `Investment / MinInvestment` 为投入倍率：半径按立方根增长，质量线性增长，基础价值按 `FlowValueExponent` 次方增长；当前指数为 `1.15`。每日曲线先提供最低发射档的基础价值，再应用投入倍率和属性修正。阈值与初始血量见[每日内容制作指南](DayFramework_Content_Guide.md#血量与血珠升值)。通用体积缩放按体积倍率的立方根换算半径。旧药物不再影响发射参数。

发射速度直接采用 `BALL_LAUNCH_SPEED`，单位为 m/s，最终仍受 `BALL_MAX_SPEED` 限制。边墙等静态或运动学障碍按 `BALL_BOUNCE` 校正反弹。实体装置取该值与自身 `device.json.Bounce` 的较大值，纯碰撞钉取该值与 `0.8` 的较大值。超过 `1` 的弹珠属性值提供额外反弹增益。各装置的 `Bounce` 见 [装置一览](Device_Overview.md)。

抽血档位仍在 `MinInvestment/MaxInvestment` 间选择投入量。基础耗血为「投入量 × BLOOD_COST」，随后应用属性 ADD/MUL/SET 和上下限。批量发射按球数收费。达标后可关闭供血并按场内弹珠排空的结果结算。

发射频率跟随空格操作：点按一次最多发射一次，按得越快出球越快；超过上限的请求直接丢弃。按下时请求第一发，继续长按则让自动连发频率从 0 线性增加，`Marble.HoldAccelerationSeconds` 默认 **2 秒**达到极速。松开立即取消未消费请求和连发进度，再按重新加速；暂停、回合结束和重开也会清空输入。每个模拟步最多消费一次发射请求，冷却、满球、血量不足或生成失败均不排队补发。

战役的两种间隔分别在 `Resources/GameBalance.json` 的 `Marble` 中配置。

- `FireIntervalSeconds`：长按加速完成后的连发间隔，默认 **0.15 秒/次，约 6.67 次/秒**。
- `MaxFireIntervalSeconds`：点按限速间隔，默认 **0.15 秒/次**。两次成功发射之间至少间隔此时长，太快的点按直接丢弃；数值越小，允许点按越快。按下长按键时的第一发也按点按规则检查。
- `HoldAccelerationSeconds`：长按从 0 加速到上述连发速度的时间，默认 **2 秒**。

两种间隔不要求大小关系；例如长按间隔 0.3、点按间隔 0.1，表示长按最快约 3.33 次/秒、点按最快 10 次/秒。切换输入方式仍从上一次成功发射计时，不另送一发；松开清除输入但不重置发射时间。单次发射可被 `BALL_SPAWN_COUNT` 改成多球，频率上限限制发射次数。场景 Inspector 的 `BallsPerSecond` 仅控制独立模式长按频率，快照 `ShotsPerSecond` 也表示长按极速。这里的频率不改变弹珠飞行速度，飞行速度仍由 `BALL_LAUNCH_SPEED` 决定。

## RUSH

第一章在 `GameDays.json` 的 Day1 至 Day6 启用 `Rush`，Day0 关闭。默认在最近 5 秒内累计实际入账 100 分时，清空窗口并进入 3 秒爆发。期间从顶部每秒落下 15 颗 RUSH 血珠，全盘装置免扣耐久。结束后冷却 3 秒，再从零开始统计。爆发和冷却中的得分仍计入生产目标。

全局参数在 `Resources/GameBalance.json` 的 `Rush` 下。`ScoreWindowSeconds` 和 `ScoreThreshold` 控制统计窗口和触发门槛，`DurationSeconds`、`CooldownSeconds` 控制爆发及冷却时长，`SpawnRate` 和 `MarbleTypeId` 控制每秒数量及珠型。计时使用模拟时间。RUSH 血珠沿用普通血珠的基础价值和物理属性。其复制、分出、分裂及转型后的血珠都保留来源标记，得分只计入生产目标。

RUSH 顶部生成独立于发射器，不消耗当日原珠或玩家血量。爆发期间手动发射的消耗、射速和顺序不变。场内已有的 RUSH 血珠在爆发结束后继续参与生产，触发装置时正常消耗耐久。

系统按已过模拟时间和生成速率计算累计应生成数量。默认每轮共 45 颗。单次落珠遇到障碍会换位置重试，盘面达到 `Marble.MaxActiveMarbles` 时等待空位，只在爆发期间补发。原珠耗尽后如仍在爆发，或最后一次转盘兑付触发爆发，排空超时从爆发结束起计算。

可通过 `MarbleSimulation.Rush` 或 `MarbleSnapshot.Rush` 读取 `RushSnapshot`。`RushStateChanged` 传入前一阶段和最新快照，依次对应启动、进入冷却和恢复积累。`RushProgressChanged` 在积累值变化或清空时通知。界面通过快照读取剩余时间。

## 得分叠加

得分区共享全盘得分叠加。`MarbleZone.ScoreStackEnabled` 默认开启；全局加成初始为 **0**，区域 `Multiplier` 默认 **1**，因此初始有效倍率为 **×1**，没有固定的 ×2 起点。每颗进入参与区域的球先使全局加成增加 **0.05**，再用「区域原倍率＋当前全局加成」结算：原倍率为 1 时，首球按 ×1.05、第二球按 ×1.10、第三球按 ×1.15……计算，超时恢复 ×1。不同区域共享加成，各自保留配置的原倍率；要让某区域从 ×1 开始，将其 `Multiplier` 设为 1。关闭开关的区域不增加、不刷新，也不享受这份加成；流失区始终不参与。普通得分区和赌博得分区都可参与，同球重复碰撞只结算一次，同一步的多球按生成顺序逐颗累加。

首次进球开始 **1 秒**倒计时；之后每次参与进球的刷新时长为 `max(0.1, 1 / (1 + 进球前全局加成))` 秒，前三次约为 1、0.952、0.909 秒。超时仅清空加成，保留已得分；暂停时计时暂停，回合结束、下一回合和重新开局均清空。三个可调参数 `Marble.ScoreStackIncrement`、`Marble.ScoreStackInitialSeconds` 和 `Marble.ScoreStackMinimumSeconds` 均在 `Resources/GameBalance.json`。

通常结算式为「球价值 ×（得分区原倍率＋全局加成）× 装置累计倍率」。机器、全局属性倍率和得分上限仍按原顺序处理；赌博区把该分值存入转盘奖池；`FlatScore` 仍在区域/装置乘法之后相加。有效区域倍率沿用原数值范围上限 1000，内容属性的机器倍率上限仍生效。RUSH 不放大这份加成。黑洞等 Lua 直接指定金额的结算不触发、不刷新得分区叠加，也不会被自动加乘；装置和弹珠本身的倍率数据不因全局叠加而改变。

生产面板仅在当天开启时显示 RUSH。积累时显示窗口内得分和门槛，爆发时显示剩余时间和耐久冻结，随后显示冷却倒计时。得分叠加条按独立窗口倒计时。暂停时两者随模拟一起冻结。

场景节点为 `StatusHudCanvas/StatusBars`，使用屏幕空间 Canvas 和 1920×1080 比例缩放，位置沿用场景当前设置；面板不拦截点击。文字与条的引用在 `ScoreListener`，菜单 `Marbles ECS/UI/配置右上角状态进度条` 可对当前场景重新配置，完成后手动保存场景。

历史物理采样结果和经济报告归档在项目根目录的 `docs/Balance`。

装置条目的 `Cooldown` 是每种装置的基础秒数，初始化到该装置的 `DEVICE_COOLDOWN`；属性效果在此基础上修改。`DEVICE_TRIGGER_RATE` 和 `MACHINE_MULT` 在球与装置上各有作用域，装置初始乘数为中性值 `1`，避免把属性默认值重复计算。装置 `Radius` 表示装置占地半径，与弹珠 `BALL_RADIUS` 含义不同。

## 装置与后续药物计划

2026-10-22：旧药物系统已移除，后续将用 Lua 重新实现。当前没有药物商品、初始库存、服药入口或药效计时；本次未接入新的 Lua 药物系统。

装置名称、残料安装价、稀有度和耐久在 `Resources/Devices/<id>/metadata.json` 设置。玩法参数和 `StartingCount` 在同目录的 `device.json` 设置。`StartingCount` 的正整数值表示开局赠送套数。传送门每套生成一对，容量按两个实体计算。

游戏启动时读取 `GameContent.json.Devices` 并按 ID 查找各装置的 `manifest.json`。Manifest 指向同目录的配置、Prefab 和 Lua。目录按 ID 排序，重复 ID、缺少文件或无效配置会报告装置路径。


启用权限商店时，生成货架会从当天候选池抽取最多 `shopOfferCount` 个未获权限的装置。先按默认 60/30/7/3 权重选择有货档位，再在该档内等概率选择。每个货位推进一次整局共享随机序列。同一货架不重复。权限抽取按 `shopDrawCost` 支付公司工票，允许刷新时按 `shopRefreshCost` 支付工票。盘面装置按 `metadata.biomassScrapPrice` 支付血肉残料。当天的货架、候选池和价格见 [每日内容制作指南](DayFramework_Content_Guide.md)。

每日玩法从已确认的类型反复安装装置。每次按 `InstallPrice` 从生产钱包扣费，装置容量按实际实例计入 `MaxOwnedDevices`。成套装置首次安装支付整套费用，后续再次选择同类型可放置套装的其余成员。独立机台用 `device.json` 的 `StartingCount` 设置初始库存。 [每日内容配置](DayFramework_Content_Guide.md)

在场景的 `MarbleGameController` Inspector「随机数」分组中，`每次开新局刷新随机种子`（`RefreshRandomSeedOnNewRun`）默认勾选：每次进入游戏或重新开局生成一个新的非零整局种子；取消勾选时使用 `Resources/GameBalance.json` 的 `Marble.RandomSeed`（当前为 `12345`）。进入下一回合、打开商店均不重新播种；只在需要随机结果时依次取数。`LastRunRandomSeed` 记录本次实际种子，方便复现。固定种子只保证相同随机调用次序的结果，不保证物理在不同平台完全一致。战役和独立模式均遵守此开关。

`GameBalance` 的装置列表引用游戏加载的内容目录，模拟会话创建时会复制该目录。

当前共 30 个属性，装置名单和安装价见 [装置一览](Device_Overview.md)。运行时装置数量由 `GameContent.json.Devices` 决定。

装置倍率从 1 开始，每次有效撞击将当前倍率乘以完整因子。两次 ×1.5 得到 ×2.25，两次 ÷2 等同于两次 ×0.5，最终为 ×0.25。Lua 使用 `MultiplyScore`，通用装置修正与固定倍率钉都应用相同规则。得分区结算时乘入当前有效的全盘倍率，并应用机台、得分区和全局的结算规则。

## 赌博转盘

所有 `MarbleZone.Kind = RandomScore` 共用一个奖池。进球按普通得分公式计算，连同小数一起入池。开奖前不计入已确认分。实际兑付后，只有普通来源在正收益中的入账部分可以计入 RUSH。

每次进球把本轮球数 `n` 加 1，并刷新等待时间为 `max(0.2, 2 / sqrt(n))` 秒。第 1 球为 2 秒，第 4 球为 1 秒，第 16 球为 0.5 秒；到期或回合结束时统一开奖。本轮归零后，下轮重新从 2 秒开始，一回合可多次开奖。恰在截止时到达的球先结算旧池，再进入新池。零价值球也计数，空池不开奖。暂停冻结倒计时；重开清空奖池、计数和结果。

八档为 **−2、−1、0、1、5、10、20、50**，每档 **12.5%**；开奖只消耗整局共享随机序列的一次抽取。`奖池总值 × 开奖倍率` 加到本回合分；负结果扣本回合分，最低 0，只影响当前回合的得分。小数先参与乘法，再沿用得分整数与余数规则；正向结果仍受回合得分上限约束。最后一轮开奖在通关判断前完成，UI 不延迟结算。

`TestScene` 左上角的 `GamblingWheelCanvas` 显示持续旋转的八扇区模型、奖池/球数、倒计时条和最近实际增减分。最近中奖扇区高亮，动画不调用随机数。模型源资产为 `Prefabs/UI/GamblingWheel.prefab`、`Art/UI/GamblingWheel`；配置入口为 `Marbles ECS/UI/配置左上角赌博转盘`。模型由独立相机绘制，展示不拦截鼠标；商店/布置阶段隐藏。

旧 `RandomScoreResultUI`、回合末闪字等待流程、`RandomScoreRevealDelay` 和独立待定分面板已删除。旧 `GAMBLE_*`、`BALL_GAMBLE_VALUE_MOD` 属性 ID 仅为已有内容文件的兼容结构保留，**不再影响奖池金额、概率或倍率**；无需重新打包装置。

## JSON 配置

日常直接修改 JSON，保存后退出 Play 并重新进入。运行会话使用深拷贝，重开当前局不重新读取磁盘配置。

- 在 [GameBalance.json](../Resources/GameBalance.json) 的 `Marble` 和 `Campaign` 中编辑基础数值。
- 属性、内容规则和启用装置的 ID 在 `Resources/GameContent.json` 中编辑。装置资源在 `Resources/Devices/<id>/` 中编辑。

`GameBalance.json` 和 `GameContent.json` 是场景启动所需的资源。加载时会校验数值。基础属性以 `GameContent.json` 中的对应定义为准。

独立纯 C# 模拟的兼容参数由调用方设置，字段标记为 `[NonSerialized]`。战役与非战役场景均从游戏内容配置读取属性。

## 场景 Inspector

| 组件 | 字段 | 用途 |
|---|---|---|
| `MarbleGameController` | `GridSize / PlacementClearance` | 吸附网格、放置间距 |
| `MarbleGameController` | `PlacementObstacleRoots` | 障碍物根对象；检测其实际启用的非 Trigger Collider |
| `DevicePlacementUI` | `BoardRoot / PlacementPlane / PlacementPlaneSize / DevicePlaneDistance` | 放置坐标、平面、范围与高度 |
| `MarbleGameController` | `LaunchPoint / LauncherMoveHalfWidth / LauncherMoveSpeed` | 发射点及移动范围、移动速度 |
| `MarbleGameController` | `LaunchOffset / ShowLaunchGizmos` | 发射点局部 XYZ 偏移；绿色线框球标记实际发射中心，黄色连线表示偏移，青色箭头表示发射方向 |
| `MarbleGameController` | `FixedStep / MaxStepsPerFrame` | 模拟步长、每帧最大模拟次数 |
| `MarbleZone` | `Kind / Multiplier / FlatScore / ScoreStackEnabled` | 区域行为；`ScoreStackEnabled` 控制是否参与全局得分叠加，范围由 Trigger Collider 决定 |
| `MarbleBoardView` | `PinHeight` | 旧程序 HUD 的钉子高度；Prefab 自己的外观由 Transform 决定 |

`TestScene` 的放置障碍物已绑定 `PhysicsRoot/MarblePins`。不要把底板或动态装置的父对象加入障碍物列表。移动、缩放、旋转、禁用或删除固定钉后，放置检查跟随真实 Collider；不再按行列公式预留位置。增幅塔之间保留 `0.01` 间距规则，网格吸附后重新检查放置范围。

程序不生成盘面、墙体、固定钉和终点；这些均在场景中手工制作。发射滑条使用发射点启动时的局部 Z 坐标为中心，与实际移动轴一致。

发射中心为 `LaunchPoint.TransformPoint(LaunchOffset)`，偏移随发射点的移动、旋转和缩放变化，默认 `(0, 0, 0)`。`TestScene` 的偏移将发射中心沿盘面向上坡移 0.2 个世界单位，为前排固定钉留出出球净空。编辑和运行时均可通过 Scene 视图的 Gizmos 查看发射中心，标记大小用于定位。多球发射以此中心排列。

## 验证

Unity 菜单 `Marbles ECS/Validate Attribute and Content Runtime` 验证基础数值 JSON、属性与装置目录、权限商店、残料产出、赌博、放置和物理行为。验证会进入 Play Mode。
