# 每日内容制作指南

`Assets/Resources/GameDays.json` 配置每日目标分、通关奖励和每日内容。基础发射和战役参数直接在 [GameBalance.json](../Resources/GameBalance.json) 中编辑。测试用日期、分数和行为保存在 `Assets/Tests/Day` 的夹具中。

## 增加 Day

| 位置 | 字段与含义 |
| --- | --- |
| 根对象 | `schemaVersion` 为 3，`sequenceId` 是固定序列 ID，`days` 按 `order` 排序。`startingCompanyScrip` 控制新 Campaign 的工票初始值，默认 0。可配置 `deviceUnlocks`、`defaultProductionFeatures`、`events`、`rules` 和 `campaignRuleIds`。 |
| `days[]` | `dayId` 唯一，`order` 为唯一正整数，`targetScore` 范围为 1 到 `Marble.MaxRoundScore`。`boardLayout` 指定盘面 JSON。可用 `eventIds`、`ruleIds` 引用当天行为和规则，`morningPrep` 定义房间前置目标。 |

根对象的 `defaultProductionSettings` 定义生产规则，每天可用 `productionSettings` 覆盖个别字段。规则包括 `deviceSupply`（库存实例 `OwnedInventory`、已选种类 `SelectedTypes`、实训配额 `TrainingStock`）、`installDuringProduction`、`destroyExhaustedDevices`、`allowDeviceReturn`、`allowDeviceSale` 和 `clearDevicesOnDaySettlement`。使用残料安装时，可省略 `currency` 或填写 `BiomassScrap`。当天的 `initialBiomassScrap` 设置起始残料。`skipMorningPrep` 默认关闭。开启时，由状态机确认已预选的背包并进入生产，预选类型须满足最低数量要求。

当天配置 `marbleSupply` 时启用完整供料。原珠总量取清单内 `count` 的合计，日初血量须覆盖总量。每次成功发射一颗原珠并扣 1 血，全部原珠和衍生珠离场后自动结算。省略清单时使用普通珠与常规供血规则。

### 原料类型、外壳与弹性

在 `GameDays.json` 顶层用 `marbleTypes` 登记特殊原料的 `typeId` 和 `initialShell`。`normal` 是内置的无壳类型。`passiveBounceScale` 可选，取值 0～1，缺省为 1。球与固定钉和装置碰撞时，系数乘在已合并球与表面系数的被动反弹分量上。

当天用 `marbleSupply` 依次列出原珠。每项填写已登记的 `typeId` 和正整数 `count`，并可指定 `baseValue`。发射器从上到下发完一项再进入下一项。同一 `typeId` 可以重复出现，各项各自指定基础价值。晨间简报按球种汇总当天的配置数量。

成功提交发射时同时扣血并推进原珠游标。`SessionSnapshot.OriginalMarblesLaunched` 记录原珠进度，`MarbleSupplyCount` 是清单总量。各料段共用同一生产回合的盘面、耐久、残料、分数和场内效果。当天重试复原初始盘面及供料游标，并复现顺序。

在 `Resources/Marbles/<typeId>/` 放置 `manifest.json`、`metadata.json`、原生表现 Prefab 和 `main.lua`。Prefab 将壳层、无壳表层或尾迹挂到共用球体上。无壳表层在 `MarbleShellView` 勾选 `Show Without Shell`。Lua 环境提供 `assert` 和 `error`，球回池时释放脚本和播放状态。

仅替换球体材质可参考 [rush/manifest.json](../Resources/Marbles/rush/manifest.json)。`surfaceOnly` 设为 `true`，Prefab 根节点的渲染器引用独立的共享材质，保留普通血珠的网格，去掉刚体和碰撞体。运行时共用球体和物理组件，回池时还原普通材质。`main.lua` 沿用普通球的默认行为，无需编写每球回调。`rush` 只由爆发生成，无需配置供血仪表。

RUSH 使用独立的 [Surface.mat](../Resources/Marbles/rush/Surface.mat) 和 [Rush Blood Bead Shader](../Art/Shaders/Marbles/MarbleGoldSand.shader)。复用时，复制材质并在新类型的表现 Prefab 上引用它。球心应在网格原点，网格半径为 0.5，运行时按直径等比缩放。材质写入不透明深度，血液透光和[内部亮片](../Art/Shaders/Marbles/RushBloodGlitter.hlsl)在球内计算。

