# Driver Host 与本机 IPC v0.1

> 状态：已实现
> 关联：[ADR-004](../../decisions/ADR-004-named-pipe-driver-ipc.md)、[TASK-008](../../tasks/TASK-008-driver-host-ipc.md)
> 实现项目：`Device.DriverHost` + 公开 `Device.Driver.Sdk`

## 1. 进程边界

- 驱动运行在独立 Driver Host 进程
- `DriverHostSupervisor` 负责启动、就绪握手、标准输出/错误收集、受控停止和异常清理
- `RemoteDriverEndpoint` 实现 `IDriverEndpoint`
- Host 在本地保存 Device Instance 和连接信息；客户端只发送 InstanceId 与调用数据，不发送完整驱动包或 SecretRef
- 测试使用真实 x86 TestDriver apphost，证明外部进程路径不是内存模拟

## 2. 线协议

采用 Named Pipes：

```text
4-byte little-endian payload length
UTF-8 JSON payload
```

- 单帧最大 1 MiB
- 握手校验 ProtocolVersion、ContractVersion、DriverId、DriverVersion
- 普通请求一连接一响应
- Event Subscription 使用独立长连接
- Heartbeat 使用独立周期请求

消息类别：Handshake、Connect、Disconnect、Health、Invoke、Cancel、Subscribe、Event、Heartbeat、Shutdown、Error 及对应 Result。

## 3. 调用结果映射

| 场景 | 结果 |
|---|---|
| 管道连接或握手失败 | HostUnavailable / 不健康 |
| 请求尚未开始写入即失败 | HostUnavailable + Certain |
| 请求开始写入后断线，包括部分帧 | Indeterminate + Unknown |
| Host 返回明确业务错误 | DriverError + Certain |
| Heartbeat 失效 | 停止新调用，Health 返回不健康 |

普通响应同时校验 MessageId 和响应 Kind，避免将其他响应误认为当前调用结果。

## 4. Supervisor 生命周期

- 启动进程后在 StartupTimeout 内反复执行就绪握手
- 进程提前退出时返回 ExitCode 与标准错误
- Stop 优先发送 Shutdown，超时后清理测试/托管进程
- Host 在调用中途退出时，调用方进程不崩溃，在途请求返回 Indeterminate
- 进程重启后不得默认假设设备物理状态已经恢复

## 5. 当前边界

- 首版只实现 Named Pipes，没有同时实现 TCP/gRPC 等多套传输
- 普通请求未做连接复用和多路复用，优先保证生命周期清晰
- 大对象、图像和高吞吐流式数据不属于本协议
- 真正的 Simulator Driver Package 全量迁移由 TASK-009 开始
- 动态调试 UI 由 TASK-010 实现

## 6. 已执行验证

- 长度前缀与 Unicode JSON 单元测试
- 非法超大帧拒绝
- 真实外部进程 Connect / Health / Invoke / Event / Disconnect
- 调用中途 Kill Host，返回 `Indeterminate + Unknown`
- 主调用方进程保持可用
