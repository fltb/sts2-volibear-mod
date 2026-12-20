# 兼容层 V1 实施记录

这份文档记录第一批已经落地的兼容层接口和验证边界。

## 版本配置

`compat/profiles.json` 是渠道、游戏接口、BaseLib 和编译常量的唯一配置源。`tools/compat.py` 在构建和验收前检查以下内容。

- 根清单、稳定版清单、PBE 清单和 profile 使用同一个 Mod 版本。
- 渠道最小游戏版本与 profile 相同。
- BaseLib 版本与 profile 相同。
- 指定游戏目录的 `release_info.json`、managed data 和 BaseLib DLL 都存在。

```bash
python tools/compat.py inspect --channel pbe
python tools/compat.py inspect --channel pbe --game-dir /path/to/SlayTheSpire2
python tools/compat.py verify --channel pbe --scope affected
```

没有指定游戏目录时，报告会把游戏检查标成 `NOT_RUN`。它不把静态元数据当成实机验收。Steam 客户端更新后当前本机是 0.115.0 / 5b7e59a8。旧的 PBE 0.114 profile 会明确拒绝它。现在发布渠道已切换到 `api115`，目标锁定为 PBE 0.115.0 / 5b7e59a8。`api114` 仍作为历史开发 profile 保留。

## 迎战吸收和 0.114 试算

0.114 的 `DamageBlockInternal` 增加 `dryRun` 参数。迎战观察器现在通过 Harmony 的 `__args` 判断这个参数。

- 旧版两参数调用没有 dry-run 标记，保持原来的吸收记录。
- `dryRun=false` 计入实际吸收。
- `dryRun=true` 不计入迎战吸收。

这样 `GetDamageResults` 的试算不会再把吸收、`Taken`、反击牌和完成响应重复计算。现有领域的 DamageResult 受限能力仍按 `NativeWriteShape` 报告。因为 0.114 已在伤害结果定稿后提交 HP 和格挡，暂不把提交阶段改写成新的精确蒸汽拦截点。

## 补丁就绪边界

`Core/PatchPlan` 提供进程内的 readiness gate。Mod 初始化开始时状态为不可用，所有必需模块和诊断安装完成后打印 `PATCH_PLAN ready=true` 并提交。初始化失败会保持不可用。

第三方入口只在这个 gate 提交后返回领域状态，避免其他 Mod 在沃利贝尔尚未完成安装时读取半成品状态。

## 第三方 V1 查询

`Volibear.Interop.V1` 只提供无副作用查询。

```csharp
bool HasPersonalDomain(Creature player)
bool ShouldSuppressEnemySummon(Creature summoner)
```

`ShouldSuppressEnemySummon` 只适用于活着、仍在当前战斗中的敌人和普通有利召唤。第三方仍然负责执行自己的原生行动、清理和回合推进。V1 不接管复活和战斗结束判定，也不按 Mod 名称判断行为。

V1 的不兼容变化使用新版本入口，例如 `V2`。可选依赖方在所有 Mod 初始化完成后按精确类型和签名绑定。缺失 V1 时继续自己的原版行为。

## 已执行检查

- 兼容配置、依赖归档、完整启动报告、发布包和开发交付工具检查共 71 项 Python 测试通过。
- `tools/compat.py verify --channel pbe --scope affected` 通过 68 项兼容静态检查。
- 迎战 dry-run 策略夹具通过 4 项断言，并已接入 `tests.test_engage_adapter`。
- PatchPlan 和 PatchModulePlan 独立夹具通过 3 + 4 项断言，并已接入 `tests.test_patch_plan`。
- 原生接口差异工具编译通过。Steam 最新公开测试程序集为 0.115.0，使用 `CompatProfile=api115` 的生产源码编译已通过，只有 2 条既有可空参数警告。独立 0.115 启动也已通过初始化门禁，日志包含 `BUILD_GATE`、`CONTENT_OK cards=89`、`COMPAT_SUMMARY failures=0`、`PATCH_PLAN ready=true`、`LOAD_OK` 和完整 `COMPAT_SCAN`。该启动结果为 `degraded`，唯一声明受限能力是 Steam 蒸汽爆发中途精确伤害归属，原生形状为 `0/0/1/0/0/1`。跨平台音频路径归一化后，完整 open PCK 资源构建也通过了 stage、import、export、pack compatibility、effects 和 audio profile 检查。隔离 0.115 的 `content` 和 `api` headless 场景也分别通过，包含真实运行时隔离、Mod 初始化、89 张内容和 API dump 断言。游戏内迎战、存档和多人仍未运行。当前发布渠道已按最新版 0.115.0 运行。0.114.0 只保留为历史迁移 profile，不再作为当前 Steam 目标。