| Inspector 分组 | 调节方法 |
| --- | --- |
| Blood Volume | `_BloodColor` 控制深血色。`_BloodAbsorption` 和 `_BloodDensity` 越大，球心和深处亮片越暗。`_SubsurfaceColor`、`_SubsurfaceStrength` 控制散射颜色和强度。 |
| Wet Surface | `_SurfaceSmoothness` 控制高光宽度，`_ReflectionStrength` 和 `_FresnelStrength` 分别控制整体反射和掠射角反射。 |
| Suspended Gold | `_GoldColor` 控制金色。`_GlitterDensity` 设为 0 可关闭亮片。`_GlitterSize` 和 `_GlitterSizeVariation` 调整尺寸及差异。`_GlitterHighlightStrength` 和 `_GlitterRoughness` 调整反光强度和范围。`_InternalSoftness` 只柔化深处颗粒。 |
| Viscous Flow | `_FlowSpeed` 设为 0 可静止观察内部视差。`_FlowStrength` 控制流动扰动，`_ClusterStrength` 控制聚集程度。 |

`GameDays.json.marbleTypes[].extraDeviceDurabilityCost` 是每次有效装置使用的额外耐久成本，允许 0～10000 的整数，默认 0。`corrupted` 配置为 1，基础物理属性沿用普通珠。复制、分流和分裂继承当前珠型与成本。过滤器 `9041` 将当前污染珠恢复为普通珠。`metadata.json` 设置安装价和耐久，`device.json` 的 `Strength` 设置每批净化上限，`Value` 设置每批回收量。同一固定步内相邻的净化接触可合并，默认每次净化 1 颗、回收 1 份残料。

### 机台供血管道与换料

在 `TestScene` 的 `DiegeticMachineUI.BloodAnchor` 下可选中 `SupplyManifold`。左侧试管显示实时血量占容量的比例，补血时液位回升。横管中每条 `marbleSupply` 记录占一个储液段，长度按该条原珠数占全天总量的比例分配。每次成功发射原珠后，仪表读取 `MarbleSnapshot.OriginalMarblesLaunched`，从左端排出对应长度的液体。机身铭牌同时显示血量、当前料段序号与名称、下一颗的基础价值，以及全天发射进度。

出口铭牌显示下一段原料和当前料段剩余颗数。原料即将改变时，剩余 5 颗出现 `!`、阀门灯慢闪、下段管口发亮，剩余 2 颗变为 `!!` 并加快呼吸。阈值在 `ScoreListener` 的 `Batch Warning At` 和 `Batch Imminent At` 调整。短料段直接进入适用等级。切到新类型时，阀门转过四分之一圈，试管同步换料。同类型相邻条目保留各自的卡扣、序号和基值。最后一段显示 FINAL，发满后显示 EMPTY，场内弹珠继续结算。盘面底部的 `ReturnGrate` 标记得分口，长度与宽度取自布局的得分区触发器。

**给新血珠配置仪表外观**

1. 在 `Resources/Marbles/<typeId>/` 放入该血珠的表现 Prefab、Lua、manifest 和 metadata。普通珠沿用机器的基础球 Prefab。文件夹名与玩法中的 `typeId` 一致。
2. 复制同类血珠的 `Gauge.mat`，选用 `Marbles/Blood Pipeline/Liquid`。设置表中材质参数。每种血珠可以使用自己的流纹贴图。
3. 在 manifest 指定的 `metadata.json` 填写 `name`、`description` 和 `"gaugeMaterial": "Gauge.mat"`。可选 `shortName` 用于小铭牌与晨间简报，可选 `"gaugeIcon": "Icon.png"` 引用同目录的换料预告图标。
4. 将新 `typeId` 登记到 `GameDays.json.marbleTypes`，并加入目标日期的供料表。管道、左侧试管、预告和警示灯均按类型查找同一份外观。缺失表现材质时使用 `Resources/BloodGauge/Default.mat`，诊断按类型缓存。

