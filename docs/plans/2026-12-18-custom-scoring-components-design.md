# 自定义多维评分项、精确加权计分与可追溯调分历史 —— 设计方案与迭代计划

- **文档版本**：v2.1（已完成两轮源码审计全部 P0/P1 闭环及产品决策定稿）
- **日期**：2026-12-18
- **基线提交**：`74c3be5d`（tag: `online-20260805`，当前 `ncoai` 线上 `online_gzctf` 与 `gzctf_final_test` 运行版本）
- **状态**：定稿待审阅（尚未编码实现）

### 修订记录
- **v2.0 → v2.1（二轮审计闭环）**：
  1. **P0 修复（Monitor 前端入口可达）**：`AdminPage` 硬编码 `Role.Admin`，将 `Monitor` 只读审计/编辑历史/快照视图挂入 **`WithGameMonitor`** 新增 Tab（`/games/:id/monitor/score-audit`，受 `Role.Monitor` 保护），与 `/admin/games/:id/score-ledger` 复用只读组件；`/api/admin/games/{gameId}/teams/search` 放宽至 `[RequireMonitor]` 且对非 `Admin` 脱敏 `TeamToken`。
  2. **P0 修复（`LiveLatest` 异步落库 + 避免嵌套事务 + 精确约束名 `409`）**：`LiveLatest` 改为在 **`ScoreboardCacheHandler.Handle`** 后台单线程刷新榜单后通过 PG 原生 `INSERT ... ON CONFLICT ("GameId") WHERE "IsArchive" = false DO UPDATE` 原子落库（覆盖 Flag 判题、工单、调分、赛区/题分变更全部入口，不阻塞缓存）；`ConfigChanged` / `ManualArchive` 快照严禁在打开的写事务内调用 `GenScoreboard`（前置独立只读生成后随配置变更原子写入），且覆盖 `PUT /score-config`、`PUT /score-config/components/{id}`、`PUT /score-config/components/reorder`、`POST .../archive` 全部影响计分规则的入口；`23505 -> 409 Conflict` 严格限定仅针对约束 `IX_ScoreAdjustmentAuditLogs_AdjustmentId_Revision`。
  3. **P1 修复（0day 统一口径与安全编辑）**：明确 `ScoreboardItem.ZeroDayScore` 在 `LegacySum` 汇总全部未作废调分，在 `Composite`/`Disabled` 仅汇总未归档且 `EnableZeroDayPreset == true` 项下的未作废调分；`GetZeroDayStats`、`TeamProgressController`、`zeroday-bonus-ledger.tsx` 统一改为按 `Component.EnableZeroDayPreset == true && !IsVoided` 汇总总分；编辑已有 `ZeroDayBonus` 记录时仅在切换 `Category` 为 `ZeroDayBonus` 或变更 `ZeroDaySeverity` 时才重算 `Delta`，仅改原因/备注不误覆写历史分值。
  4. **P1 收口**：`ComponentTimeLines` 仅包含 `ShowOnScoreboard == true` 未归档项 + `DefaultTimelineComponentId` 目标（兜底内置 CTF）+ `total`，防止隐藏加权项进入折线图下拉；`ScoreTimeLine.tsx` 仅当首点时间严格晚于 `game.start` 时补 `[game.start, 0]` 避免重复起点；补齐评分项字段校验清单（权重/满分/小数位/同赛未归档重名唯一）。
- **v1.0 → v2.0（一轮审计闭环）**：
  - 补齐 `CacheKey.GameCache(int)` 与 `CacheKey.ScoreBoard(int/string)` 双重载升 `v2`、`Game` 新导航属性 `[JsonIgnore]`/`[MemoryPackIgnore]`；消除循环外键与 `DeleteGame` 级联菱形冲突；统一 `ScoreAdjustment.Revision`（从 `1` 起算 + `.IsConcurrencyToken()`）；内置 `CtfChallenges` 初始化下沉至 `GameRepository.CreateGame`；删除 `ZeroDayHalfPenalty` 回归清晰两态；确立公开排行榜分项列始终展示原始分 + 持久化归一化中间产物；补齐 `GameDetailModel`、`MinValue` 同分防倒挂、无赛区 $R_{\max}$、非排榜队封顶、隐藏草稿分隔离、NPOI `(double)`、CSV BOM/防注入、`TransferGame` 按 `Key` 映射、分页前临时排序、以及停旧启新切流。

---

## 1. 背景与目标

### 1.1 现状痛点
当前线上平台（`74c3be5d`）的排行榜计分模型针对初赛场景设计，存在以下局限：
1. **调分类别写死**：`ScoreAdjustmentCategory` 仅支持 `Manual` 与 `ZeroDayBonus` 两种，且在 `GameRepository.GenScoreboard` 中两者被无差别合并为 `item.ZeroDayScore` 并以 `1:1` 计入总分，无法承载决赛多环节（如“0day 漏洞”、“现场测评/全自动狩猎”、“答辩路演”及其他自定义评分项）。
2. **仅支持整型分值与 1:1 累加**：`ScoreAdjustment.Delta`、`ScoreboardItem.Score`、`TimeLine.Score` 均为 `int`，无法录入评委均分等带小数的原始分，也无法按比例/归一化精确计算综合总分。
3. **缺少独立分项模式**：部分赛事阶段评分权重尚未确定，需要仅作为独立列分别记录和展示各维度分数、默认不合成总分。
4. **调分记录不可编辑/作废**：一旦管理员录错（如 2026-12-16 `online_db` 中 `GameId=2` Team 19 因重复加分被迫补录一条 `Manual -10`），只能手动插入反向记录，既污染原始记录也不便审计追溯。
5. **折线图硬编码与截断**：`ScoreTimeLine` 仅支持单一固定时间线；Y 轴上限硬编码为 1000 倍数；X 轴写死 `[game.start, game.end]`，导致赛前录入的 0day 与赛后录入的路演分被截断。

### 1.2 核心设计目标
1. **灵活的自定义评分项**：每场比赛内置 1 个 `CTF 题目得分`（现场测评/全自动“狩猎”）系统项，并可自由增删改任意多个管理员自定义评分项（自定义名称、排序、是否展示、是否启用 0day 级别算分、是否发公告）。
2. **默认不计算总分，支持 Excel 式选列计算**：
   - 新建比赛默认 `TotalScoreMode = Disabled`（不计算总分），每个评分项作为独立列单独记录与展示；
   - 启用 `Composite` 后，管理员可像 Excel `总分表` 一样勾选参与计算的列（Title），为每列选择公式（**按全场最高分归一化 / 按固定满分归一化 / 直接线性加权 / 不计入总分**）与权重，完整覆盖决赛官方 `50% / 30% / 20%` 归一化规则及四级同分打破机制。
3. **展示原始分 + 保留归一化中间产物**：公开排行榜各分项列**始终展示原始录入/判题分**，仅在 `总分` 列展示加权计算后的最终总分；归一化计算中间产物（原始分、分母 `R_max`/满分、权重、折算分、总分、排名）留存在快照表与结构化日志中，并在详情弹窗与导出 Excel 中透明呈现。
4. **全链路精确小数**：PostgreSQL `numeric(18, 4)` + 后端 C# `decimal` + `MidpointRounding.AwayFromZero` 标准四舍五入，杜绝二进制浮点误差与银行家舍入误差。
5. **折线图默认按“狩猎”（现场测评）展示，支持选列切换**：按各列自身 Top 10 生成曲线，兼容赛前/赛后事件与自适应 Y 轴。
6. **直接录入 + 可追溯编辑历史**：延续现有搜队录入体验并支持精确小数；支持对已有记录**直接编辑**与**软作废/恢复**，全部操作写入不可篡改审计日志表（`ScoreAdjustmentAuditLogs`），带乐观锁防并发覆盖，支持 `Monitor` 在监测台只读查看与 CSV 安全导出。
7. **100% 丝滑兼容现有线上数据库**：确保 `ncoai` 线上 `online_db`（初赛 `GameId=2` 全部 313 支队伍 0 差异）与 `db_final_test` 无损迁移，Redis 缓存键升级隔离。

