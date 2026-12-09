# 第一大关七天实施方案

依据 [第一大关玩法设计 v0.2](MarbleGame_Chapter1_7Days.md) 和当前项目代码。本方案用于评审与分阶段实施。现阶段结论来自代码、资源和配置审查，物理轨迹与通关率待 PlayMode 验证。

**已确认的生产规则**　Day 1–7 每天都要发完当天全部原始血珠。即使提前达标，玩家也必须继续生产。原珠发完后，等待场内所有原珠及衍生珠完成结算或回收，再自动判定当天胜负。第一章的机台界面和模拟命令都禁止提前结算。

**已确认的权限商店规则**　按设计稿第 8 节实现。商店展示完整装置目录，玩家选中指定的灰锁装置并支付其工票价格，即可永久获得该装置的使用权限。关卡固定装置在指定日期通关后自动解锁。权限商店取消抽取、随机货架和刷新入口。

**已确认的 RUSH 规则**　第一章 Day 1–7 暂时关闭 RUSH。沿用现有 RUSH 系统，由 `GameDays` 的生产功能配置控制启用状态。

## 1. 现有实现与开发边界

| 系统 | 现有能力 | 本章需要的改动 |
| --- | --- | --- |
| 日期与回合 | `GameDays` v3 当前配置三天，内部 ID 为 `day0`～`day2`，目标为 200／500／1000。`DayFlowSystem` 管理晨间准备、生产、当日结算与休息。 | 配置七天，在现有胜负判定上增加完整供料和 Day 1 教学条件。 |
| 盘面与安装 | 三天共用 `Day0.json`。布局资源有两排共 9 枚纯碰撞钉和一个得分区。Build 和 Playing 可安装，损坏空位可补装。移动、旋转已安装装置限于 Build，当前每日配置关闭退回与出售。 | 建议七天引用同一盘面。三排固定钉若为硬要求，只调整这一份共享布局。生产中取下或移动完好装置需另外确认。 |
| ECS 与物理 | `MarbleSimulation` 调度 ECS 系统，3D PhysX 负责刚体、碰撞和触发报告。`ContactResolutionSystem` 先处理装置效果，再处理出口。 | 加入原料类型、外壳及滑流状态，沿用现有发射、计分、回收和表现链路。 |
| 装置与耐久 | `DailyLoadoutSystem` 校验当日权限、选择和种类上限。`DeviceDurabilitySystem` 按实例记录有效作用，检查滞留及持续效果后再移除耗尽实例。 | 复用耐久底层，增加带壳时的替代作用与四类功能装置。Day 5 增加按类型计数的临时供应。 |
| 权限商店 | 现有终端和钱包区分工票与残料。`CampaignShopSystem` 目前负责生成随机权限货架，`CampaignPermanent` 可在本次 Campaign 跨日保留。 | 将权限商店迁移为完整目录与指定装置购买。复用终端、钱包和权限检查，移除该流程的抽取与刷新入口。 |
| 恢复与存档 | `DayCheckpoint` 在空盘 Build 边界做内存恢复。失败重试回滚当次血量、残料与装置，晨间采购可保留。`CampaignWalletSystem` 有会话内通关工票去重。 | 新增跨启动存档。工票、权限及通关领奖记录原子提交，日内失败继续走内存检查点。 |

[GameDays 配置](../Resources/GameDays.json) · [共享盘面](../Resources/BoardLayouts/Day0.json) · [日期状态机](../Scripts/Day/DayFlowSystem.cs) · [安装入口](../Scripts/Simulation/MarbleSimulation.Build.cs) · [ECS 模拟](../Scripts/Simulation/MarbleSimulation.cs) · [耐久](../Scripts/System/DeviceDurabilitySystem.cs) · [现商店](../Scripts/Session/CampaignShopSystem.cs) · [内存检查点](../Scripts/Day/DayCheckpoint.cs)

