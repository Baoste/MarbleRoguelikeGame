# 血珠回路 / Blood Marble

Unity **2022.3.62f3c1 + Entities 1.0.11 + URP 14.0.12** 的三维弹珠游戏，实现每日挑战、生产回合、达标结算、统一开奖、权限商店、布置、Rush、Prefab 与 Lua 装置。

药物状态：2026-10-22：旧药物系统已移除，后续将用 Lua 重新实现。当前没有药物商品、初始库存、服药入口或药效计时；本次未接入新的 Lua 药物系统。

## 开始游戏

1. 使用 Unity 2022.3 打开本项目，等待导入完成。
2. 运行 `Scenes/TestScene.unity` 从第一章 Day 1 开始。屏幕变亮后用 WASD 行走，按住鼠标右键转视角。到弹珠机右侧平台按 E 读纸条，在旁边的终端确认今日背包，再到弹珠机正面按 E 进入机台。
3. 安装装置后拨动开关开始生产。按空格发射，用 A / D 或滑条移动发射口。每天发完 100 颗原珠，场内血珠全部出盘或回收后自动结算。
4. 当天生产成功后按 E 完成当天结算，再按 E 结束休息。当天失败会重新开始 Morning Prep。制作入口见 [每日内容制作指南](DayFramework_Content_Guide.md)。
5. Day 1 目标为 100 分，经济钉要实际产出残料，价值钉要实际增加血珠价值，两项各至少一次。Day 2 目标为 500 分，可使用倍率钉。


在 Unity 中使用 **File → Build Settings → Build** 打包 Windows 版。输出位置可选在项目根目录的 `Builds/BloodMarble/BloodMarble.exe`。分享试玩版时，复制整个 `BloodMarble` 文件夹。修改游戏配置 JSON 后，重新构建即可更新试玩程序。

| 操作 | 作用 |
|---|---|
| 空格 / 持续发射按钮 | 连发；单发按钮只发一颗 |
| 抽血档位滑条 | 在可调档位的独立机台调整每珠耗血、尺寸和质量 |
| A / D、方向键或位置滑条 | 横移发射口，也可启用自动往返 |
| 按住左键拖动，松手 | 在盘面空位安装装置。库存模式可依其配置移动、收回或出售 |
| 拖动时按 R、右键或 Esc | R 旋转预览，右键或 Esc 取消拖动 |
| 机台开关 | 布置完成后开始生产。第一章的开关显示原珠供料进度 |
| 重新开始整局 | 独立机台重置总分、血肉残料、库存和布局 |

## 商店界面

在晨间靠近 `Shop Terminal`，按 E 打开装置选择。终端显示装置说明、耐久和安装价。每个列表可滚动。点击目录里可携带的装置即可加入或移出背包，也可以点击背包里的装置移出。按 Esc 或点「确认背包」确认并返回房间，携带数量不足时终端会提示补选。按 E 或点「返回房间」可暂时离开终端。

终端使用 `Art/Fonts/ShopChineseSDF.asset` 和动态中文后备字库 `ShopChineseFallback.asset`。Unity 菜单 **Marbles ECS → UI → 修复装置终端字体** 更新终端字体引用。

## 本版规则

- 普通得分区即时计分。启用转盘的关卡可累计奖池并统一开奖，具体赔率见 [数值表说明](Balance.md)。
- 公司工票来自通关奖励，用于在开放商店的日期购买装置使用权限。永久权限和余额可跨日使用。
- 血肉残料来自日初配置和装置效果，用于盘面安装。日结清理当日残料和设备，失败重试恢复日初盘面和残料。
- 第一章每天以一血一珠供料。Day0 关闭 RUSH，Day1 起开启[按实际生产得分触发的 RUSH](Balance.md)。供料完成并排空后检查最终分数和当日额外条件，通关时发放工票。

## 策划调数值