---

## 2. 现有线上数据库实查与兼容性基线

已对 `ncoai` 宿主机两套真实库做只读核查（2026-12-18）：

### 2.1 `online_db`（线上 38080，EF 最新迁移 `20260805170000_SubmissionControlDefaultFactors`）

| 表 / 维度 | `GameId = 2`（线上初赛，公开） | `GameId = 4`（测试赛，隐藏） | `GameId = 5`（验证赛，隐藏） |
| :--- | :--- | :--- | :--- |
| 参赛记录 (`Participations`) | 362（Accepted: 313） | 3（Accepted: 3） | 2（Accepted: 1） |
| 判题流水 (`SubmissionRecords`) | 420,997（非零 7,786，合计 `26,865`） | 285（非零 243，合计 `810`） | 18（非零 10，合计 `35`） |
| 调分记录 (`ScoreAdjustments`) | **76 条**（18 支队）：<br>• `ZeroDayBonus/Low`: 65 条 (`+650`)<br>• `ZeroDayBonus/Medium`: 10 条 (`+300`)<br>• **`Manual`: 1 条 (`-10`，Team 19 重复 0day 扣回)** | **8 条**：<br>• `Manual`: 4 条 (`+2011`)<br>• `ZeroDayBonus/Critical`: 1 条 (`+100`)<br>• **`ZeroDayBonus/NULL`: 3 条 (`+220`)** | **2 条**：<br>• `Manual`: 2 条 (`+11451`) |
| 调分公告 (`GameNotices`, Type=101) | 76 条 | 8 条 | 2 条 |

### 2.2 `db_final_test`（决赛内部测试 38081）
- `GameId = 1`（测试赛，公开，无 Division 配置）：11 道赛题、4 条参赛记录、**0 条** `ScoreAdjustments`。

### 2.3 生产兼容硬性防线（6 条）
1. **`GameId = 2` 混算保留**：迁移时将 `GameId = 2, 4, 5`（已有 `ScoreAdjustments` 的老比赛）设为 `TotalScoreMode = LegacySum`，并将所有历史调分（含 Team 19 的 `Manual -10`）统一挂接到自动回填的 `0day得分` 项，保证 313 支队伍的排名、总分、0day 得分、提交时间与当前线上 **0 差异**。
2. **`GameId = 4` 空 Severity 兼容**：`ScoreAdjustments.ZeroDaySeverity` 始终允许 `NULL`，不增加历史数据无法满足的 DB 约束。
3. **Redis `MemoryPack` 双缓存键隔离**（`src/GZCTF/Services/Cache/CacheHelper.cs`）：
   - `CacheKey.ScoreBoard(int)` 与 `CacheKey.ScoreBoard(string)` **两个重载同步升级**为 `_ScoreBoard_v2_{id}`；
   - `CacheKey.GameCache(int)` **同步升级**为 `_GameCache_v2_{id}`（`Game` 为 `[MemoryPackable]` 且有 2 天滑动缓存）；
   - `Game` 新增导航属性全部标注 `[JsonIgnore]` 和 `[MemoryPackIgnore]`；
   - 修改比赛计分配置后，同步清理 `ScoreBoard` 与 `GameCache`。
4. **旧 API / 外部工具契约兼容**：`ScoreboardItem.score`、`zeroDayScore`、`rank`、`divisionRank`、`solvedCount` 与 `ScoreboardModel.timelines` 保留兼容语义，确保 `contest_api.py` 与旧调用方不破坏。
5. **非 Flag 判题流水保留**：`SubmissionRecords` 中 `MatchedFlagId IS NULL && ScoreChange != 0` 的罚分/退分仍计入内置 `CtfChallenges` 项原始分。
6. **短窗切流升级**：`PrelaunchHelper` 启动自动执行 `MigrateAsync()` 将 `Delta` 转为 `numeric(18,4)`，上线须采用**先停旧容器 → 启动新容器**的短窗切换，不做新旧双版本并发读写同一库。

---

## 3. 架构与数据模型设计

```mermaid
erDiagram
    Game ||--o{ GameScoreComponent : "配置多个评分项 (Cascade)"
    Game ||--o{ ScoreAdjustment : "拥有调分记录 (Cascade)"
    Game ||--o{ GameScoreCalculationSnapshot : "归一化计算中间产物快照 (Cascade)"
    GameScoreComponent ||--o{ ScoreAdjustment : "归属评分项 (Restrict)"
    ScoreAdjustment ||--o{ ScoreAdjustmentAuditLog : "不可篡改编辑历史 (Cascade)"

    Game {
        int Id PK
        string TotalScoreMode "Disabled | Composite | LegacySum"
        guid PrimarySortComponentId "nullable, 无DB外键, 应用层校验"
        guid DefaultTimelineComponentId "nullable, 无DB外键, 应用层校验"
    }

    GameScoreComponent {
        guid Id PK
        int GameId FK
        string Key "UNIQUE(GameId,Key): ctf | zeroday | custom_xxx"
        string Name "自定义显示名称(<=64, 未归档同赛唯一)"
        string Kind "CtfChallenges | ManualAdjustment"
        string FormulaMode "Excluded | MaxNormalized | FixedMaxNormalized | LinearWeight"
        decimal Weight "numeric(18,4), 0..10000"
        decimal MaxScore "numeric(18,4) nullable"
        int RoundingDigits "0..4, 默认 2"
        bool ClampNegativeToZero "归一化时负分截断为0"
        bool EnableZeroDayPreset "是否启用现有0day等级算分"
        bool ShowOnScoreboard "是否在排行榜展示独立列"
        bool PublishNotice "录入时默认是否发全员公告"
        int SortOrder "列展示顺序"
        int TieBreakOrder "nullable, 同分优先级(越小越优先)"
        string TieBreakMetric "Weighted | Raw"
        bool IsArchived "软归档保护"
        datetimeoffset CreatedAt
        datetimeoffset UpdatedAt
    }

    ScoreAdjustment {
        guid Id PK
        int GameId FK
        int TeamId FK
        guid ComponentId FK "NOT NULL, Restrict"
        decimal Delta "numeric(18,4) 支持正负小数"
        string Reason
        string Category "Manual | ZeroDayBonus"
        string ZeroDaySeverity "nullable"
        string RelatedInfo "nullable"
        bool IsVoided "软作废标记(默认false)"
        int Revision "从1起算, IsConcurrencyToken"
        guid OperatorId FK "创建人"
        datetimeoffset CreatedAt
        guid UpdatedById "nullable 最后修改人"
        datetimeoffset UpdatedAt "nullable 最后修改时间"
    }

    ScoreAdjustmentAuditLog {
        guid Id PK
        guid AdjustmentId FK
        int GameId
        int TeamId
        int Revision "UNIQUE(AdjustmentId,Revision): 1,2,3..."
        string Action "Created | Updated | Voided | Restored"
        guid OldComponentId "nullable"
        guid NewComponentId "nullable"
        decimal OldDelta "nullable numeric(18,4)"
        decimal NewDelta "nullable numeric(18,4)"
        string OldReason "nullable"
        string NewReason "nullable"
        string OldZeroDaySeverity "nullable"
        string NewZeroDaySeverity "nullable"
        string OldRelatedInfo "nullable"
        string NewRelatedInfo "nullable"
        bool OldIsVoided
        bool NewIsVoided
        string EditComment "本次操作说明"
        guid OperatorId FK
        string OperatorName "操作人用户名快照"
        datetimeoffset CreatedAt
    }

    GameScoreCalculationSnapshot {
        guid Id PK
        int GameId FK
        string TriggerType "LiveLatest | ConfigChanged | ManualArchive"
        bool IsArchive "false=实时覆盖最新一份, true=不可变归档"
        string TotalScoreMode
        string Note "nullable, 归档备注"
        guid OperatorId "nullable"
        string OperatorName "nullable"
        string ComponentsMetaJson "jsonb: 计分项配置及各环节分母 R_max/MaxScore"
        string TeamBreakdownJson "jsonb: 全队各环节原始分/分母/折算分/总分/排名"
        datetimeoffset CreatedAt
    }
```

