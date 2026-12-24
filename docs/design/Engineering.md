# Engineering（工程化）

「快速搭工位」的三件套：脚手架脚本、一键 publish、CI。目标是把"复制一个新工位"
的成本压到一条命令。

## 新建工位：`New-Station.ps1`

```powershell
.\New-Station.ps1 -Name FtthStation          # 复制模板 + 改名 + 入 sln + 构建验证
.\New-Station.ps1 -Name FtthStation -SkipBuild  # 跳过构建验证
```

做了什么：

1. 复制 `src/Station.App`（排除 `bin/obj`）到 `src/FtthStation.App`——**同目录深度**，
   所有 `ProjectReference` 相对路径原样有效；
2. 重命名 csproj，全文替换 `Station.App → FtthStation.App`（命名空间 / x:Class /
   AssemblyName / RootNamespace），写入 `DisplayName=FtthStation`、
   `StationId=ST-FTTHSTATION`；
3. `dotnet sln add`（进入 `src` 解决方案文件夹，继承 `src/Directory.Build.props` 的 x86 约束）；
4. 构建一次验证（UTF-8 无 BOM 重写，不破坏源码里的非 ASCII 字符）。

之后：改 `Workflow/TemplateStationWorkflow.cs` 为真实流程，按需调整
`Devices / Tags / Alarms / Upload` 配置。

## 一键发布：`Publish-Station.ps1`

```powershell
.\Publish-Station.ps1 -Name FtthStation            # Release / win-x86
.\Publish-Station.ps1 -Name FtthStation -Configuration Debug
```

- 输出到 `publish/FtthStation/`，入口 `FtthStation.App.exe`；
- **win-x86、框架依赖**（工位机装 .NET 8 运行时即可；UDL2 COM 是 32 位所以必须 x86）；
- 版本号取自 csproj 的 `<Version>`（模板默认 0.1.0，主窗口标题栏会显示）。

## CI（`.github/workflows/ci.yml`）

push / PR 触发：`windows-latest` + .NET 8 → `dotnet build` + `dotnet test`（Release）。
构建零警告（`Directory.Build.props` 里 `TreatWarningsAsErrors`），NuGet 包按
`Directory.Packages.props` 哈希缓存，测试收集 XPlat coverage 并上传 artifact。

## 本地验证（等价于 CI）

```powershell
dotnet build HardwareCtrlTool.sln
dotnet test HardwareCtrlTool.sln
```

## 目录约定

```text
src/                  平台 + 工位 App（Station.App 为模板，其余 *.App 为具体工位）
tests/                每个项目对应测试
publish/<Station>/    发布输出（git 忽略）
sessions/pending|uploaded   本地 Session 落盘（运行时生成）
uploads/              FileUploadGateway 目标目录（模拟远端）
logs/                 滚动文件日志（station-yyyyMMdd.log，见 docs/spec/Observability.md）
```

## 出站适配（Upload）

见 `docs/spec/Workflow-Trace-And-Session.md` 的 Session 章节与本文补充：

```text
SessionRecorder → SessionStore（Json 文件 / SQLite）──► SessionUploadDispatcher（后台，每 IntervalSeconds 一轮）
                                                          ├─ IUploadGateway.UploadAsync（幂等，按 SessionId upsert）
                                                          │    有界重试（MaxAttemptsPerSession，超时 TimeoutSeconds）
                                                          ├─ 成功 → TryMarkUploadedAsync（uploaded/ 目录或 UploadedAtUtc 列）
                                                          └─ 失败 → 留在 pending，下一轮补传（补传）
```

- `IUploadGateway` 是唯一出站集成点；`Upload:Gateway` 选择实现（未知值 / Http 缺 Url 在
  `AddSessionUpload` 即抛）：
  - **`File`**（默认）—— `FileUploadGateway`：文件落地，MES/TAS 的替身；
  - **`Http`**（P14）—— `HttpUploadGateway`：通用可配置 REST 网关（真实传输形态），
    报文为 **Session JSON 原样**，平台层**不发明 MES 字段**——真实接口文档到位后，
    按文档实现专用 `IUploadGateway`（字段映射以文档为准）或在中转端映射。
- `Http` 网关配置示例（`appsettings.json`）：

```json
"Upload": {
  "Gateway": "Http",
  "Http": {
    "Url": "http://mes.example.com/api/station-sessions",
    "Method": "POST",
    "Headers": { "Authorization": "Bearer <token>" },
    "SuccessStatusCodes": [200, 201, 202, 204],
    "TimeoutSeconds": 30,
    "IdempotencyHeaderName": "X-Session-Id"
  }
}
```

  `IdempotencyHeaderName` 把 SessionId 以请求头发给对端，便于网关侧去重（幂等契约见下）。
- 幂等契约：网关必须按 `SessionId` 去重/upsert——上传成功但未来得及 `MarkUploaded` 就崩溃时，
  下一轮会重发同一份 JSON，远端不得产生重复记录。
- 何时才值得 Polly：真实网关有明确的瞬态错误分类之后；当前 BCL 循环 + 有界重试 + 轮询补传已够。
- UI：首页 `Upload Now` 手动触发一轮；状态行显示 pending 数；每次上传结果进运行日志。