| 液体材质参数 | 用途 |
| --- | --- |
| `_Tint`、`_Ink` | 液体底色与悬浮物颜色 |
| `_Hatch` | X 为轴向密度，Y 为环向斜率，Z、W 分别混入折线和交叉纹样 |
| `_FlowSpeed`、`_PatternTex` | 流动速度与可选平铺纹理 |
| `_Suspension` | 悬浮颗粒浓度，决定液体中暗色凝团的可见程度 |
| `_Inclusions` | 有色颗粒的可见程度，污染珠使用黄绿色颗粒 |
| `_WarningColor` | 该原料即将进入时的灯色与管口亮色 |

硬件资产集中于 `Art/UI3D/BloodPipeline/`。两个 FBX 位于 `Models/`，玻璃、金属、漆面和灯罩材质位于 `Materials/`，URP Shader 位于 `Shaders/`。可替换的原生 Prefab 位于 `Prefabs/Resources/BloodPipeline/`。模型在 Blender 4.3 制作并导出 FBX，Unity 的 Model Importer 已绑定各部件材质，导入项目资产时无需启动 Blender。

液柱使用封口圆柱，消耗由独立 Transform 驱动，长度、当前段和预警通过 `MaterialPropertyBlock` 逐段设置。玻璃使用单面透明与掠射高光，阀门使用脚本旋转。

### 血珠 Lua 回调

带壳包的三个回调都接收 `typeId, x, y, z, initialShell, previousShell, remainingShell`。坐标是物理解算后的位置，出生时两项剩余值相同。

| 回调 | 返回值 |
| --- | --- |
| `OnSpawn` | 裂纹档位。默认从 0 开始。 |
| `OnShellChanged` | 裂纹档位、受击闪光秒数。 |
| `OnShellBroken` | 壳屑飞散秒数。壳值首次归零时，在 `OnShellChanged` 之后调用一次。 |

裂纹档位 `0` 到 `3` 分别对应初始壳层、主裂纹、额外裂纹与小缺口、大缺口。薄壳使用档位 0 和 1。省略档位时沿用当前档位，缺省或非正的时长跳过对应播放。Lua 异常后停用本球脚本，球壳可见性仍跟随 ECS 壳值。硬化珠的裂纹分档和时长在资源包脚本中调整。 [hardened/main.lua](../Resources/Marbles/hardened/main.lua)

尾迹包的 `OnSpawn(typeId)` 返回常规尾迹保留秒数和开始发射尾迹的最低速度。限时弹性修正生效时，`OnPassiveBounceChanged(typeId, remainingSeconds)` 返回缩短后的尾迹保留秒数和播放秒数。无壳表层可沿用壳层签名配置 `OnSpawn`，污染珠用档位 0 显示颗粒材质。 [corrupted/main.lua](../Resources/Marbles/corrupted/main.lua)

`SessionSnapshot.UnbrokenShellExitRatio` 以从盘面出口离场的初始带壳原珠为分母，以仍有壳值的珠数为分子。计分、入池和排出口均纳入，寿命到期及装置内部消耗走各自的清理路径。另可从 `ShellMarblesExited` 和 `UnbrokenShellMarblesExited` 读取原始计数。

`successRequirements` 可为单日追加通过条件。每项用 `deviceId` 指定装置，`benefit` 取 `BiomassScrapCredited` 或 `MarbleValueIncreased`，`minimumCount` 为至少生效的次数。第一章 Day 1 要求 `9033` 实际入账和 `9034` 实际加值各至少一次。重试时清空产量和收益进度。

IDs 区分大小写，允许 1 至 120 个 UTF-8 字节并要求首尾无空白。菜单 `Marbles ECS → Validate Day Configuration` 检查配置字段、重复 ID、冲突顺序、事件、规则与行为类型。可用 `GameDaysLoader.Parse` 在测试中从字符串加载同一 Schema。

每次尝试结算一个生产回合。弹珠排空且达标后，按 `clearCompanyScripReward` 发放工票，同一个 `dayId` 只到账一次。权限目录模式会同时保存通关、工票和固定解锁。失败重试恢复 `initialBiomassScrap` 和盘面起始状态，保留晨间已提交的权限、工票支出和背包选择。随机商店的货架和抽取次数也随当日重试保留。

