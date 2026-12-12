# 运行时调试控制台

按 **F1** 打开或关闭窗口，输入指令后按回车。输入 `help` 查看插件列出的命令。窗口默认隐藏，打开期间游戏继续模拟。关闭后松开按键和鼠标，游戏恢复接收输入。

**指令直接影响正式章节存档。** `day.set` 和 `day.restart` 写入晨间恢复入口。`store.unlock_all` 永久授予装置权限。通关仍按正式流程记录奖励和进度，重玩已通关日期不会重复领工票。跳过的日期不会自动记为通关。读写冲突或保存失败时拒绝本次跳转或授权，并在控制台显示原因。

章节存档沿用 `Application.persistentDataPath/Chapters/chapter-campaign.json`。血量、分数、血珠、残料和装置损耗遵循原有局内生命周期，按正常规则参与结算。时间倍率、免血耗和无限耐久都是运行时开关，原始配置保持不变。

## 启用方式

Unity Editor 进入 Play 模式即启用。Windows、Linux 和 macOS 独立构建仅在启动时读取一次可执行文件同目录的 `debug.json`。macOS 的可执行文件位于应用包的 `Contents/MacOS/`。

```json
{
    "enabled": true
}
```

使用 JSON 布尔值。文件缺失、不可读、格式错误、字段缺失或值为 `false` 时，游戏不会创建控制台、注册项目指令或监听 F1。修改后重启游戏。发布时请保持可执行文件目录中没有启用的 `debug.json`。

## 指令

| 示例 | 作用与限制 |
| --- | --- |
| `game.speed 2` | 设置时间倍率，范围 0.1 到 4，使用 `game.speed 1` 恢复正常速度。 |
| `game.state` | 显示日期和回合的状态、最近一次转换、尝试次数、血量、分数和暂停状态。 |
| `day.info` | 显示当前日期配置、盘面、原珠序列、分数目标和额外通关条件。 |
| `day.set day3` | 按 `Resources/GameDays.json` 的 `dayId` 切换，经退出和进入流程重新准备盘面。首日是 `day0`。 |
| `day.restart` | 通过日期状态机恢复当天检查点。已结束的章节从当前日期重新开始。 |
| `blood.set 80` | 发射或排空期间设置当前血量，范围为 0 到当前容量。血量不足以发射时会进入排空。 |
| `blood.infinite true` | 发射不消耗血量，仍受原珠配额限制。传 `false` 关闭。 |
| `ball.spawn clotted 3` | 发射阶段从发射口逐颗生成额外血珠。数量为正整数且不能超过盘面剩余容量。不会扣血或消耗原珠配额。 |
| `ball.clear` | 在发射或排空期间取消未完成的生成批次并回收盘面血珠。清除本身不计分、不回血，排空后仍会正常结算。 |
| `store.unlock_all` | 授予当前章节目录内全部装置的永久使用权限。背包容量和实训配给规则继续生效。 |
| `device.repair_all` | 生产阶段恢复现有装置的耐久。已经销毁的装置无法修复。 |
| `device.infinite true` | 启用无限耐久。传 `false` 后恢复原有限额及已有损耗。 |
| `economy.residue.add 100` | 生产阶段增加正整数数量的局内血肉残料，按钱包上限反馈实际入账数量。 |
| `economy.score.set 500` | 发射或排空期间设置本回合分数，范围为 0 到配置上限。达标后仍须满足当天其余条件并完成结算。 |
| `ecs.info` | 统计当前模拟 World 的实体总数、血珠和装置实体数。 |

普通血珠使用 `normal`。其他类型来自 `GameDays.json` 的 `marbleTypes[].typeId`。输入未知类型时会列出当前配置的可用 ID。

涉及模拟的命令先显示带编号的「已提交」，再由控制器在物理步之间处理。请以同一编号的「已完成」「执行失败」或「已取消」为准。生成批次在固定步执行，发射口连续阻塞约两秒模拟时间会结束该批次并报告实际生成数量。切换场景或回合时，旧请求不会转发给新的游戏实例。

## 维护

项目通过 UPM 固定使用 [Unity In-game Debug Console v1.9.1](https://github.com/yasirkula/UnityIngameDebugConsole/releases/tag/v1.9.1)。`Resources/DebugTools/DebugConsole.prefab` 继承插件预制体。UI、日志、补全和参数解析由插件提供。

`Scripts/DebugTools/` 是单独的运行时程序集。`DebugBootstrap` 负责启动、注销和请求反馈。`DebugConsoleInput` 负责 F1 和输入拦截。新增命令时在相应的 `Commands/` 文件中调用 `DebugBootstrap.Add` 注册委托，由入口统一清理。游戏模块只提供业务接口及物理步之间的更新事件。

回归用例位于 `Tests/Day/EditMode/DayFrameworkTests.Console.cs` 和 `Tests/Day/PlayMode/DaySceneTests.Console.cs`。