### 3.1 `Game` 扩展字段（无循环外键）
| 字段 | 类型 | 默认值（新比赛） | 说明 |
| :--- | :--- | :--- | :--- |
| `TotalScoreMode` | `TotalScoreMode` (string enum, max 20) | **`Disabled`** | `Disabled`（默认不计算总分，各列独立）；`Composite`（启用多维综合总分计算）；`LegacySum`（仅用于历史老比赛无损兼容） |
| `PrimarySortComponentId` | `Guid?` | `null` | `Disabled` 模式下默认排序列；**不建数据库外键**，应用层校验属于同比赛且未归档；找不到时回退到内置 `CtfChallenges` 项 |
| `DefaultTimelineComponentId` | `Guid?` | `null` | 折线图默认展示列；**不建数据库外键**，应用层校验；找不到时回退到内置 `CtfChallenges` 项（现场测评/狩猎） |

> `Game` 上若新增 `ICollection<GameScoreComponent> ScoreComponents` 导航属性，必须同时标注 `[JsonIgnore]` 与 `[MemoryPackIgnore]`。

### 3.2 `GameScoreComponent` 不变量与删赛保护
- **索引与唯一约束**：
  - `UNIQUE ("GameId", "Key")`：跨环境导入/导出通过 `Key` 映射（内置项固定 `"ctf"`，老比赛迁移回填项固定 `"zeroday"`，新建自定义项自动生成规范 slug 如 `custom_<8位随机>` 或允许管理员指定合法 ASCII key）。
  - 部分唯一索引 `UNIQUE ("GameId") WHERE "Kind" = 'CtfChallenges'`：保证每场比赛有且仅有 1 个内置 CTF 项。
  - 应用层保证同比赛所有 `!IsArchived` 项的 `Name.Trim()` 唯一（忽略大小写），防止前端下拉框重名误选。
- **新建自定义项默认值**：`FormulaMode = Excluded`（不计入总分）、`Weight = 0`、`RoundingDigits = 2`、`ShowOnScoreboard = true`、`PublishNotice = false`、`ClampNegativeToZero = true`、`EnableZeroDayPreset = false`。
- **删除与归档不变量**：
  - 内置 `CtfChallenges` 项禁止删除与归档。
  - 自定义项若无关联 `ScoreAdjustments`（含已作废）允许物理删除；若已有记录，数据库 `DeleteBehavior.Restrict` 与接口均拒绝硬删，只允许归档。
  - **归档/删除原子清理**：归档自定义项时，在同一事务内强制置 `IsArchived = true`、`FormulaMode = Excluded`、`ShowOnScoreboard = false`、`TieBreakOrder = null`，并清空指向该项的 `Game.PrimarySortComponentId` / `Game.DefaultTimelineComponentId`。
- **删赛安全（解决级联菱形冲突）**：
  - `GameScoreComponents -> ScoreAdjustments` 保持 `DeleteBehavior.Restrict`；
  - `GameRepository.DeleteGame` 在 `Context.Remove(game)` 之前，必须显式删除该比赛的 `ScoreAdjustments`（联带级联删除其 `ScoreAdjustmentAuditLogs`）及 `GameScoreCalculationSnapshots`，确保删赛绝不触发 PostgreSQL 级联顺序冲突。

### 3.3 `ScoreAdjustment` 与 `ScoreAdjustmentAuditLog`（统一 `Revision` 乐观锁）
- `ScoreAdjustment.Delta`：`int` → `decimal`（`numeric(18, 4)`），单次录入校验范围 `[-100000000, 100000000]`、非零、小数位 ≤ 4。
- `ScoreAdjustment.ComponentId`：`Guid`（迁移回填完成后设为 **`NOT NULL`**）。
- **`ScoreAdjustment.Revision`（统一从 `1` 起算）**：
  - 创建时置 `Revision = 1`，同步写入 `ScoreAdjustmentAuditLog (Revision = 1, Action = Created)`；
  - 每次编辑 / 作废 / 恢复时 `Revision` 递增 `+1`，审计日志写入相同的 `Revision`；
  - 在 `AppDbContext` 配置 `entity.Property(e => e.Revision).IsConcurrencyToken()`；
  - 写接口接收 `ExpectedRevision`，设置 `OriginalValue = ExpectedRevision`；仅捕获 **`DbUpdateConcurrencyException`** 以及 **`PostgresException` 且 `ConstraintName == "IX_ScoreAdjustmentAuditLogs_AdjustmentId_Revision"`**（PG `23505`）统一映射为 **`409 Conflict`**，绝不误吞其他表的唯一约束异常。
- **索引**：`IX_ScoreAdjustments_GameId_ComponentId_IsVoided`、`IX_ScoreAdjustmentAuditLogs_AdjustmentId_Revision`（唯一）、`IX_ScoreAdjustmentAuditLogs_GameId_CreatedAt`。
- **审计日志不可变**：无任何 Update/Delete 业务接口（仅随整场比赛 `DeleteGame` 清理）。

### 3.4 `GameScoreCalculationSnapshot`（归一化中间产物持久化与无嵌套事务设计）
为落实“展示原始分 + 保留归一化中间产物”，同时规避读路径写库、数据过期与 EF/Npgsql 嵌套事务崩溃（`GameRepository.GenScoreboard` 内部会自行开启读事务）：

1. **`LiveLatest`（每比赛最多 1 条，部分唯一索引 `UNIQUE ("GameId") WHERE "IsArchive" = false`）—— 统一下沉至 `ScoreboardCacheHandler.Handle` 后台异步原子落库**：
   - 所有影响排行榜的事件（`FlagChecker` 判题、`TicketController` 工单、`ChallengeScoreService` 题分、`DivisionRepository` 赛区、`AdminController` 审队、`ScoreComponentController` 配置、`ScoreAdjustmentController` 调分）最终都会调用 `FlushScoreboardCache` 并触发 `CacheMaker` 单线程消费 `ScoreboardCacheHandler.Handle`；
   - 在 `ScoreboardCacheHandler.Handle` 执行完 `GenScoreboard`（且其读事务已结束）后，若 `scoreboard.TotalScoreMode == Composite`（或存在需记录的归一化项），采用 PostgreSQL 原生原子语句：
     ```sql
     INSERT INTO "GameScoreCalculationSnapshots" (...) VALUES (...)
     ON CONFLICT ("GameId") WHERE "IsArchive" = false
     DO UPDATE SET "TotalScoreMode" = EXCLUDED."TotalScoreMode",
                   "ComponentsMetaJson" = EXCLUDED."ComponentsMetaJson",
                   "TeamBreakdownJson" = EXCLUDED."TeamBreakdownJson",
                   "CreatedAt" = EXCLUDED."CreatedAt";
     ```
   - 写入包裹在独立 `try/catch` 内（异常仅记 `Warning` 日志，**绝不阻断**排行榜缓存序列化与返回），天然串行、零嵌套事务、零过期、不拖慢任何写接口。
2. **`ConfigChanged` / `ManualArchive`（不可变历史快照，`IsArchive = true`）—— 严禁在打开的写事务内调用 `GenScoreboard`**：
   - **自动归档触发点**：当比赛当前处于 `Composite` 模式，且管理员通过 `PUT /score-config`、`PUT /score-config/components/{id}`（变更了公式/权重/满分/小数位/截断规则/同分配置）、`PUT /score-config/components/reorder`（变更了 `TieBreakOrder`）或 `POST /score-config/components/{id}/archive`（归档了参与总分项）修改计分规则时：
     - **Step 1（写事务之前）**：调用一次独立只读 `GenScoreboard` 捕获**变更前**的完整核算中间产物；
     - **Step 2（写事务内）**：将配置变更与该 `ConfigChanged` 归档快照行原子落库提交；
     - **Step 3（提交之后）**：清理 `GameCache` 并调用 `FlushScoreboardCache`，由后台 `ScoreboardCacheHandler` 重算榜单并原子更新 `LiveLatest`。
   - **手动归档触发点**：管理员调用 `POST /score-snapshots`（先独立调用 `GenScoreboard` 获取当前完整核算结果，再写入 `ManualArchive` 不可变行），如现场测评结束、路演结束、颁奖定稿时留存永久证据。
