# Station Bundle 版本发布与回滚 v0.1

> 状态：已实现
> 关联：[TASK-020](../../tasks/TASK-020-station-bundle-publishing.md)、[ADR-007](../../decisions/ADR-007-station-bundle-release.md)
> 实现：`Station.Bundle`

## 1. Draft / Release / Active

- Draft：调用方提供的 StationBundle 数据
- Release：通过完整校验和 FlowCompiler 后写入的不可变版本
- Active：指向当前已验证 Release 的 `active.json` 指针

发布和激活是两个独立动作，发布不会自动替换当前 Active。没有任意热更新。生产可显式启用 Bundle 的 AllowList/RSA-SHA256 信任验证，见 [Security / Secret / Trust v0.1](Security-Secret-Trust-v0.1.md)。

## 2. 不可变 Release 内容

每个 Release 包含：

- StationBundle JSON
- 每个 Flow 的 ExecutionPlan JSON
- publication.json：StationId、Version、BundleSha256、PlanHashes、PublishedAtUtc、Actor
- 按 StationId 分目录保存的版本历史

```text
{root}/{stationId}/versions/{version}/
  station-bundle.json
  execution-plan-{flowId}-{flowVersion}.json
  publication.json
{root}/{stationId}/active.json
{root}/{stationId}/history.jsonl
```

## 3. 发布与兼容性报告

发布前通过 `FlowCompiler.CompileAll` 使用真实 Driver Capability Document 校验：

- Alias、DriverVersion、ContractVersion
- Action/Schema/单位/输出绑定
- DAG、SubFlow、ResourceKey 和补偿

`GetCompatibilityReportAsync` 返回：

- BundleSha256
- DriverPackageLock 列表
- 每个 Flow 的 PlanHash
- Compatible 状态和错误列表
- Semantic Profile 兼容性告警（缺少 Profile 的 Alias 或私有扩展）

同一 Version + 同一 BundleHash 重复发布是幂等的；同一 Version + 不同 Hash 拒绝，避免原地修改 Release。

## 4. 激活与回滚

激活和回滚前重新验证：

- BundleSha256
- 每个 ExecutionPlan 的 PlanHash
- Bundle/Plan 文件是否被篡改
- 目标版本是否存在且完整

文件写入使用临时文件 + 原子替换；每个 StationId 有独立发布锁，避免并发产生半套配置。

激活失败不会覆盖旧 Active。回滚只指向已存在的完整 Release，并记录 `RolledBack` 和 `RollbackOfVersion`。

## 5. 活跃 Run 的版本边界

Run 使用启动时取得的 ExecutionPlan。后续 Draft、Release 或 Active 切换不会修改该 Plan 对象。

测试已验证：v1 Plan 启动后发布并激活 v2，运行中的 wavelength 参数仍为 v1 的 1550，而不是 v2 的 1600。

## 6. 当前边界

- 不提供任意热更新；需要停止当前 Run 后再激活新的生产版本
- 文件版本库不是分布式一致性存储，生产多实例需要独立的共享版本服务
- 兼容性报告只针对已发布且文件完整的 Release；篡改或不完整版本会拒绝而不是返回 Compatible=true