直接编辑 [Resources/GameBalance.json](../Resources/GameBalance.json) 中的 `Marble` 和 `Campaign`，调整基础发射参数、血量、库存上限和通用战役规则。每日目标分、通关奖励和盘面选择在 [Resources/GameDays.json](../Resources/GameDays.json) 配置。保存后重新进入 Play 以加载新数值。

字段说明见 [数值表说明](Balance.md) 和 [每日内容制作指南](DayFramework_Content_Guide.md)。

## 盘面血迹

在 `Scenes/TestScene.unity` 选中 **GameController → Marble Game Controller → Blood Stains**，Play 中也可调节。所有血珠共用这组表现参数。

| 参数 | 默认值 | 调节效果 |
|---|---:|---|
| Max Opacity | 0.58 | 限制最浓处的着色比例。血珠或数字不够清晰时优先调低，现有血迹立即生效 |
| Blood Color | #78151D | 调整血迹基色，保留盘面纹理和原有光照 |
| Brush Width | 0.35 | 新血迹宽度占珠径的比例 |
| Deposit Strength | 0.12 | 调整每段移动的沉积量。降低后需要更多次滚过才会变深 |
| Width Variation / Edge Noise | 0.20 / 0.14 | 分别调整新血迹的宽度起伏和边缘细节 |
| Brush Wetness / Wet Smoothness | 1 / 0.90 | 前者调整新血迹写入的湿润度，后者控制液膜反光的锐度 |
| Mask Resolution | 1024 | 遮罩长边像素数。修改后按盘面比例重建空白遮罩 |

回收血珠或进入 RUSH 时保留血迹。新生产日、同日重试和独立机台重开时由 `MarbleGameController.ClearStains()` 清空。关闭 **Enabled** 会恢复原材质并释放资源，再次开启从空白盘面开始。

**Board Renderer** 指向主机网格，盘面和外壳共享原始材质。绘制使用碰撞面的局部 Z、X 和梯形边界，采样时还会检查表面高度和朝向。物理子步提供每段的两个端点，表现层在 LateUpdate 批量提交。Profiler 中的 `BloodStains.Draw` 只计入更新遮罩的 GPU 命令。可在 Test Runner 中搜索 `BloodStain` 运行裁剪、浓度、回收和重置验证。

## 代码结构

| 路径 | 职责 |
|---|---|
| `Scripts/Marbles/Rules/` | 独立于 Unity 的数值规则、配置定义与校验 |
| `Scripts/Marbles/Component/`、`Launcher/Component/`、`Player/Component/`、`Session/Component/` | ECS 数据；每个组件独立文件 |
| `Scripts/System/`、`Scripts/Session/*System.cs` | 发射、效果、计分、回收、生产结算、商店、布置规则 |
| `Scripts/Simulation/MarbleSimulation.*` | 独立 Entities World、固定步编排、输入和只读快照 |
| `Scripts/Physics/PhysX/` | Rigidbody、对象池、碰撞上报、触发区扫掠补检 |
| `Scripts/Presentation/` | 场景构造、盘面投影、相机、分文件 HUD 和交互 |
| `Scripts/Simulation/MarbleGameController.*` | Unity 生命周期和唯一物理驱动 |
| `Scripts/Configuration/` | 游戏 JSON 加载、校验和装置资源目录 |
| `Tests/Day/EditMode/`、`Tests/Day/PlayMode/` | 真实 Entities 规则测试、真实 PhysX 和场景集成测试 |

ECS 组件和 Buffer 持有玩法状态。MonoBehaviour 采集输入、展示快照和桥接 PhysX，物理姿态由 PhysX 更新。系统由独立 World 的编排器显式调度，以确保物理前后事务顺序。

## 验证

Unity 菜单 **Window → General → Test Runner**，分别运行 EditMode 和 PlayMode。具体结果见 [验证记录](Validation.md)。

这是使用基础几何和程序界面的功能首版。后续可在此基础上制作正式美术、适配其他发布平台，以及扩展工作簿里的机制。
