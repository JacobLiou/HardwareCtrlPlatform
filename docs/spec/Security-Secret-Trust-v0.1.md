# RBAC / Secret / Package Trust v0.1

> 状态：已实现
> 关联：[TASK-023](../../tasks/TASK-023-security-and-signing.md)、[ADR-010](../../decisions/ADR-010-rbac-secret-trust.md)
> 实现：`Station.Security`

## 1. 角色与最小权限

| 操作 | Operator | Engineer | Maintainer | Admin |
|---|---|---|---|---|
| Production Start/Write | ✓ | ✓ | ✓ | ✓ |
| Acknowledge Alarm | ✓ | ✓ | ✓ | ✓ |
| Debug Invoke / Configure |  | ✓ | ✓ | ✓ |
| Shelve Alarm |  | ✓ | ✓ | ✓ |
| Publish Bundle |  | ✓ | ✓ | ✓ |
| Activate / Rollback |  |  | ✓ | ✓ |
| Install Driver / Manage Secrets |  |  |  | ✓ |

默认本地身份是 `local-operator / Operator`，用于保持本地生产 Start 的可用性，不代表企业身份认证。生产环境应通过受控身份服务提供角色，不能把默认角色当作安全登录。

授权入口包括 Plugin Debug Invoke/Attach、Production Start、Alarm Acknowledge/Shelve、Studio Publish/Activate/Rollback 和 SecretAdministrationService。拒绝和允许都写入 `security-audit.jsonl`，包含 Actor、Role、Operation、Resource、RequestId，不包含 Secret 值。

## 2. SecretRef 与凭据边界

支持 Provider：

- `Environment`：读取指定环境变量
- `Dpapi` / `WindowsDpapi`：Windows DPAPI 加密文件，默认 CurrentUser，可选 LocalMachine

DPAPI SecretStore 只写受保护字节，不写明文 Secret。SecretRef 文件名是安全引用段，不是 Secret 内容。

`SecretRefResolver`：

- 按 SecretName 和 InstanceId 检查访问边界
- 每次解析写入 `secret-audit.jsonl`
- 访问拒绝、缺失和解析失败都有审计
- SecretAdministrationService 的 Set/Delete 仅 Admin 可执行

`FlowStationWorkflow` 按节点 InstanceId 解析 SecretRef，Secret 值只进入 RunContext。`InvocationContext.SecretValues` 带 `[JsonIgnore]`，仅用于本地错误审计脱敏，不进入 Driver 请求 JSON。FlowNodeTrace、Session 和普通导出只保留脱敏文本。

失败、取消和超时节点现在也保留脱敏 InputText，避免排障时只看到错误而看不到参数。

## 3. 驱动包信任

`DriverPackageCatalog.Scan` 可注入 `IDriverPackageTrustPolicy`：

- `Disabled`：仅用于开发，验证描述符哈希，不要求签名
- `AllowList`：必须匹配预置的 `driverId@version → SHA256`
- `RequireSignature`：必须有 `signature.json`，使用 RSA-SHA256 和策略中预置的受信公钥

包内自声明公钥不被信任。篡改、哈希不匹配、未知签名者或无效签名都会拒绝扫描，且不产生部分注册。

## 4. Station Bundle 信任

`StationBundleFileStore` 可注入 `IBundleTrustPolicy`：

- 激活/回滚前重新验证 Bundle 哈希
- RequireSignature 模式要求 `bundle-signature.json`
- `StationBundleSigner` 使用 RSA-SHA256 对 Bundle JSON 签名
- 未签名激活被拒绝，签名有效后才能激活

发布和激活仍是独立动作，激活失败保留上一完整 Active。

## 5. 配置边界

默认 `PackageTrust:Mode=Disabled` 只是本地开发边界。生产应显式配置 AllowList 或 RequireSignature，并提供受控的信任公钥/哈希来源。

Secret 不写 `appsettings.json`、Station Bundle、日志、Trace、Session 或普通导出。真实企业密钥管理、身份提供者和密钥轮换不在本地 DPAPI 实现中虚构完成。

## 6. 已执行验证

- Operator 可 Start，不能 Shelve/Publish/Install，拒绝有审计
- Admin 可执行高风险操作
- DPAPI 往返成功，文件不含明文
- Environment Provider 和按实例拒绝有审计
- Flow SecretRef 参数、Trace、Audit 和请求 Context 脱敏
- 包 AllowList、签名、篡改和扫描部分注册测试
- Bundle 未签名激活拒绝、签名后激活成功
- 实际 WPF Studio Operator 发布被拒绝并留下 PublishBundle=false 审计
