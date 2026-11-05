# AGENTS.md

> 给 AI Agent 的项目速查手册。改动前先读本文件与 `Docs/帧同步框架架构设计.md`；本文放规则与速查，设计原理见 Docs。

## 项目定位

Unity (URP) 多人实时 **RTS 帧同步** 游戏。**唯一核心目标：网络同步**（Lockstep 确定性帧同步）。当前含一个可玩示范玩法：协作搬运 demo。

## 技术栈

Unity (URP) + Input System / Protobuf（源 `Assets/Protobuf/proto/`，生成物 `output/`）/ .NET TCP（握手控制）+ KCP（帧同步、心跳、快照）/ 服务端 SubSystemBase / 自实现 FixedPoint。

## 核心架构（分层模型）

```
输入层   PlayerController   原始输入 → 语义命令（EnqueueCommand）
框架层   GameSync           主控：输入发送 / 接广播 / 喂帧调度 / 快照 / 重连
         FrameBuffer        每玩家帧缓冲（Push / 消费 / 跳帧 / 追帧）
         FrameSimulation    确定性 StepFrame（生产与回归测试共用）
逻辑层   PlayerEntity       纯确定性 Simulate(FrameInput)，不感知帧号/网络
表现层   PlayerView         MonoBehaviour，每帧读 Position → transform
```

**框架决定"喂哪一帧"，实体只回答"这一帧我该干什么"**。依赖单向：框架持有实体、实体不依赖框架，实体里不调 Unity API。帧号由服务端统一分配（严格 Lockstep）；位置只用 FixedPoint。

## 关键类

| 类 | 层 | 职责 |
|---|---|---|
| `GameSync` | FrameSync | 帧同步主控（输入/快照/调度/重连） |
| `FrameBuffer` | FrameSync | 每玩家帧缓冲 |
| `FrameSimulation` | FrameSync | 确定性 StepFrame（生产与回归共用） |
| `FrameInput` / `InputCommand` | FrameSync | 帧输入（命令列表；MoveDirection/MoveTo/Interact） |
| `PlayerEntity` | GamePlay | 纯确定性模拟 + 快照 |
| `ItemEntity` / `CargoConfig` | GamePlay | 搬运 demo 的物品实体 / 世界常量 |
| `PlayerView` / `PlayerController` | GamePlay | 表现层 / 输入层 |
| `GameServer` / `RoomManager` | Server | 服务端主控 / 房间与帧广播 |
| `GameClient` / `KcpClient` | Client | 客户端网络 |

## 约定与规则（必须遵守）

1. **动手前先读** README.md + 本文件（按需读 `Docs/帧同步框架架构设计.md`）；完成后按需更新文档，保持简洁。
2. **Debug.Log 前缀**必须标明 `[Server]` 或 `[Client]` + 所属类名。
3. **注释**：别删任何可读性注释（类/方法/属性注释）；空注释可删。
4. **git**：提交必须**先征得用户明确同意**（同意后由 AI 执行）；粒度以"回退到任一提交都能跑"为准；信息只写 `type: 简述`，正文应简述，别攒一大堆。
5. **多提问**：不确定时先问。
6. **架构**：仅实现网络同步核心目标，不要搭大架构，不为假设需求抽象。
7. **unity mcp**：仅执行 Unity 相关代码；沙盒不允许的代码必须让用户审核后执行。
8. **术语**：`状态同步` 专指网络同步方案（与帧同步相对）；描述文档/待办/内存等其它"状态"时避免使用，防止歧义。
9. **生成物禁手改**：`Assets/Protobuf/output/` 由 protoc 生成，改协议只改 `Assets/Protobuf/proto/`。
10. **协议兼容**：不许改已上线消息的字段号；新需求只加字段或加 oneof 分支。
11. **帧同步红线**（以下每条都踩过坑，改了会破坏确定性或同步正确性）：
    - 缺口必须喂 null 让实体冻结，不许"优化"成跳过帧。
    - 目标帧缺失但有更晚帧时必须跳到最早可用帧，不许原地等（会卡死）。
    - 在途输入达 `MAX_INPUT_PIPELINE` 必须暂停发送，不许取消限流（服务端队列会无界积压）。
    - desync 只比对同帧哈希，不许加进度容差（容差会把真实分歧判成一致）。
    - 快照必须广播给所有在线客户端，不许只发重连者（各端在不同时间点恢复 → 位置漂移）。
    - 补发起点取各玩家确认点最小值，不许按单个玩家进度取（会造成帧缺口卡死）。
    - 确定性遍历一律显式 `StringComparer.Ordinal` 排序，不许依赖 Dictionary 顺序或默认字符串比较（双世界测试在同一进程内测不出）。
12. **文档范围**：仓库内只留 README + 本文件 + Docs 设计文档；历史/调研/待办不入库，也不留索引。
13. **文档保持简略**：只写代码里读不出来的东西（意图、权衡、坑）。类职责、文件索引、常量数值、变更过程一律不写，能从代码或 git 读到的都不算文档内容。避免文档超出 100 行。
14. **文档不写时间**：不写日期与"更新于"；已完成事项只留结论。

## 如何验证改动

1. 改完 C# 后，确认 Unity 编译无报错（IDE 诊断/打开编辑器看 Console）。
2. **确定性回归测试**：菜单 `Tools/测试（双世界哈希比对）`，或 unity MCP execute_code 调 `DevelopDebug.DeterminismRegressionTest.Run()`，必须 PASS。
3. 双开实测（主场景 `Assets/Scenes/Network.unity`）：编辑器实例 A + 打包实例 B（服务端内嵌 A）。
4. 验收标准：两画面帧号/位置/世界哈希一致 → 断线重连后状态恢复一致。
5. 更新文档 → 提交（提交须先征得同意）。

## 文档

- `Docs/帧同步框架架构设计.md` — 分层模型 + 关键设计约定 + 扩展点

## 常见操作

- **改协议**：改 `Assets/Protobuf/proto/*.proto` → 运行 `Protobuf/proto.bat` 重新生成 C#（脚本依赖同目录 `Protobuf/protoc.exe`；shell 被本机策略拦截时，需经授权用 unity MCP execute_code 跑）→ 改 `CommandType`/`InputCommand`/`GameSync` 映射 case → `PlayerEntity.Simulate` 加 case。
- **加新操作命令**（攻击/建造/技能）：同上流程，proto `Command` oneof 加分支即可。