权限目录章节的最后一天可配置 `employeeQualificationOnClear`。通关事务一并保存正式员工身份和第二大关入口状态，写入成功后可从 `Controller.Day.IsFormalEmployee` 和 `Controller.Day.ChapterTwoUnlocked` 读取。章节存档版本 2 保存这两个字段，版本 1 可继续从晨间或已完成的章节恢复。版本 1 已完成考核时，从既有通关记录恢复资格，下一笔正常保存使用版本 2。

场景逻辑在 Controller 就绪后调用 `TryStartConfiguredDayCampaign`。调用者也能用 `TryStartDayCampaign` 安装已校验的定义。显示当前状态时读取 `Controller.Day`，以展示时读取的 `Version` 提交起床、结算和休息完成命令。清空日期后，配置仍可校验，显式启动会报告未配置。

`defaultProductionFeatures` 和各日的 `productionFeatures` 取并集，可配置 `Rush` 和 `GamblingWheel`。版本 3 自动接入装置安装，局外抽取由 `shopEnabled` 控制。第一章在 Day1 至 Day6 逐日启用 `Rush`，Day0 保持关闭。`marbleTypes` 注册 `rush` 类型，日常供料 `marbleSupply` 不包含它。使用版本 2 的库存关卡可设置 `clearCompanyScripReward` 和 `initialBiomassScrap`，并使用其原有布置流程。

### 开局血量与基础价值

`GameDays.json` 的 `defaultInitialBlood` 设置每日开局血量和回血上限。供料条目的 `baseValue` 是这段原珠出生时的 `BALL_BASE_VALUE`，可为属性定义范围内的小数。省略时沿用血量阶段或游戏默认基值。

血条预览下一颗原珠的基础价值，切到更高价值时会高亮并提示「升值」。双生和三重分裂钉的子珠复制母珠当前价值。经济钉将命中球的当前价值减半并产出一份残料。

旧配置仍可读取 `defaultBloodProgression` 与单日的 `bloodProgression`。供料条目省略 `baseValue` 时，沿用当天的旧价值曲线或 `GameContent.json` 的属性默认值。

### 背包与权限目录

配置 `deviceUnlocks` 后，终端按 `GameContent.Devices` 展示完整目录。`defaultCompanyScripPrice` 为正整数，应用于未单独配置的工票项。`entries` 用 `deviceId` 指定装置，并用 `method` 指定权限来源。

| `method` | 配置方式 |
| --- | --- |
| `Initial` | 初始可用。第一章配置了经济钉 `9033` 和价值钉 `9034`。 |
| `DayClear` | 填写 `clearDayId`，引用指定日期的稳定 `dayId`。倍率钉 `9040` 引用 Day 1 的 `day0`。 |
| `CompanyScrip` | 可用 `companyScripPrice` 覆盖默认价，可用 `earliestDayId` 指定最早开放日。复制体 `9018` 的原型价为 2 工票，开放日为 Day 2 的 `day1`。其他工票项目前默认 3 工票。 |

权限目录每天默认允许从全部已解锁类型中选背包，可用 `unlockedPegIds` 收窄当天可携带范围。`requiredPegIds` 从初始权限选出必带类型。工票购买保存后的晨间入口以及通关保存后的下一日入口会随配置启动恢复。

`requireMorningPrepBeforeLoadout` 开启时，玩家首次进入当天需读完晨间简报才能打开终端。同日重试时，纸条可选读，终端可直接打开。Day 7 简报从 `marbleSupply`、`targetScore` 和 `maxLoadoutTypeCount` 显示原料汇总、指标及携带限制。生产中按已确认的种类安装，每件独立付费并消耗耐久。

`TrainingStock` 每天用 `trainingStock` 配置单件装置的 `deviceId` 和正整数 `count`。日初按使用权限生成当天配额，标记 `requiresPermanentPermission` 的单件须已有存档永久权限。终端确认清单后可在机台免费安装，成功提交才扣除一件。实训期间采购、出售和收回均关闭。耗尽的实例按原有规则移除，重试恢复初始配额与盘面，通关清空当日配额、实例和残料。Day 5 按此规则提供 14 件，已有复制体权限时增加一件。

采用随机商店的序列继续使用以下每日字段。背包容量、选择模式和生产钱包字段也适用于权限目录。