3. **结构化运行日志**：每次 `GenScoreboard` 在 `Composite` 模式下重算完成后，输出一条结构化 `ILogger` 摘要日志（`GameId`、`TotalScoreMode`、各参与项 `R_max`/`MaxScore`、前 10 队总分校验摘要）。

### 3.5 零风险数据迁移与新建初始化
1. **手写 EF Core 迁移（遵循仓库最近 4 次迁移风格，同步更新 `AppDbContextModelSnapshot.cs`）**：
   - 使用 PG 17 原生 `gen_random_uuid()`（不依赖 `uuid-ossp` 扩展），时间列统一 `timestamp with time zone`（`DateTimeOffset`）。
   - `ALTER TABLE "ScoreAdjustments" ALTER COLUMN "Delta" TYPE numeric(18,4) USING "Delta"::numeric(18,4);`
   - 添加新列（`ComponentId` 先允许空）并建 `GameScoreComponents`、`ScoreAdjustmentAuditLogs`、`GameScoreCalculationSnapshots`。
   - **老比赛数据回填**：
     - 存在 `ScoreAdjustments` 的老比赛（`online_db` 的 `GameId = 2, 4, 5`）：
       - 置 `Games."TotalScoreMode" = 'LegacySum'`；
       - 插入内置 `CtfChallenges`（`Key='ctf'`, `Name='CTF得分'`, `FormulaMode='LinearWeight'`, `Weight=1`, `ShowOnScoreboard=false`, `SortOrder=0`）；
       - 插入兼容 `ManualAdjustment`（`Key='zeroday'`, `Name='0day得分'`, `FormulaMode='LinearWeight'`, `Weight=1`, `EnableZeroDayPreset=true`, `ShowOnScoreboard=true`, `PublishNotice=true`, `SortOrder=1`）；
       - 将该比赛所有已有 `ScoreAdjustments` 回填 `ComponentId` 至该 `zeroday` 项，置 `Revision = 1`；
       - 补写初始审计日志（`Revision = 1`, `Action = 'Created'`），关联用户采用 `LEFT JOIN "AspNetUsers" u ON u."Id" = a."OperatorId"` + `COALESCE(u."UserName", 'unknown')` 防空值报错。
     - 无 `ScoreAdjustments` 的比赛（`db_final_test` 的 `GameId = 1`）：
       - 保持 `Games."TotalScoreMode" = 'Disabled'`；
       - 插入内置 `CtfChallenges`（`Key='ctf'`, `Name='现场测评'`, `FormulaMode='Excluded'`, `Weight=0`, `ShowOnScoreboard=true`, `SortOrder=0`）。
   - 回填完成后执行 `ALTER TABLE "ScoreAdjustments" ALTER COLUMN "ComponentId" SET NOT NULL;`。
2. **新建比赛统一入口**：
   - 将默认内置 `CtfChallenges` 项初始化统一下沉至 **`GameRepository.CreateGame`**（覆盖 `EditController.AddGame`、`GameImportService` 及 `TestDataSeeder.CreateGameAsync`），并在 `GenScoreboard` 中保留缺失内置项时的内存级防御兜底。

---

## 4. 计分引擎与精确小数计算规范

### 4.1 精确计算原则
1. **全程 `decimal`**：原始分、分母（$R_{\max}$ / $M$）、权重、折算分、总分、时间线分值全链路使用 C# `decimal`（28–29 位十进制精度），严禁中间转 `double`/`float`。
2. **标准四舍五入**：
   ```csharp
   public static decimal RoundScore(decimal value, int digits = 2) =>
       Math.Round(value, Math.Clamp(digits, 0, 4), MidpointRounding.AwayFromZero);
   ```
   显式使用 `MidpointRounding.AwayFromZero`（如 `12.345 → 12.35`），杜绝 .NET 默认银行家舍入。
3. **先分项舍入再求和**：每个参与总分的环节先高精度计算并按 `RoundingDigits`（默认 2）四舍五入，再将各参与环节折算分相加得出 `TotalScore`，严格匹配决赛文档 `efd4f70d` 与技术手册第 1 页规则。

### 4.2 各评分项原始分 (`RawScore`) 计算
- **`CtfChallenges` 项**：与现有 `GenScoreboard` 逻辑完全一致（时间窗与截止时间内的 `GetScore` 正向 Flag `ScoreChange` 之和 + 非 Flag `ScoreChange` 之和）。
- **`ManualAdjustment` 项**：该比赛、该队伍、该 `ComponentId` 下所有 **`IsVoided == false`** 的 `ScoreAdjustments.Delta` 之和（`decimal`）。

### 4.3 各计算模式 (`FormulaMode`) 精确公式与边界保护

设某队在计分项 $c$ 上的原始分为 $r$，权重为 $w$，小数位为 $d$（默认 2）：

| 模式 (`FormulaMode`) | 折算中间值 (`WeightedScore`) 公式 | 边界保护与口径 |
| :--- | :--- | :--- |
| `Excluded`（不计入总分，**默认**） | $0$（不参与总分求和） | 榜单正常展示原始分 $r$ |
| `LinearWeight`（直接线性加权） | $\text{RoundScore}(r \times w,\ d)$ | $w = 1$ 且 $r$ 为整数时与历史完全一致 |
| `FixedMaxNormalized`（固定满分归一化） | $\text{RoundScore}\!\left(\frac{r_{\text{eff}} \times w}{M},\ d\right)$ | $M$ 取 `c.MaxScore`；若 $c$ 为 `CtfChallenges` 且 `MaxScore == null`，自动取所有启用赛题的**静态满分之和**（`ConfiguredScore ?? OriginalScore`，**严禁**取动态衰减后的 `ChallengeInfo.Score`）；$M \le 0$ 时结果为 $0$ |
| `MaxNormalized`（全场最高分归一化） | $\text{RoundScore}\!\left(\frac{r_{\text{eff}} \times w}{R_{\max}},\ d\right)$ | 1. $R_{\max}$ 仅统计**有效排榜队伍**（`Accepted` 且 **`division is null \|\| CheckDivisionPermission(division, GamePermission.RankOverall)`**，确保无赛区比赛正常统计）；<br>2. $R_{\max} \le 0$ 时结果为 $0$（绝不除零）；<br>3. $r_{\text{eff}} = \text{ClampNegativeToZero} \ ? \ \max(r, 0) : r$；<br>4. 若无 `RankOverall` 权限的非排榜/打星队 $r_{\text{eff}} > R_{\max}$，其折算分**封顶至 `Weight`**（$\min(\text{weighted}, w)$），不影响正式参赛队。 |

### 4.4 总分、排序、0day 兼容字段与同分打破规则

| `TotalScoreMode` | 是否计算总分 | 主排序指标 | `ScoreboardItem.Score`（兼容） | `ScoreboardItem.TotalScore` | `ScoreboardItem.ZeroDayScore`（兼容口径） |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **`Disabled`（默认）** | **否**（各列独立） | `PrimarySortComponentId`（默认内置 CTF）原始分降序 | 主排序列原始分 | `null` | 仅汇总未归档且 `EnableZeroDayPreset == true` 项下的未作废调分之和（无此项则为 `0`） |
| **`Composite`** | **是** | `TotalScore` 降序 | `TotalScore` | $\sum_{c \in \text{Included}} \text{WeightedScore}_c$ | 仅汇总未归档且 `EnableZeroDayPreset == true` 项下的未作废调分之和（不混入路演等其他项） |
| **`LegacySum`** | **是**（兼容老初赛） | `TotalScore` 降序 | `TotalScore`（= CTF + 0day） | $\text{CTF} + \text{0day}$ | 汇总该比赛全部未作废调分之和（保证 `GameId = 2` 含 `Manual -10` 0 差异） |