## 2. 成功条件、原珠计数和结算

1. 第一章以 `GameDays` 的章节默认生产设置启用完整供料。当前设计按每天 100 颗原珠配置。Day 1–6 各一批，Day 7 四批，每批 25 颗。进入生产前，机台通知从同一配置读取目标、原料组成和当日限制。
2. 在 `PrepareDayProduction` 生成当天配额固定的原珠队列。用局种子、稳定 `dayId` 和批次序号确定洗牌顺序。同日重试重置游标并复现原料顺序。批次在原珠数达到边界时切换，已有弹珠继续模拟，同回合的残料、装置、耐久和临时效果连续承接。
3. `ContentSpawnSystem.Launch` 在发射成功提交后推进原珠游标。扣血与推进游标应使用同一成功边界。生成失败、复制、分裂、装置造球与储存后放球都不占原珠配额。`NextSpawnSequence` 可继续作为所有出生球的身份序号。
4. `RoundFlowSystem` 在原珠全部发射后关闭供料并进入 `Draining`。提前达标只更新进度反馈。`CanCashOut` 和 `CashOut` 命令入口按章节设置拒绝提前结算，机台和 HUD 隐藏或禁用对应操作。进入排空后，出口、超时及丢球回收沿用现有路径。
5. 排空后的 `CampaignSettlementSystem` 判定产值和额外教学目标。Day 1 需要经济钉实际入账、价值钉实际加值各至少一次。失败恢复当日初始生产状态，成功进入同一条日结和领奖流程。

第一章的 `defaultProductionFeatures` 和每日 `productionFeatures` 都不启用 `Rush`。`GameDaysLoader` 会合并这两处启用项，实施时应同时检查默认项和每日项。

当前 `AttributeRuntime.Prepare` 会按发射档位改变扣血与球价值，造血工厂也可回血。建议章内原型采用一血一珠，沿用现有发射节奏。基础值继续由累计实扣血量的 0／30／60 阈值决定，100 颗全部以基础价值入出口时理论产值为 125。若保留高档发射，需确认玩家如何在血量限制内补足计划配额。加载阶段应校验配额可达，避免停在供料未完成且血量不足的状态。

[生产准备](../Scripts/Simulation/MarbleSimulation.Day.cs) · [发射提交](../Scripts/System/ContentSpawnSystem.cs) · [发射属性](../Scripts/System/AttributeRuntime.cs) · [RUSH](../Scripts/System/RushSystem.cs) · [提前结算资格](../Scripts/Session/CampaignStateUtility.cs) · [排空流程](../Scripts/System/RoundFlowSystem.cs) · [胜负结算](../Scripts/Session/CampaignSettlementSystem.cs)

## 3. GameDays 与七天内容

沿用 `targetScore`、`boardLayout`、`bloodProgression`、`initialBiomassScrap`、`clearCompanyScripReward`、`morningPrep`、`requiredPegIds` 和 `maxLoadoutTypeCount`。建议用可选配置块扩展 v3 的原料和生产规则。权限商店使用新的目录与解锁配置。以下字段名是实现草案。

| 拟议配置 | 职责 |
| --- | --- |
| `marbleTypes` | 按稳定 ID 定义普通、凝血、滑流、硬化。凝血和硬化共用 `initialShell`，分别取 2 和 6。滑流配置被动反弹参数。特殊血珠用同一类型 ID 找到 `Resources/Marbles/<typeId>/` 下的表现资源包。 |
| `materialBatches` | 每日每批以整数记录各类型的原珠数量。通过校验批次、类型引用及总和生成晨间原料摘要，避免手填比例和实际发射相差。 |
| `deviceUnlocks` | 按 `GameContent.Devices` ID 定义初始可用、通关解锁或工票购买。固定解锁引用稳定 `dayId`。工票项单独配置价格及可选的最早开放日。新增装置默认作为工票项，明确承担教学任务的装置可配置固定解锁。 |
| `successRequirements` | 表达配置目标以外的有效收益要求。Day 1 使用经济钉、价值钉实际生效次数。完整供料来自第一章默认生产设置。 |
| `productionSettings` 与 `trainingStock` | 接入 Day 5 的限量供应，按装置 ID 记录领用数量。仅给通过评审的价格、耐久及效果参数增加章内覆盖。 |