| 每日字段 | 配置方式 |
| --- | --- |
| `unlockedPegIds` | 当天候选池。从 GameContent 选用具备放置体积的类型，成套装置按套安装计价。 |
| `defaultPegIds` | 随机商店模式的当日免费权限，填写候选池中的 ID。 |
| `requiredPegIds` | 从免费权限选出开局预填且必带的类型。 |
| `minLoadoutTypeCount` / `maxLoadoutTypeCount` | 确认时最少携带的种类数和可携带上限，最少默认 1。允许配置最少为 0。 |
| `loadoutSelectionMode` | `Manual` 由玩家选择。`AutoSelectAvailable` 在必带类型之后，按候选池顺序预填可用类型至容量；玩家仍可编辑并确认。 |
| `initialBiomassScrap` / `clearCompanyScripReward` | 当天开局的血肉残料和达标工票奖励，均为非负整数。 |
| `shopEnabled` / `shopCurrencyType` | 开关及抽取货币。抽取货币固定为 `CompanyScrip`，关闭抽取的日期仍可打开装置选择。 |
| `shopOfferCount` / `shopDrawCost` / `shopSelectionLimit` | 每架最多货位、每次抽取工票价、当天最多抽取次数。 |
| `shopGuaranteedPegIds` / `shopRandomPool` | 先放保证出现的未授权类型，再从随机池补满。省略随机池时使用候选池中除免费类型外的装置。 |
| `shopRarityWeights` / `shopRandomSeed` | 稀有度权重按普通、罕见、稀有、传奇顺序填写，默认 60/30/7/3。种子为可选的抽样偏移，使用同一 Campaign 随机流，每个货位推进一次。 |
| `pegPermissionScope` | `CampaignPermanent` 跨日有效，`DayOnly` 仅当日，`RunOnly` 在成功结束本次生产时到期。同日重试沿用已付费的抽取记录和所获权限。 |
| `shopRefreshCost` | 可选付费刷新工票价。仍有货架外的未授权类型且可继续抽取时，允许刷新。 |

装置位于 `Resources/Devices/<id>/`。各日新装和补装的初始耐久与终端、生产物品板显示的耐久均取自装置 `metadata.json` 的 `durability`。`biomassScrapPrice` 配置残料安装价，旧包省略时取同稀有度的默认安装价。`device.json` 管理弹性和 Lua 参数，`manifest.json` 可引用同目录的 PNG 图标。新 ID 加入 `GameContent.json.Devices` 后会进入权限目录。使用每日候选池的日期可按需要加入该 ID。

### Board Layout

在 Unity 打开 **Marbles ECS → Board Layout Editor**。选 `Pin`、`Collision Pin`、`Score Zone` 或 `Random Zone` 后在 2D 盘面上点击放置。`Collision Pin` 以浅蓝色显示，只参与物理碰撞和装置占位检查。用 `Select` 点击或拖动对象，在右侧面板修改属性或删除。`Board Surface` 可引用待使用的 `BoardPlacementSurface`。未选择时预览采用 TestScene 的默认尺寸。

`Save` 或 `Save As` 将 `.json` 存到 `Assets/Resources/BoardLayouts/`。在 `GameDays.json` 的日期条目填写例如 `"boardLayout": "Day0.json"`。子目录可用相对路径。重新进入 Play 时会加载新配置。省略 `boardLayout` 的日期使用场景自带的盘面。

`(0, 0)` 是左上角，`(1, 1)` 是右下角。`y` 沿斜面向下，`x` 是该行从左至右的宽度比例。`radius`、`width`、`depth` 和 `triggerHeight` 用 Unity 单位，触发区从盘面沿法线向上延伸。保存和每日启动时会检查对象的整个轮廓是否位于盘面内。

| JSON 条目 | 属性 |
| --- | --- |
| `pins[]` | `x`、`y`、`radius`。效果钉可配置 `scoreMultiplier`。设 `collisionOnly: true` 创建纯碰撞钉，其效果字段会被忽略。纯碰撞钉的反弹取 `0.8` 和弹珠当前 `BALL_BOUNCE` 的较大值。 |
| `zones[]` | `type` 为 `Score` 或 `RandomScore`，另有 `x`、`y`、`width`、`depth`、`triggerHeight`、`multiplier`、`flatScore`、`priority`、`scoreStackEnabled`。开启 Gambling Wheel 时，`RandomScore` 把分数存入转盘。关闭时直接结算。 |