**同分打破链（Tie-Breaker）**：
1. 主排序指标降序；
2. 依次按 `TieBreakOrder IS NOT NULL` 的非归档计分项（按 `TieBreakOrder` 升序）比较对应指标（`WeightedScore` 或 `RawScore` 降序）；
3. 最终兜底 `LastSubmissionTime` 升序 + `TeamId` 升序：
   - **修复 `MinValue` 同分倒挂**：在 `Composite` 和 `Disabled` 模式下，将 `LastSubmissionTime == DateTimeOffset.MinValue`（从未在 CTF 得分的队伍）映射为 `DateTimeOffset.MaxValue`，保证有有效解题时间的队伍排在零解题同分队前面；
   - 在 `LegacySum` 模式下严格保留现有 `GenScoreboard` step 5.6 与排序行为，确保 `GameId = 2` 历史排名 0 差异。

> **决赛官方规则零硬编码配置示例**：
> - `TotalScoreMode = Composite`，`DefaultTimelineComponentId = 现场测评`
> - `0day漏洞`：`MaxNormalized`, `Weight = 50`, `EnableZeroDayPreset = true`, `SortOrder = 1`, `TieBreakOrder = 1`, `TieBreakMetric = Weighted`
> - `答辩路演`：`MaxNormalized`, `Weight = 30`, `SortOrder = 2`, `TieBreakOrder = 2`, `TieBreakMetric = Weighted`
> - `现场测评`（内置 CTF）：`MaxNormalized`, `Weight = 20`, `SortOrder = 3`, `TieBreakOrder = 3`, `TieBreakMetric = Raw`
> - 兜底：`LastSubmissionTime` 升序（现场测评耗时最短优先）。

### 4.5 折线图（`ScoreTimeLine`）多列计算与边界修复
1. **按列生成与严格可见性隔离**：
   - `ComponentTimeLines` 仅包含：**`ShowOnScoreboard == true` 的未归档项** + **`DefaultTimelineComponentId` 指向的未归档项（兜底内置 `CtfChallenges`）** + **`total`**（仅当 `TotalScoreMode != Disabled`）。
   - 任何 `ShowOnScoreboard == false` 的自定义项（即使参与 `total`）绝不出现在折线图可选列中，防止泄露未公开列曲线。
   - **每列独立取该列自身 Top 10**（每个赛区及总榜 `divisionId = 0` 各自取按该列得分排序的前 10 名），避免 `Disabled` 模式下切到“0day漏洞”却看不到该列领跑队伍。
   - 对所有列（含 `total`）统一调用 `DownsampleTimeline`，控制 10 秒轮询 payload 体积。
2. **赛前 / 赛后时间窗修复（无重复起点）**：
   - 发生在 `game.StartTimeUtc` 之前的有效调分事件（如赛前录入的 0day 分），合并为 `[game.StartTimeUtc, initialCumulativeScore]` 作为该队曲线首点；
   - 前端 `ScoreTimeLine.tsx` **仅当该队曲线为空或首点时间严格晚于 `game.start` 时**才前置补 `[dayjs(game.start).toDate(), 0]`，杜绝在 `game.start` 出现 0 与初值两个重合点；
   - 若存在晚于 `game.EndTimeUtc` 的有效调分事件（如赛后录入的答辩路演分），前端 `xAxis.max` 与终点 `last` 动态扩展至 `max(endTime, maxEventTime)`。
3. **`total` 曲线零漂移回放**：
   - 回放 `total` 曲线时，按时间顺序维护各参与项的**累计原始分**，在每个事件时间点基于当前最新分母（$R_{\max}$ / $M$）重新计算 `sum(RoundScore(cumRaw_c -> weighted_c))`，**绝不**对单条事件增量分别舍入再累加，确保终点严格等于榜单 `TotalScore`。
4. **自适应 Y 轴**：替换原 `ScoreTimeLine.tsx` 中 `(Math.floor(value.max / 1000) + 1) * 1000`，改为按数据最大值自适应计算可读刻度，Tooltip 保留最多 2 位小数并去掉多余尾零。

---

## 5. API 接口与权限设计

### 5.1 权限矩阵
| 能力域 | 权限要求 | 前端入口 | 说明 |
| :--- | :--- | :--- | :--- |
| 评分项配置管理（`/score-config*` 全部读写） | **`[RequireAdmin]`** | `WithGameEditTab`（`/admin/games/:id/score-adjustment`） | 仅管理员可配置计分项与总分公式 |
| 调分写操作（创建 / 编辑 / 作废 / 恢复 / 手动保存快照） | **`[RequireAdmin]`** | `WithGameEditTab`（`/admin/games/:id/score-adjustment`、`/admin/games/:id/score-ledger`） | 仅管理员可修改分数与生成归档快照 |
| 调分只读、编辑历史、审计导出、成绩快照、队伍搜索 | **`[RequireMonitor]`** | **`WithGameMonitor`** 新增只读 Tab（`/games/:id/monitor/score-audit`，`Role.Monitor` 可达）；`Admin` 亦可在 `score-ledger` 访问 | 允许 `Monitor` 与 `Admin` 只读查看与导出（与 `ScoreboardSheet` 对齐）；`/teams/search` 对非 `Admin` 脱敏 `TeamToken`（置空） |
| 公开排行榜、折线图、`GameDetailModel` | 公开 / 参赛选手 | `/games/:id/scoreboard`、`/games/:id/challenges` | 严格过滤 `IsArchived == true` 及 `ShowOnScoreboard == false && !IncludedInTotal` 的隐藏草稿项（折线图进一步仅含 `ShowOnScoreboard == true` 与默认列） |

### 5.2 评分项配置与成绩快照 API（新增 `ScoreComponentController`）
路由前缀：`/api/admin/games/{gameId:int}`

| 方法 | 路径 | 权限 | 用途与校验清单 |
| :--- | :--- | :--- | :--- |
| `GET` | `/score-config` | Admin | 获取 `TotalScoreMode`、`PrimarySortComponentId`、`DefaultTimelineComponentId` 及全部 `GameScoreComponent`（含已有记录数、当前有效队伍 $R_{\max}$ 预览） |
| `PUT` | `/score-config` | Admin | 更新总分模式、默认排序列、默认折线图列；若当前为 `Composite` 且规则变化则**事务外前置 `GenScoreboard`** 捕获变更前快照并在事务内写入 `ConfigChanged` 归档；提交后清 `GameCache` 并 `FlushScoreboardCache` |
| `POST` | `/score-config/components` | Admin | 新增自定义评分项（默认 `FormulaMode = Excluded`、`ShowOnScoreboard = true`）；强校验：`Name.Trim()` 非空（≤64）且同赛未归档项不重名、`Weight ∈ [0, 10000]`（小数位 ≤ 4）、`RoundingDigits ∈ [0, 4]`、`FormulaMode == FixedMaxNormalized` 时 `MaxScore` 必填且 `> 0` |
| `PUT` | `/score-config/components/{componentId:guid}` | Admin | 更新评分项属性（同上校验；内置 `CtfChallenges` 项 `MaxScore` 允许 `null` 或 `> 0`）；若 `Composite` 模式下影响计分规则的字段变化，前置捕获 `ConfigChanged` 归档快照；提交后清 `GameCache` 并 `FlushScoreboardCache` |
| `PUT` | `/score-config/components/reorder` | Admin | 批量更新 `SortOrder` 与 `TieBreakOrder`；若 `Composite` 模式下 `TieBreakOrder` 变化，前置捕获 `ConfigChanged` 归档快照；提交后清缓存 |
| `DELETE` | `/score-config/components/{componentId:guid}` | Admin | 无关联记录物理删除并清理比赛指针；有记录返回 `409 Conflict` 提示归档；内置项禁止删除 |
| `POST` | `/score-config/components/{componentId:guid}/archive` | Admin | 归档/取消归档；归档时若为 `Composite` 参与项先捕获 `ConfigChanged` 快照，随后同事务置 `IsArchived = true` + `Excluded` + `ShowOnScoreboard = false` + 清 `TieBreakOrder` + 清比赛指针；提交后清缓存 |
| `GET` | `/score-snapshots` | Monitor | 获取该比赛 `LiveLatest` 最新核算快照与历史归档快照列表 |
| `GET` | `/score-snapshots/{snapshotId:guid}` | Monitor | 获取某份快照的完整归一化中间产物明细（分母、全队各环节原始分/折算分/总分/排名） |
| `POST` | `/score-snapshots` | Admin | 独立调用 `GenScoreboard` 生成并保存一份不可变 `ManualArchive` 成绩归档快照（支持备注） |

