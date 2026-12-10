# 属性与装置实现

2026-10-22：旧药物系统已移除，后续将用 Lua 重新实现。当前没有药物商品、初始库存、服药入口或药效计时；本次未接入新的 Lua 药物系统。

## 配置与使用

- `Resources/GameContent.json` 配置属性、内容规则和启用装置的 ID。装置资源位于 `Resources/Devices/<id>/`。半径、质量、基础分、弹性、发射速度、寿命、Rush 和赌博等属性不再叠乘旧数值；完整对应关系见 `Balance.md`。
- `Resources/GameBalance.json` 只保留血量、抽血档位、发射间隔、容量、阶段及战役参数，不再保存重复属性、`Devices`、`Drugs`、`Board`、`Zones`。
- 盘面由场景手工搭建，区域在 `MarbleZone` 和 Trigger Collider 中配置；网格和间距在 `MarbleGameController.GridSize/PlacementClearance` 配置，固定钉避让检测 `PlacementObstacleRoots` 下实际启用的非 Trigger Collider。`TestScene` 已绑定 `PhysicsRoot/MarblePins`，完整迁移说明见 `Balance.md`。
- `Resources/GameContent.json` 保存 30 个属性定义和内容规则；其中 `Devices` 是游戏加载的数字 ID 列表。添加或停用装置时编辑此列表。
- `GameBalanceLoader` 加载基础配置、属性配置和 ID 指定的装置目录，装置列表直接引用会话内容目录；运行会话深拷贝后仍共享该会话的一份目录，避免两份数据不同步。
- 直接编辑 `Resources/GameContent.json` 中的属性和内容规则。装置通过修改制作源并重新打包更新。保存后重新进入 Play 生效。
- 当前 37 种装置位于 `Resources/Devices/<id>/`。Prefab 提供外观和碰撞体，Lua 文件提供玩法。详见 [装置资源](../Resources/Devices/README.md)。放置时按 R 旋转 45°。
- 传送门按一对购买，两门分别放置并共享配对 ID；两门都放置后才可传送。

每日玩法的安装价读取 `metadata.biomassScrapPrice`，工票解锁价由当天的 `shopDrawCost` 决定。允许出售时，按装置实付的血肉残料乘以 `Campaign.SellRatio` 后向下取整并返还。耐久读取 `metadata.durability`（默认 20，-1 无限），开局赠送套数读取 `device.json.StartingCount`。

`Multi Ding` 的定义 ID 为 9040，行为通过 Lua 实现，包内 `StartingCount` 为 0。Rush Ding 已移出当前装置目录。`SourceId` 继续记录原始来源编号。

每台 `Multi Ding` 对每颗球乘以 1.5 一次。猪猪存钱罐每次有效撞击按钱包提供 `1 + 0.1 × floor(血肉残料余额 / 10)`，同一颗球连续获得两次 ×1.2 后得到 ×1.44。得分区使用累计乘积。旧 `Rush Ding` 的概率字段仅为兼容。

## 属性规则

所有属性使用字典上下限；count 属性在最终夹紧后向下取整。
SET 先确定基值，优先级高者胜，同优先级取效果列表中最后一项；之后按 Stack_Rule 执行 ADD、MUL，最后统一夹紧。
BLOOD_COST 是先乘后加；其他可乘属性为先加后乘；分裂数量和穿透次数拒绝 MUL。
效果支持来源 ID、覆盖刷新、到期 tick。全局永久效果跨回合保留，临时全局效果在回合复位时清除。

公开入口：`ApplyAttribute`、`ApplyGlobalAttribute`、`ApplyDeviceAttribute`、`GetMarbleAttribute`、`GetGlobalAttribute`。同来源和属性替换旧效果；这些入口为后续构筑系统提供能力，本次不生成道具。

| 属性 | 生效位置 |
|---|---|
| BLOOD_COST | 出生前计算，每颗球收费；批量生成全部成功才一起扣血 |
| BALL_SPAWN_COUNT | 一次发射生成一排互不重叠的球；不足容量／余额／空间则整批回滚 |
| BALL_BASE_VALUE | 出生、价值装置及最终计分。每日原珠可在供料条目中指定初始 `baseValue` |
| BALL_GAMBLE_VALUE_MOD | 旧兼容属性，保留字典 ID |
| BALL_RUSH_GAIN | 旧兼容属性；当前球贡献从 2 开始，每次有效装置作用 +5，通过 RushContribution API 累积 |
| BALL_RADIUS | 球体半径，使用 Unity 世界单位。发射时按投入倍率的立方根缩放 |
| BALL_MASS | 直接设置实际刚体质量，不再乘抽血量 |
| BALL_BOUNCE | 独立物理材质，支持 0～2。静态或运动学实体装置取球属性和 `device.json.Bounce` 中的较大值。纯碰撞钉取球属性和 `0.8` 中的较大值。边墙等障碍按球属性校正反弹 |
| BALL_FRICTION | 独立材质的静摩擦和动摩擦 |
| BALL_GRAVITY_MOD | 每个 PhysX 子步按该球倍率施加重力 |
| BALL_LAUNCH_SPEED | 直接设置发射速度（m/s），生成后不持续加速 |
| BALL_MAX_SPEED | 出生、装置输出、每个物理子步结束限制速度 |
| BALL_MAGNET_RESPONSE | 磁性球受到装置磁力的倍率；0 免疫 |
| BALL_LIFETIME | 从原始出生 tick 计算清除时刻；子球继承出生时间和寿命期限 |
| BALL_SPLIT_COUNT | 普通圆钉接触时分裂，分裂子球不再自动触发同一个出生分裂效果 |
| BALL_CLONE_VALUE_RETENTION | 通用分裂子球价值比例；装置 Lua 可指定各份价值 |
| BALL_PIERCE_COUNT | 穿过普通圆钉的有限次数 |
| MACHINE_MULT | 单球机器乘区，与既有装置／区域倍率合并后按字典 MaxValue 封顶，当前 100 |
| GLOBAL_MULT | 结算时读取。RUSH 独立提供临时价值 +1 |
| SCORE_BY_SPEED | 入区速度 / 最大速度得到 0～1 权重，对球价值加成 |
| RUSH_DURATION | 旧兼容属性；当前满 666 条值后固定 6 秒，再加触发球的 RushDurationBonus；结束后冷却 3 秒 |
| RUSH_MULT | 旧兼容属性；不再自动乘入 RUSH 得分 |
| RUSH_DECAY | 旧兼容属性；当前条值不衰减，RUSH 每模拟秒倒计时 1 秒 |
| GAMBLE_LOSS_CHANCE / GAMBLE_RETURN_CHANCE / GAMBLE_WIN_CHANCE / GAMBLE_QUADRUPLE_CHANCE | 旧兼容属性，保留字典 ID |
| GAMBLE_POT_VALUE | 旧兼容属性，保留字典 ID |
| DEVICE_TRIGGER_RATE | 机关有效冷却除以触发率，0 禁止触发 |
| DEVICE_COOLDOWN | 装置基础冷却的秒数修正；最低有效间隔为一个玩法 tick |