每份布局的 `schemaVersion` 为 `1`，`pins` 和 `zones` 可为空数组。第一章共用 `Day0.json`，包含两排共 9 枚半径为 `0.10` 的纯碰撞钉和底部一个普通得分区。配置布局会替换场景原有钉子与得分区，使用原有斜面、边墙和排球区。

### Morning Prep

每项 `morningPrep` 需要唯一 `objectiveId`、`type` 和 `anchorId`。`ReadNote` 额外需要显示的 `text`。在 TestScene 的 Morning Prep 对象上，`Surface` 指定物件摆放位置，`Interaction` 可指定玩家靠近的独立交互点。Day0 的 `desk` 绑定到弹珠机右侧平台。玩家在机台旁的终端按 E 选装置并确认。完成纸条后去机台正面按 E 进入 Build，拨动开关进入 Playing。两个生产阶段都可从物品板点击类型后落位，或直接拖到盘面。

## 增加 Event 和 Action

在 `events[]` 声明 `eventId`、`trigger` 和非空的有序 `actions`。可用 `priority` 提高执行顺序。事件策略为 `OncePerAttempt` 或 `EveryOccurrence`，省略时采用 `OncePerAttempt`。可选的 `condition` 对象用 `type` 和 `parameters` 引用已注册条件。Action 条目也需要 `type`，`parameters` 是由该类型定义和校验的可选字符串。

可用的 Trigger 是四个外层阶段各自的 `Entered` 和 `Exited`，以及 `BuildEntered`、`PlayingEntered`、`DrainingEntered`、`ShopEntered`、`RoundSettled`、`ProductionSucceeded`、`ProductionFailed`、`DayRetried`、`DayCompleted`。`ShopEntered` 在玩家于 Morning Prep 打开商店时触发。成功从生产进入当天结算时用 `DaySettlementEntered`。需要处理发射到排空这一回合的结果时，用 `RoundSettled`。完成休息的通知在当天作用域结束前派发。

编写行为时，在 `DayBehaviorRegistry` 以稳定的类型键注册 `RegisterAction<T>` 或 `RegisterCondition<T>`。类型注册负责把参数字符串转换为不可变的参数值，并在加载时报告非法参数。将同一套注册传入运行入口和验证脚本。新增正式类型时，可在 `GameDaysLoader` 的默认注册创建处加入项目的公共注册。Action 可从 `DayActionContext.Notice` 读取阶段和尝试信息，并通过 `RemoveRules(sourceId, scope)` 移除准确来源的规则。同步动作返回 `Task.CompletedTask`，异步动作返回真实的完成任务并响应取消令牌。Unity 与玩法调用保持在模拟主线程。

## 增加 Rule 和 Feature

`rules[]` 每项有唯一 `ruleId`、`type` 和 `scope`。Campaign 级规则由根对象的 `campaignRuleIds` 引用。其它规则由对应日期的 `ruleIds` 引用。

| 作用域 | 激活与回收 |
| --- | --- |
| `Campaign` | 序列开启时激活，跨 Day 保持，序列结束时回收。 |
| `Day` | WakeUp 之前启动，离开当天或重试时回收。 |
| `Phase` | 需要指定 `phase`，进入这个外层阶段时激活，退出动作完成后回收。 |
| `Temporary` | 需要提供正整数 `durationTicks`。进入 Production 后激活，持续指定的生产固定步数。 |

通用 `Attribute` 类型用 `attribute` 选择现有 `GameAttribute`，用 `operation` 选择有权限的 `Add`、`Multiply` 或 `Set`，用必填数值字段 `value` 和可选 `priority` 传入修改参数。作用域由 Day 层管理，对数值的合并、运算次序和限幅继续使用属性定义。

需要独立生命周期时，用 `RegisterFeature<T>` 注册类型和参数校验。工厂每次激活构造新的 `IDayFeature`。在 `Activate` 注册所需服务或订阅，在 `Deactivate` 停止响应，在 `Dispose` 释放运行资源。订阅与可能创建的 ECS 实体都要归到相同的作用域。Feature 的快照扩展应从明确的组件和持久数据建立，场景投影在恢复时重建。运行及恢复的边界说明见 [每日挑战运行架构](DayFramework_Architecture.md)。