### 5.3 调分录入、编辑、作废与审计日志 API（扩展 `ScoreAdjustmentController`）
路由前缀：`/api/admin/games/{gameId:int}/score-adjustments`

| 方法 | 路径 | 权限 | 用途与校验不变量 |
| :--- | :--- | :--- | :--- |
| `POST` | `/` | Admin | 创建调分记录：<br>• 必填 `ComponentId`（同比赛、`Kind == ManualAdjustment`、`!IsArchived`；仅 `LegacySum` 比赛兼容旧调用方未传 `ComponentId` 时回落到 `zeroday` 项）；<br>• **统一两种录入模式（无 `ZeroDayHalfPenalty`）**：<br>  - `Category = Manual`（默认）：直接录入精确小数 `Delta`（非零、小数位 ≤ 4、`[-100000000, 100000000]`）；<br>  - `Category = ZeroDayBonus`（仅当 `component.EnableZeroDayPreset == true`）：必填 `ZeroDaySeverity`，后端严格按 `Math.Max(1, game.ZeroDayBaseScore) * multiplier` 计算 `Delta`；<br>• 可选 `PublishNotice`（缺省跟随 `component.PublishNotice`）；发公告仍用 4 字段 `NoticeType.ScoreAdjustment`，reason 中附带 `[评分项名] ` 前缀无缝兼容 `GameNoticePanel.tsx`；<br>• 同事务写 `ScoreAdjustment (Revision = 1)` + `ScoreAdjustmentAuditLog (Revision = 1, Action = Created)`，提交后调 `FlushScoreboardCache`（由 `ScoreboardCacheHandler` 异步更新 `LiveLatest`）。 |
| `PUT` | `/{id:guid}` | Admin | **直接编辑已有记录**：<br>• 必填 `ExpectedRevision`（乐观锁，冲突返 `409`）与 `EditComment`；<br>• 禁止将 `ComponentId` 改为 `CtfChallenges` 或已归档项；拒绝无任何字段变更的空编辑（返 `400`）；<br>• **防误覆写历史 0day 分值**：仅当切换 `Category` 为 `ZeroDayBonus` 或变更 `ZeroDaySeverity` 时才按当前 `ZeroDayBaseScore` 重算 `Delta`；仅修改 `Reason` / `RelatedInfo` 时严格保留原 `Delta`；<br>• **跨项转移联动 `Category`**：转入 `EnableZeroDayPreset == false` 的项时强制清 `ZeroDaySeverity = null` 并置 `Category = Manual`；在 0day 项内可切回 `Manual` 录精确小数或按 `ZeroDaySeverity` 算分；<br>• 原公告保留不动，提供可选 `PublishCorrectionNotice`（默认 `false`），勾选时补发更正公告；<br>• 原子递增 `Revision` + 写 `Action = Updated` 日志，提交后 `FlushScoreboardCache`。 |
| `POST` | `/{id:guid}/void` | Admin | **软作废**：校验 `ExpectedRevision` + 必填 `EditComment`；若已作废返 `400`；可选 `PublishCorrectionNotice`（默认 `false`）；置 `IsVoided = true` + `Revision++` + 写 `Action = Voided` 日志；提交后 `FlushScoreboardCache`。 |
| `POST` | `/{id:guid}/restore` | Admin | **恢复作废**：校验 `ExpectedRevision` + 必填 `EditComment`；若未作废返 `400`；可选 `PublishCorrectionNotice`（默认 `false`）；置 `IsVoided = false` + `Revision++` + 写 `Action = Restored` 日志；提交后 `FlushScoreboardCache`。 |
| `GET` | `/` | Monitor | 分页列表（支持 `componentId`、`teamId`、`category`、`includeVoided` 筛选），返回含 `componentId`、`componentName`、`teamName`、`operatorName`、`isVoided`、`revision`、`updatedAt`、`updatedByName`，并附带可供筛选的 `components` 精简列表 |
| `GET` | `/{id:guid}/history` | Monitor | 单条记录的不可篡改编辑历史（按 `Revision` 倒序） |
| `GET` | `/audit-logs` | Monitor | 全局调分审计日志分页查询（按 `teamId`、`componentId`、`action` 筛选） |
| `GET` | `/audit-logs/export` | Monitor | 审计日志 CSV 导出：输出 **UTF-8 BOM (`\uFEFF`)** 防 Excel 乱码，并对以 `=` / `+` / `-` / `@` / `\t` / `\r` 开头的文本单元格做公式注入转义（前缀 `'`） |
| `GET` | `/zeroday-stats` | Monitor | **统一 0day 口径**：按 `Component.EnableZeroDayPreset == true && !a.IsVoided` 汇总 `TotalScore (decimal)`，按 `ZeroDaySeverity` 统计 `Critical/High/Medium/Low` 次数并补充 `ManualCount`（无 Severity 的直接录分/扣分条数） |
| `GET` | `/teams/{teamId:int}/summary` | Monitor | 返回某队在各自定义项下的当前有效累计分（`decimal`）与有效记录数 |
| `GET` | `/api/admin/games/{gameId}/teams/search` | Monitor | 放宽至 `[RequireMonitor]` 供监控台按队筛选；当调用者非 `Admin` 时将返回 DTO 中的 `TeamToken` 置空脱敏 |

### 5.4 公开排行榜、详情模型与导出契约
- **`ScoreboardModel`（MemoryPack + JSON 一致风格）**：
  - 新增 `TotalScoreMode`、`PrimarySortComponentId`、`DefaultTimelineComponentId`、`ScoreComponents`（`List<ScoreComponentMeta>`，仅含公开可见或参与总分的未归档项，含 `Id`, `Key`, `Name`, `Kind`, `FormulaMode`, `Weight`, `EffectiveMaxScore`, `ShowOnScoreboard`, `IncludeInTotal`, `SortOrder`）。
  - 内部存储 `[JsonIgnore] Dictionary<string, Dictionary<int, List<TopTimeLine>>> ComponentTimeLines`，JSON 侧暴露 `[MemoryPackIgnore] IEnumerable<ComponentTimeLineGroup> ComponentTimeLineList`（与现有 `TimeLines` / `TimeLineList` 一致）。
- **`ScoreboardItem`**：
  - `Score`：`int` → `decimal`（兼容旧字段）；`ZeroDayScore`：`int` → `decimal`（口径见 §4.4）；
  - 新增 `TotalScore` (`decimal?`，`Disabled` 时为 `null`)、`ComponentScores` (`Dictionary<Guid, ComponentScoreDetail>`，仅含公开可见/参与总分项，每项含 `RawScore`、`Denominator`、`WeightedScore`、`IncludedInTotal`)。
- **`GameDetailModel`（`/api/game/{id}/details`）**：
  - 新增 `TotalScoreMode` 与 `PrimaryScoreLabel`，确保题目页侧栏 `TeamRank.tsx` 的分值标题与排行榜口径一致。