| 天数 | 原型目标 | 原珠数量（普通／凝血／滑流／硬化） | 当日规则与通关奖励 |
| --- | ---: | --- | --- |
| Day 1 | 100 | 100／0／0／0 | 初始经济钉、价值钉，必带且各成功生效一次。通关解锁倍率钉。 |
| Day 2 | 500 | 100／0／0／0 | 倍率联动，复制体可通过工票选购。通关解锁破凝钉。 |
| Day 3 | 500 | 75／25／0／0 | 首次凝血，练习上游破壳。通关解锁强弹器。 |
| Day 4 | 600 | 60／15／25／0 | 首次滑流，练习改变轨迹。通关解锁减速器。 |
| Day 5 | 600，待联调 | 40／30／30／0 | 经济 2、价值 3、倍率 2、破凝 3、强弹 2、减速 2，共 14 件。已有复制体权限时追加 1 件。通关解锁重型破凝器。 |
| Day 6 | 800 | 45／20／15／20 | 首次硬化，最多携带 5 种。重型破凝器是可选处理路线。 |
| Day 7 | 1000 | 35／25／20／20 | 仍限 5 种。四批分别为 `20/5/0/0`、`8/15/2/0`、`5/3/15/2`、`2/2/3/18`。通关记录员工身份和下一章入口。 |

