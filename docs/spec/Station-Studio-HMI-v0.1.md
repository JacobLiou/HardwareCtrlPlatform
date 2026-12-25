# Station Studio 与最小生产 HMI v0.1

> 状态：已实现
> 关联：[TASK-021](../../tasks/TASK-021-station-studio.md)、[Station Bundle Publishing v0.1](Station-Bundle-Publishing-v0.1.md)、[Station Flow Runtime v0.1](Station-Flow-Runtime-v0.1.md)
> 实现：`Station.App/Production`

## 1. Studio 工作区

Studio 只编辑 Draft，提供四种工作面：

- Structured：节点表格编辑 NodeId、Kind、Alias、Action、Next、DependsOn、Branch、ResourceKey
- Canvas：基础节点画布，复用同一 StudioFlowNodeItem 集合
- Bundle JSON：同一 Draft 的 JSON 表示
- Releases：不可变版本、Activate、Rollback 和 Compatibility

结构化、Canvas 和 JSON 最终都转换为同一个 FlowDefinition，并经过同一个 `FlowContractValidator + FlowCompiler`，不存在两套校验逻辑。发布时还会根据 Alias 的 Semantic Profile 生成兼容性错误或告警。

`ProductionDriverHostManager` 只负责生产 Driver Endpoint 生命周期，HMI 不包含 COM、UDL ProgID 或设备专用分支。

## 2. 生产 HMI

Production 页面提供：

- Active Version、FlowId/Version、当前状态
- Start / Abort / Reset
- Acknowledge / Shelve 报警互锁
- NodeId、Status、Action、Driver、RequestId、耗时和错误 Trace
- Session 保存状态

Start 使用启动时 ExecutionPlan，并在展示 Completed 前等待本地 Session 保存完成。

## 3. Draft / Release / Active 边界

`StationBundleBootstrapper` 在首次启动时发布并激活默认 Simulator Bundle。Studio 后续发布和激活不会修改正在运行的 Plan：

- 运行中收到 Reload 请求只排队
- 当前 Run 完成后才重新加载 Active Plan
- SubFlow 使用 Active Bundle 中预取的版本化 Plan，避免 UI 线程 async-over-sync

## 4. 已执行验证

- 真实 Production 初始化并运行 Active Bundle
- Studio 发布、激活、回滚更新生产版本
- 运行中激活 v2，当前 wavelength 仍使用 v1 的 1550，完成后切换到 v2
- Structured/Canvas 共用非法 Action 校验和修复结果
- 非法 Bundle 在发布前聚合错误并拒绝
- Alarm 互锁拒绝 Start，Shelve 后允许运行
- 真实 ProductionDriverHostManager 启动/停止两个 Driver
- 实际 WPF Production 页面 Shelve 后 Start，显示 Succeeded
- 实际 Studio 页面显示 Structured/Canvas/JSON 编辑区

## 5. 当前边界

- Canvas 是有限节点画布，不提供任意低代码 UI、自动布局或设备专用面板
- 默认验收使用 Simulator Bundle；真实 UDL 仍以 TASK-013 的证据边界为准
- 默认本地 Operator 可 Start，但 Publish/Activate/Rollback 等高风险操作按角色授权并写审计
- 生产多工位共享版本库需要后续独立版本服务，当前为本地 Station Bundle Store