- **`TeamProgressController` & `TeamProgressDto`**：
  - 统一按 `Component.EnableZeroDayPreset == true && !a.IsVoided` 统计 0day 分数与明细列表，`TeamProgressSummaryDto.ZeroDayScore` 与 `ZeroDayBonusBriefDto.Delta` 从 `int` 升级为 `decimal`。
- **`ExcelHelper.GetScoreboardExcel`（NPOI 适配）**：
  - 所有 `decimal` 数值写入单元格前显式 `(double)val` 并设置数字格式（`0.##` 或 `0.00`）；
  - `LegacySum` 模式保持原表头布局（`总分` + `0day得分` + 各题目）；
  - `Disabled` 模式输出各公开评分项的 `原始分` 列 + 各题目；
  - `Composite` 模式输出 `总分` + 每个评分项的 `原始分` 与 `折算分 (权重%)` 中间产物列 + 各题目，并在附页输出各环节分母（$R_{\max}$ / $M$）核算参数。
- **`TransferGame` 导入/导出**：
  - 按 `Key` 导出/导入 `TotalScoreMode`、`PrimarySortComponentKey`、`DefaultTimelineComponentKey` 及 `ScoreComponents`；
  - 导入不含评分项字段的旧版 ZIP 时自动兼容生成默认内置 `CtfChallenges` 项，保证现有 `GameExportImportTests` 全通过。

---

## 6. 前端交互与衔接设计

### 6.1 管理端：「分数管理」页（`/admin/games/:id/score-adjustment`，`Admin`）
1. **顶部「评分项与总分配置」卡片**（默认紧凑摘要条，可展开编辑）：
   - **总分计算模式**：`不计算总分（各列独立展示，默认）` / `启用综合总分计算`；
   - **默认排序列 & 默认折线图列**：下拉选择列 Title（默认指向内置 `现场测评`）；
   - **评分项表格**：新增/编辑/排序/归档自定义项；开启综合总分时实时展示公式汇总条（例如 `总分 = 0day漏洞 (原始分/最高分×50) + 答辩路演 (原始分/最高分×30) + 现场测评 (原始分/最高分×20)`）及「保存成绩快照」按钮与快照列表入口。
2. **下方「直接录入分数」卡片**（延续原搜队录入体验）：
   - 搜队选中后，展示该队在当前各自定义项下的已有有效累计分（以及 Nday 分与 0day 门槛）；
   - 下拉选择目标 **评分项**；
   - 未开启 0day 模板的项：直接输入精确小数分值（`Delta`，最多 4 位小数）+ 原因 + 可选备注；
   - 开启 0day 模板的项：可在「按 0day 级别计分（严重/高危/中危/低危）」与「直接输入精确分值（如扣半/修正小数）」之间切换 + CVE 备注；
   - 底部「同时发送全员公告」复选框（默认跟随该项配置）。

### 6.2 管理端与监控台：调分账本、编辑历史与快照视图
- **抽取共享组件 `<ScoreAuditPanel gameId={...} readOnly={...} />`**（含按评分项/队伍/作废状态筛选、编辑历史抽屉、审计日志 CSV 导出、成绩快照列表与中间产物查看弹窗）：
  - **管理员入口**：`/admin/games/:id/score-ledger`（位于 `WithGameEditTab` / `AdminPage`，`readOnly={false}`），额外显示「编辑」、「作废 / 恢复」（弹窗必填操作原因 + 默认不勾选的「补发更正/撤销公告」开关）与「手动保存快照」按钮；
  - **监控员入口**：在 **`WithGameMonitor.tsx`** 中新增只读 Tab **`/games/:id/monitor/score-audit`**（位于 `<WithRole requiredRole={Role.Monitor}>` 内，`readOnly={true}`），与现有的「下载积分榜表格（`ScoreboardSheet`）」并列，确保 `Monitor` 角色无阻访问全部只读账本、编辑历史、快照与审计导出。
- **0day 加分记录页（`zeroday-bonus-ledger.tsx`）**：适配统一后的 `EnableZeroDayPreset == true && !IsVoided` 口径与小数展示（同时显示无 Severity 的手动小数/扣分条目）。

### 6.3 选手端：排行榜、折线图与弹窗
- **折线图（`ScoreTimeLine.tsx`）**：
  - 图表右上角提供 **列选择器**（默认选中 `DefaultTimelineComponentId`，即现场测评/狩猎），可像 Excel 选列一样切看其他公开项或总分曲线；
  - 仅当首点晚于 `game.start` 时补 `[game.start, 0]`，支持赛前非零基线、赛后时间窗自动延伸、自适应 Y 轴刻度与精确小数 Tooltip。
- **排行榜（`ScoreboardTable.tsx` & `mobile/ScoreboardTable.tsx`）**：
  - **所有模式下，各分项列单元格均直接展示原始分**（`RawScore`）；
  - `Disabled` 模式（默认）：不展示“总分”列，展示各公开评分项的原始分列；点击任意评分项列头可在**分页前的 `filteredList`** 上切换排序，此时左侧排名列重新按该列显示临时序号（`1, 2, 3…`）并在表上方显示 `"当前按 <列名> 排序（临时序号）"` 提示与一键恢复默认排序按钮；
  - `Composite` 模式：展示 `总分` 列（精确 2 位小数加权总分）+ 各公开评分项列（展示原始分，表头标明权重如 `0day漏洞 (50%)`）；Hover Tooltip 展示该项的归一化中间产物（`原始分 / 折算基准 / 权重 / 折算分`）；
  - `LegacySum` 模式（初赛 `GameId=2`）：视觉列布局与现有完全一致；
  - **窄屏防撑爆**：仅前基础列（排名、队伍、总分）设为 `sticky left`，自定义评分项列与题目列共同横向滚动。
- **详情弹窗（`ScoreboardItemModal`） & 题目页侧栏（`TeamRank`）**：
  - 弹窗展示分项明细表（每项的原始分、分母/规则、权重、折算分及是否计入总分）；
  - `TeamRank` 根据 `GameDetailModel.TotalScoreMode` 与 `PrimaryScoreLabel` 正确展示“现场测评”或“总分”。

---

## 7. 迭代实施计划（分 5 个独立可验证阶段）

所有开发在 `fjw`（`iot-lab`）的 `dev` 分支（基于 `online-20260805` / `74c3be5d`）按迭代推进，每个阶段完成编译与测试验收后再进入下一阶段。

### Iteration 1：数据模型、无损迁移与双缓存隔离
- **改动范围**：
  - 实体与上下文：`Game`（3 新字段 + 导航属性 `[JsonIgnore]`/`[MemoryPackIgnore]`）、`GameScoreComponent`、`ScoreAdjustment`（`decimal Delta`、`ComponentId NOT NULL`、`IsVoided`、`Revision` + `.IsConcurrencyToken()`、`UpdatedById`/`UpdatedAt`）、`ScoreAdjustmentAuditLog`、`GameScoreCalculationSnapshot`、`AppDbContext`。
  - 缓存与生命周期：`CacheKey.ScoreBoard(int)` / `CacheKey.ScoreBoard(string)` → `_ScoreBoard_v2_{id}`，`CacheKey.GameCache(int)` → `_GameCache_v2_{id}`；内置 `CtfChallenges` 初始化下沉至 `GameRepository.CreateGame`；`GameRepository.DeleteGame` 显式先删 `ScoreAdjustments` 与快照表。
  - 手写 EF Core 迁移（`gen_random_uuid()`、`LEFT JOIN AspNetUsers`、`numeric(18,4)`、老比赛自动回填 + 初始审计补录）并同步 `AppDbContextModelSnapshot.cs`。
- **验收标准**：
  - 使用 `online_db` 与 `db_final_test` 脱敏本地副本执行 `dotnet ef database update` 零报错；
  - `GameId=2`（76 条含 `Manual -10`）、`GameId=4`（含空 `ZeroDaySeverity`）、`GameId=5`、`GameId=1` 全部正确回填；
  - 新增 `DeleteGame` 含调分与快照的删赛集成测试通过。