[配置入口](../Scripts/Configuration/GameDaysLoader.cs) · [日期定义](../Scripts/Day/DayDefinitions.cs) · [七天设计稿](MarbleGame_Chapter1_7Days.md#6-七天总体配置)

## 4. 特殊血珠与装置交互

将原料类型与剩余外壳点数保存在球的 ECS 状态。外壳归零后，血珠沿用原速度、位置和价值，继续按无壳珠处理。

| 有效接触 | 带壳血珠 | 无壳血珠（含滑流） |
| --- | --- | --- |
| 固定纯碰撞钉 | 物理反弹，外壳不变 | 物理反弹 |
| 经济、价值、倍率、复制 | 实例扣一次耐久，外壳减 1，该次收益被阻挡。击破最后一点外壳的接触遵守同一规则。 | 沿用现有收益。复制或分裂成功后按装置规则登记耐久。 |
| 破凝钉／重型破凝器 | 分别削减 2 点或清空外壳，实际削壳后扣 1 点耐久。 | 保留物理碰撞，耐久不变。 |
| 强弹器／减速器 | 运动作用生效才扣耐久，外壳不变。 | 运动作用同样可用，滑流珠可获得短时弹性恢复。 |
| 出口 | 原价值走普通出口结算，并统计未破壳出盘比例。 | 正常结算。 |

**接触与耐久。** PhysX 先解算碰撞，`InsideDevices`／`StepDevices` 合并接触报告。ECS 依据活动球、装置实例、接触类型、冷却和访问资格确定一次有效接触。带壳的收益装置在进入收益 API 前提交耐久与削壳，再发反馈。建议把削壳访问与一次性正常收益分开记录。`Trigger`／`TryPrepareTrigger` 可能施加通用倍率，`TryUse` 可能登记 RUSH。削壳分支应复用底层耐久扣除，避免同时授予这些收益。最后一点耐久允许该次即时作用或已接受的持续效果完成，再由现有生命周期回收实例。

**接触排序与子珠。** 现有逻辑按球序号、优先级及目标 ID 排序。同一模拟步内连续命中破凝和收益装置时，验收应覆盖物理顺序与逻辑顺序不同的场景。若实测发生反序，给 `MarbleContact` 补充物理子步顺序及并列规则。复制、分流、装置造球继续走已有提交与回滚，子珠继承已确定的运动属性与来源，外壳为 0。对带壳珠的复制或分裂须在生成前阻挡，避免继承过程绕过外壳。验证现有生成代数、活动珠上限、球寿命及排空超时能限制连锁与长时间滞留。

**滑流与弹性。** `BALL_BOUNCE` 默认是 0，固定纯碰撞钉反弹值是 0.8。`MarbleBody` 目前取球与表面的较大值，因此建议在已有接触修正的被动反弹分量上乘滑流系数。强弹器可借用 `9002` 弹弹的 `Impact`、方向反射及 `Motion.TrySetVelocity`，并设置有限的主动反弹速度。减速器按板面方向缩减下落分量，补充带到期时间的通用弹性修正。最后一点耐久撑完整时长，回合结束、球回收或来源主动移除时清理。滑流有效装置触发次数为普通珠的 40%–60% 是实测调参目标。

**扩展装置审查。** 黑洞可直接结算或吞球，星星灯会应用全盘倍率，造血工厂可以回血。需对已开放装置的 `OnField`、`OnBallUpdate`、延时回调和主动结算确定外壳策略，并保留现有力场按进入计费、储存类按成功释放计费的规则。建议用最早开放日控制首轮教学的可带入范围，完整目录可先展示；具体限制与例外需要确认。

[接触队列](../Scripts/System/ContactResolutionSystem.cs) · [碰撞去重](../Scripts/Physics/PhysX/MarblePhysicsBridge.Content.cs) · [碰撞修正](../Scripts/Physics/PhysX/MarbleBody.cs) · [Lua 上下文](../Scripts/System/DeviceContactContext.cs) · [复制实现](../Scripts/System/DeviceCopy.cs) · [分裂实现](../Scripts/System/DeviceSplitBatch.cs) · [Lua API 与耐久规范](Device_Lua_API.md)

### 特殊血珠的外观设计

三种特殊血珠都保留普通血珠的红色球芯。在机台视角下，用外壳的材质、轮廓和滑流的短尾迹区分珠型。壳层和高光贴合球体尺寸，玩家看到的接触边缘与现有碰撞半径一致。

| 珠型 | 初始外观 | 状态反馈 |
| --- | --- | --- |
| 普通血珠 | 沿用现有红色球体材质，作为对照。 | 沿用现有得分和装置飘字。 |
| 凝血珠 | 红色球芯外包一层暗红半透明薄壳，略带不规则纹理，能看见里面的球芯。 | 2 点壳时完整，剩 1 点时出现一条明显裂纹。归零时薄壳碎开，露出原球芯。 |
| 硬化血珠 | 暗红、不透明的块状厚壳，表面较哑光，壳块边缘带浅红高光。 | 6–5 点显示少量裂纹，4–3 点显示开裂与缺口，2–1 点显示大片壳层松脱。受击时闪一下裂纹，归零时壳块碎开。重型破凝一次清壳时直接播放完整破裂。 |
| 滑流血珠 | 光滑红色球芯带一道青白高光带。静止时可凭高光带辨认，运动时带短透明尾迹。 | 尾迹随移动变化。减速成功时尾迹缩短，可叠一次短促高光提示；特效时长由已提交的运动状态驱动。 |

外壳挡住常规收益时，显示裂纹或碎屑反馈。普通收益继续用现有飘字。破壳只改变表现资源的壳层，血珠在原位置继续运动。

[现有普通球材质](../Materials/Mat_Marble.mat) · [现有血珠表现接口](../Scripts/System/MarbleAppearanceSystem.cs)

#### 资源包与表现 Lua

参照装置的目录方式，每种特殊血珠各有一个资源包。`GameDays` 通过类型 ID 引用资源包，同类血珠在各天共用同一套资源。

```text
Resources/Marbles/<typeId>/
    manifest.json
    metadata.json
    prefab.prefab
    main.lua
```

- **资源引用。** `manifest.json` 声明版本及三个资源文件的相对路径。`metadata.json` 保存显示名称、简介，以及可选的原料通知图标。外壳点数和滑流参数由 `GameDays` 原料定义提供。
- **Prefab。** 使用 Unity 原生 Prefab 管理球壳网格、材质、裂纹节点、尾迹和粒子挂点。通过现有 `MarbleAppearanceSystem` 与 `MarbleAppearanceView` 将它挂在池化球体的表现层。共享球体继续承载 `MarbleBody`、刚体与球形碰撞体。球壳碎片和尾迹仅在表现层运行。
- **Lua。** 每包预留 `main.lua`，首版可为空。复用现有 `.lua` 导入器，后续从已提交的球生成、削壳和破壳事件开放 `OnSpawn`、`OnShellChanged`、`OnShellBroken` 等表现回调。脚本读取位置、珠型和壳值变化，调用播放粒子、闪光或控制尾迹的表现接口。外壳、碰撞、速度、收益与耐久由当前 ECS、PhysX 和装置 Lua 处理。
- **生命周期。** 破壳事件只在壳值首次从正数降到 0 时发出。复用球体前恢复材质和壳层并清空尾迹，回收时取消属于该球的延时特效。滑流子珠保留类型并开始自己的尾迹，已破壳珠的子珠直接显示裸露球芯。缺少表现资源、关闭渲染或 Lua 出错时采用默认球体表现或跳过特效，保证结果和耐久一致。

验收时在同一机台视角对照四种珠型，核对轻壳与重壳的裂纹阶段和破壳反馈，以及滑流的静止高光和运动尾迹。同一池化球体连续承载不同珠型时，材质、粒子和尾迹不串到下一颗。验证三个资源包的 Prefab、Lua 引用以及关闭表现后的相同模拟结果。

[装置清单示例](../Resources/Devices/9034/manifest.json) · [Lua 导入器](../Editor/DeviceLuaImporter.cs) · [血珠表现视图](../Scripts/Physics/PhysX/MarbleAppearanceView.cs) · [血珠对象池](../Scripts/Physics/PhysX/MarblePhysicsBridge.Pool.cs) · [Unity 尾迹清理](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/TrailRenderer.Clear.html)

## 5. 权限商店、存档与实训

- **目录与解锁。** 复用现有晨间终端、背包和钱包。完整目录按 `GameContent.Devices` 展示。工票装置灰锁时显示名称、简介和该装置的工票价格，玩家选中后定向购买。关卡装置显示通关条件，随当天成功结算自动解锁，且没有工票购买操作。已解锁装置可按当日规则加入背包，生产时再用残料安装实例。
- **配置与入口迁移。** 用 `deviceUnlocks` 提供状态和价格，替换 `GameDays` 的 `shopDrawCost`、`shopOfferCount`、`shopRandomPool` 等权限抽取字段。终端打开时读取完整目录。购买命令按装置 ID 校验价格、工票余额、开放日和当前权限，随机种子与稀有度都不参与权限解锁。
- **跨启动保存。** 新建版本化的章节进度记录，以 `sequenceId` 和稳定 `dayId` 保存工票余额、购买权限、通关及领奖记录、恢复入口。购买和通关奖励作为整笔事务提交，成功落盘后刷新 ECS 和 UI。写入失败保留完整旧状态及重试入口。建议跨启动恢复到晨间或已提交的下一日，途中失败由 `DayCheckpoint` 恢复当次生产。
- **临时库存。** 从现有 `TryPlanInstallation` 接入按类型计数的免费配额，安装成功才扣一件。失败拖放保留库存，损坏后可补领剩余实例。Day 5 不开放残料加购、出售和退回套现，重试复原配额，日结清理实例及余额。机台卡片复用现有分页显示剩余份数。复制体只有在已有使用权限时才列入可领取供应。

[权限与选择](../Scripts/Day/DailyLoadoutSystem.cs) · [钱包](../Scripts/Session/CampaignWalletSystem.cs) · [终端界面](../Scripts/UI/ShopUI.Daily.cs) · [安装提交](../Scripts/Simulation/MarbleSimulation.Build.cs) · [机台操作与卡片](../Scripts/UI/DiegeticMachineUI.cs)

## 6. 冲突、数值风险与待确认方案

| 项目 | 现状或风险 | 建议与备选 |
| --- | --- | --- |
| 基础装置参数 | 经济钉 `9033` 为 2 残料／12 耐久，效果是 +1 残料并将球价值减半。价值钉 `9034` 为 3／10，+3。Multi Ding `113` 为 4／14，×1.5。复制体 `9018` 为 23／20，保留原珠并生成一颗 0 价值子珠。 | 优先复用当前定义。经确认后把设计稿的差异调到章配置。Day 1 两钉按当前价格合计 5，按设计价格合计 13，初始残料至少应可成功安装两钉。 |
| Day 2 顺序示例 | 现有出口将基础值与累计倍率相乘。即使设为 ×2，两种摆放顺序的同一颗命中球都按 `(1+3)×2=8` 结算。 | 保留统一计算，教学以两种收益装置的命中联动为主。若保留经济钉减半，也可用经济与价值的作用演示顺序差异。保留 5／8 示例需要先批准计分规则变更。 |
| Day 5 的 600 分 | 现有参数下，RUSH 关闭且无复制体，三枚价值钉最多贡献 90，两枚倍率钉最多给单球 ×2.25。用 `（125+90）×2.25` 得到宽松理论上界 483.75，实际还受带壳损耗与碰撞率限制。 | 共同调试实训耐久、倍率及库存，或下调实训目标。以玩家未购买工票装置的路径证明可达。 |
| Day 6–7 的破凝压力 | 硬化珠需要 6 次普通、3 次轻破凝或 1 次重破凝有效碰撞。Day 7 末批有 18 颗硬化珠，一台 10 耐久重型破凝器最多处理 10 颗，也可能被轻壳消耗。 | 对照轻破凝配运动控制与重破路线，覆盖补装、破壳率、耐久和未破壳结算。若目标超出合理布局的表现，先验证下修目标的效果。 |
| 盘面、批间节奏与目录开放 | 现盘面两排固定钉，设计稿示意三排。现有生产中支持补装空位。反复回弹、复制链、临时加成和局外购置可能放大收益或跳过教学。 | 先用现盘面、连续批次及补装完成原型。确认是否要求三排、强制批间停机或完好装置换位，并确认可选装置开放日和工票价格。 |

[装置现值](Device_Overview.md) · [出口计算](../Scripts/System/ContentSettlementSystem.cs) · [实训和考核配置](MarbleGame_Chapter1_7Days.md#day-5公司设备实训)

## 7. 实施顺序与验收

按熟悉项目的一位 Unity 开发估算，复用现有 UI 和占位 Prefab，共约 **17–28 人日**。其中新增血珠资源包加载、池化表现挂载和 Lua 回调预留约 1–2 人日，计入第 3 阶段。正式模型、材质与破裂特效另估。滑流物理和全目录兼容是主要工期变量。

Day 1–2 的完整供料可先独立验证。权限商店随第 2 阶段的完整目录一并启用。

| 阶段 | 涉及文件与资源 | 人日 | 验收标准 |
| --- | --- | ---: | --- |
| 1. Day 1–2 和完整供料 | `GameDays.json`、`GameDaysLoader.cs`、`DayDefinitions.cs`、`MarbleSimulation.Day.cs`、`ContentSpawnSystem.cs`、`RoundFlowSystem.cs`、`CampaignSettlementSystem.cs`、结算命令及 UI | 2–3 | 同盘面跑通两日，章配置关闭 RUSH。提前达标且还有原珠时，结算命令被拒绝。发完后等最后一颗衍生珠离场才结算一次。Day 1 缺任何一项教学收益时无法过关。 |
| 2. 权限目录与存档 | `GameDays.json`、`GameDaysLoader.cs`、`CampaignShopSystem.cs`、`CampaignWalletSystem.cs`、`DailyLoadoutSystem.cs`、`DayFlowSystem.cs`、`MarbleSimulation.Shop.cs`、`ShopUI.Daily.cs`，新增章节存档模块 | 3–5 | 完整目录三态正确。选择指定工票装置只解锁该 ID，关卡装置达标后自动解锁且不扣工票。权限商店无抽取与刷新操作，打开目录和购买不改变玩法随机状态。工票不足、重复购买、重复通关、保存失败及重启恢复均通过。 |
| 3. 外壳、破凝与血珠资源包 | 球 ECS 状态、`DeviceScriptSystem.cs`、`DeviceContactContext.cs`、基础收益装置 Lua、破凝与重型破凝装置包、`MarbleAppearanceSystem.cs`、`MarbleAppearanceView.cs`、血珠资源加载与凝血／硬化表现包 | 3–5 | 实盘验证 2／6 点外壳、最后一击、耐久为零、无壳碰撞、固定钉、同帧接触、分裂继承及出口结算。两种壳层可辨，破壳反馈各一次，禁用表现或 Lua 异常时模拟结果一致。 |
| 4. 滑流和运动控制 | `AttributeRuntime.cs`、`IMarblePhysicsCommands.cs`、`MarbleBody.cs`、`DeviceMotionApi.cs`、强弹器与减速器装置包、滑流表现包 | 2–3 | 匹配输入下滑流轨迹可辨识，运动装置改善触发机会。最后一次有效减速作用完整，时效和移除清理符合约定。滑流高光与尾迹可辨，回收后再次使用的球体无残留特效。 |
| 5. Day 5–6 | `ProductionSettings.cs`、`MarbleSimulation.Build.cs`、`DayCheckpoint.cs`、终端和机台快照 | 2–3 | 实训在无工票装置时可通过。失败放置不扣库存，失败重试恢复，换日清理。第六种装置不可携带，同种可安装多件。 |
| 6. Day 7 与反馈 | 原珠游标、`DayRuntime.cs`、`MorningPrepController.cs`、`DiegeticMachineUI.cs` | 2–3 | 四批均为 25 颗，重试复现顺序，批次间耐久和余额连续。最后一批发完且盘面清空后自动结算。 |
| 7. 兼容与平衡 | `GameContent.json`、各装置 `manifest.json`／`metadata.json`／`device.json`／Prefab／Lua、`Device_Lua_API.md`、内容指南与现有测试 | 3–6 | 新装置目录、耐久、出售限制和 Lua 行为通过回归。Day 6–7 各验证至少两条合理构筑，覆盖重破和轻破凝配控制的方案。 |

验证分为配置与结算的 EditMode 用例、真实 PhysX 的 PlayMode 用例。成批实测记录每种血珠的有效装置作用次数、停留时间、平均产值、破壳率、装置耗损和漏出比例。固定种子用于复现配额与脚本路径，多种子用于评估物理和难度分布。特别检查达到目标后仍要发完全部原珠、最后一颗子珠延迟出盘、发射失败、余额不足、重复结算以及无渲染反馈时的行为。

[配置验证入口](../Editor/Validation/GameDaysValidation.cs) · [日期 EditMode 用例](../Tests/Day/EditMode/DayFrameworkTests.cs) · [场景 PlayMode 用例](../Tests/Day/PlayMode/DaySceneTests.cs) · [装置 PlayMode 用例](../Tests/Day/PlayMode/DeviceSimulationTests.cs)