当前赌博转盘固定为八个等概率档位，奖池按入球得分累计。玩法见 [赌博转盘](Balance.md#赌博转盘)。

总表中的 1 cm 对应 0.01 个 Unity 世界单位。`BALL_RADIUS` 直接填写世界半径，最低发射档默认为 `0.10`，属性下限为 `0.02`。发射档位按投入倍率调整尺寸、质量和基础价值。发射速度使用 m/s。装置可以通过属性效果修改这些数值。

## 装置

| 运行 ID | 装置 | 行为 |
|---|---|---|
| 101 | 增幅塔 | 0.2 世界单位内连线；球从线一侧穿到另一侧才 ×1.2；无总次数上限 |
| 102 | 离心机 | 沿盘面向下输出，速度 +5；每球每装置最多两次 |
| 9039 | 传送门 | 成对购买。传送时保持完整世界速度，每对每球共用两次访问上限。成功传送后锁定该球 0.5 秒。 |
| 104 | 黑色四叶草 | 下一次得分 RUSH 概率 SET 65%，再加肾上腺素等加成；同家族共享一次四叶草检定 |
| 105 | 分流器 | 价值 ≥2 生成两球，价值与体积各半，左右 45°；家族最多两代；不足 2 随机向一侧输出 |
| 106 | 弹板 | 沿装置朝向输出，保留较大速度并限制最大速度 |
| 107 | 增值透镜 | 每次重新穿过价值 ×1.85，无总次数上限 |
| 108 | 资本主义 | 价值 <6 销毁，否则 ×2.70；每球每装置最多两次 |
| 109 | 血穿炮 | 消耗进入的球并累计价值，达到 10 沿盘面 X 形破坏普通圆钉，自身消耗 |
| 110 | 减速带 | 每次进入速度 ×0.7 |
| 111 | 复活吧我的爱人 | 球离场时返还原始血耗；同家族合计只返一次，防止免费复制球重复返血 |
| 112 | 磁磁磁 | 盘面上方排斥、下方吸引磁性球，场半径 0.2；磁球之间不互相施力 |

装置离开后重新进入才再次触发，持续重叠不会每子步触发。传送出口有阻挡时拒绝位移。
血穿炮破坏的圆钉本局保持破坏，重开整局恢复。磁性装置保留类型标记；吸铁石属于本次排除的道具，因此其拖动装置行为不在本次实现范围。

## 药物（待 Lua 重做）

2026-10-22：旧药物系统已移除，后续将用 Lua 重新实现。当前没有药物商品、初始库存、服药入口或药效计时；本次未接入新的 Lua 药物系统。

旧药物定义、库存、使用接口、出生配方与旧药物得分层已删除。通用属性修改、复制/分裂、磁力和碰撞能力继续供装置使用。

## 验证

菜单 `Marbles ECS/Validate Attribute and Content Runtime` 在 Play 模式运行真实游戏系统和独立 PhysX 场景。
批处理入口 `MarblesECS.Editor.GameContentValidation.Run` 创建临时空场景，不保存游戏场景。
覆盖 JSON 属性、装置 ID 列表和 Prefab 来源、属性运算顺序、上下限、概率档位、批量回滚、旧药物输入不可恢复、装置商店、装置效果、传送配对、分裂守恒、复制继承、返血、经济，以及实际重力、限速、穿钉和磁力。

## 当前 RUSH 规则

全盘条值上限 666。普通球贡献 2，每次有效触发装置 +5，底部流失原值入账、得分区 ×1.5 入账。满条进入 6 秒 RUSH，发射免扣血，射速 +5 发/秒，所有球的结算价值临时 +1。RUSH 期间暂停条值入账，到期进入 3 秒冷却，冷却结束后从 0 重新累积。降降火触发球额外延长 5 秒。台球和有锅气的 Lua 规则及迁移 API 见 [装置 Lua API](Device_Lua_API.md)。