### Iteration 2：精确小数计分引擎、折线图数据源、`LiveLatest` 后台落库、`JsonSerializerContext` 与 Excel 导出
- **改动范围**：
  - 新增纯函数服务 `ScoreboardScoringEngine`（全 `decimal` + `MidpointRounding.AwayFromZero`、4 种公式、无赛区兼容的 $R_{\max}$、非排榜队封顶、静态 `ConfiguredScore ?? OriginalScore` 满分、`MinValue` 防倒挂、可配置同分链、按模式区分 `ZeroDayScore` 口径）。
  - 重构 `GameRepository.GenScoreboard`、`ScoreboardModel`（含 `ComponentTimeLines` / `ComponentTimeLineList` 与隐藏项严格过滤）、`ScoreboardItem`、`TimeLine`、`GameDetailModel`（`TotalScoreMode` / `PrimaryScoreLabel`）。
  - 在 `ScoreboardCacheHandler.Handle` 中接入 `LiveLatest` 原生 `ON CONFLICT DO UPDATE` 异步原子落库与结构化摘要日志。
  - 同步更新 **`AppJsonSerializerContext`** 并跑通 `OpenApiTests`；更新 `ExcelHelper.cs`（NPOI `(double)` + 数值格式 + 动态列与中间产物）；更新 `TeamProgressController` / `TeamProgressDto`（按 `Component.EnableZeroDayPreset && !IsVoided` + `decimal`）。
- **验收标准**：
  - `ScoreboardScoringEngineTests` 单元测试全绿（含 `12.345 -> 12.35`、`0.1 + 0.2 == 0.3`、$R_{\max}=0$、无赛区 $R_{\max}$、非排榜队封顶、`MinValue` 防倒挂、决赛 `50/30/20` + 四级同分链、按列 Top 10 与 `total` 零漂移回放、隐藏项零泄露）。
  - **初赛 `GameId=2` 真实快照回归**：313 支队伍的 `(TeamId, Rank, DivisionRank, Score, ZeroDayScore, SolvedCount, LastSubmissionTime)` 与迁移前 **100% 逐字段零差异**。
  - 迁移/适配 `ScoreboardCalculationTests.cs` 既有 5 个用例（L797、L953、L1028、L1095、L1133：保留 `LegacySum` 兼容验证并补全 `Disabled`/`Composite` 新用例）。

### Iteration 3：管理端与监控台 API（评分项配置 + 可编辑调分 + 审计日志 + 归档快照 + 导入导出）
- **改动范围**：
  - 新增 `ScoreComponentController`（配置 CRUD + 全量字段校验、排序、归档原子清理、`ConfigChanged` 事务外前置 `GenScoreboard` 归档、`ManualArchive` 快照接口、清 `ScoreBoard` 与 `GameCache`）。
  - 扩展 `ScoreAdjustmentController`（`Admin` 写入 / `Monitor` 只读、精确小数与现有 0day 等级两态、编辑仅改原因不重算 0day `Delta`、乐观锁 `ExpectedRevision` + 精确约束名 `23505 -> 409`、软作废/恢复、转项 `Category` 同步、可选补发更正公告、单条编辑历史、全局审计日志与防注入 BOM CSV 导出、`GetZeroDayStats` 按 `EnableZeroDayPreset && !IsVoided` 升 `decimal`、`/teams/search` 放宽 `[RequireMonitor]` 且脱敏 `TeamToken`）。
  - 更新 `TransferGame` / `GameExportService` / `GameImportService`（按 `Key` 映射 + 旧版 ZIP 兼容）。
- **验收标准**：
  - 新增 API 集成测试覆盖完整生命周期、并发编辑 `409`、编辑 0day 原因不覆写 `Delta`、归档/删项/重名保护、`Monitor` 只读鉴权（含 `TeamToken` 脱敏与越权 `403`）、`ConfigChanged` / `ManualArchive` 快照生成（验证无嵌套事务报错）、`GameExportImportTests` 全绿。

### Iteration 4：管理端与监控台前端（评分项配置 + 录入衔接 + 共享编辑历史/快照 UI）
- **改动范围**：
  - 重新生成/更新 `src/GZCTF/ClientApp/src/Api.ts`（`pnpm genapi`）、更新 `AdminScoreApi.ts`、`AdminTeamProgressApi.ts` 与中英文 `i18n`。
  - 升级 `pages/admin/games/[id]/score-adjustment.tsx`（顶部评分项与公式配置卡片 + 快照入口 + 下方按项录入小数/0day 级别表单）。
  - 抽取共享组件 `<ScoreAuditPanel />`，同时接入 `/admin/games/:id/score-ledger`（`Admin` 读写）与 **`WithGameMonitor.tsx` 新增 Tab `/games/:id/monitor/score-audit`**（`Monitor` 只读）。
  - 适配 `zeroday-bonus-ledger.tsx` 与 `team-progress.tsx`。
- **验收标准**：
  - `pnpm build` 与 TypeScript 检查零错误；分别以 `Admin` 与 `Monitor` 角色手工联调全流程通过（验证 `Monitor` 可正常进入 `/games/:id/monitor/score-audit` 且无法触发写操作）。

### Iteration 5：选手端排行榜与折线图升级 + 端到端全链路验收
- **改动范围**：
  - 升级 `ScoreboardTable.tsx`、`mobile/ScoreboardTable.tsx`（全模式分项列显示原始分、`Disabled` 模式分页前切列排序 + 临时序号提示、`Composite` 模式总分列 + Hover 中间产物 Tooltip、`LegacySum` 原样兼容、窄屏固定列防溢出）。
  - 升级 `ScoreboardItemModal.tsx`、`mobile/ScoreboardItemModal.tsx`、`TeamRank.tsx`。
  - 升级 `ScoreTimeLine.tsx`（默认按狩猎列、列切换器、赛前基线无重复起点、赛后时间窗扩展、自适应 Y 轴与精确小数 Tooltip）。
- **验收标准**：
  - 本地 Docker 完整端到端验收：
    1. 导入 `online_db` 脱敏快照，验证 `GameId=2` 页面展示、API 与 Excel 导出与线上 100% 一致；
    2. 新建决赛演练赛：默认 `Disabled` 模式（各列独立、折线图看现场测评、点击列头切临时排序）→ 录入 0day 与路演小数分 → 测试录错编辑（含仅改 0day 原因不重算 `Delta`）、软作废/恢复、并发冲突 `409`、Monitor 只读审计台与 CSV 导出 → 切换 `Composite`（`50% / 30% / 20%`）→ 验证表格原始分 + 精确总分、四级同分打破、`LiveLatest`（含交 Flag 后自动更新）与归档快照落库、Excel 导出与手算 100% 吻合。

---

## 8. 生产发布与回滚检查清单

1. **升级前备份与基线采集**：在 `ncoai` 手动执行一次 `pgbackrest` 备份；给当前运行镜像打回滚标签 `online-gzctf:pre-custom-scoring-<date>`；导出 `GameId=2` 全部 313 支队伍排行榜 JSON 快照。
2. **先验测试栈**：先在 `gzctf_final_test`（`38081`）执行停旧启新部署，完整验证迁移、配置、录入/编辑历史、Monitor 审计台、快照与排行榜。
3. **线上短窗切流**：因迁移会将 `ScoreAdjustments.Delta` 从 `integer` 转为 `numeric(18,4)`，禁止新旧容器并行读写同一库；须先 `docker stop online_gzctf` → 再启动新镜像由 `PrelaunchHelper` 自动完成迁移（预计耗时数秒）。
4. **线上即刻校验**：启动后立即运行 `GameId=2` 313 支队伍快照比对脚本，确认零差异。
5. **回滚预案**：如遇异常，停新容器 → 用 `pgbackrest` 恢复升级前库快照 → 启动 `online-gzctf:pre-custom-scoring-<date>`（新旧版本分别使用 `_v2` 与原缓存键，Redis 无需清空也不会互相污染）。
