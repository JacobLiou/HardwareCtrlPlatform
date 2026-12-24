# ADR-004：首版 Driver Host 使用 Named Pipes 与长度前缀 JSON

- 状态：Accepted
- 日期：2026-12-24
- 关联：[TASK-008](../tasks/TASK-008-driver-host-ipc.md)、[目标架构](../docs/architecture/架构设计.md)

## Context

目标架构要求驱动运行在独立进程，隔离 x86 COM、Native SDK、崩溃和第三方实现。首版运行在 Windows 本机工位，不需要开放 TCP 端口，也不需要同时实现多种 IPC。

## Decision

首版采用：

- 独立 Driver Host 进程
- Named Pipes 本机传输
- 4 字节小端长度前缀 + UTF-8 JSON DTO
- 普通请求一连接一响应，避免首版多路复用竞争
- Event Subscription 使用独立长连接
- Heartbeat 使用独立周期请求
- 握手校验 ProtocolVersion、ContractVersion、DriverId 和 DriverVersion
- 请求是否开始写入作为完成确定性的分界：握手失败为 HostUnavailable；请求开始写入后断线（包括部分帧）为 Indeterminate

首版最大单帧 1 MiB。大对象、图像和高吞吐流式数据不在本协议内隐式支持，后续需要独立流式契约。

## Consequences

- 实现简单、连接生命周期清晰，适合本机控制动作 MVP。
- 每请求建连的开销高于复用连接，后续只有在真实性能数据证明需要时才演进为复用/多路复用。
- 驱动可以是非 .NET 实现，只要遵守同一帧格式和 DTO。
- 不在协议中传输完整驱动包或 SecretRef；Host 在本地解析实例和凭据。

## Verification

- 实际外部进程完成握手、连接、调用、事件和断开。
- 进程在调用中途退出时，在途请求返回 Indeterminate，主进程不崩溃。
- Heartbeat 失效后停止新调用并暴露不健康状态。
