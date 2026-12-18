# OpenHarmony CTF 类 Excel 自定义总分公式引擎与预置模板设计方案

- **版本**：v1.2（已合入源码级二轮审计全部 4 项 P0 与 2 组 P1 修正，定稿待确认开工）
- **日期**：2026-12-18
- **前置基线**：基于已落地的 v2.1 自定义评分项架构（`dev` 分支，`docs/plans/2026-12-18-custom-scoring-components-design.md`）
- **核心产品决议**：
  1. **不持久化自定义模板**：仅保留 6 套系统动态预置模板（随当前比赛评分项自动生成），不新增 `ScoreFormulaPresets` 表与额外 Controller。
  2. **公式不对选手公开**：`CustomTotalFormula` 仅在 Admin 配置接口、Admin/Monitor 成绩快照与 Admin/Monitor 导出的 Excel 副表中可见，**绝不出现在公开 `/api/game/{id}/scoreboard` 接口或公开排行榜页面**。
  3. **严格防泄露内部通道**：`CustomFormula` 模式下，公开 `/scoreboard` 仅输出 `ShowOnScoreboard == true` 的评分项与最终 `TotalScore`；通过 `ScoreboardModel` 的 `[JsonIgnore]` 内部 MemoryPack 字段把公式原文、全部未归档项统计基准及全队原始分安全传递给快照与 Excel 导出。
  4. **变量引用统一采用不可变规范 `Key`**：收紧 `Key` 正则并加入保留字黑名单，配合前端「中文名 + Key」一键插入芯片。

---

## 1. 全链路小数精确性保障

1. **数据库存储（PostgreSQL `numeric(18,4)`）**：`ScoreAdjustments.Delta`、`ScoreAdjustmentAuditLogs.OldDelta/NewDelta`、`GameScoreComponents.Weight/MaxScore` 全部为精确十进制 `numeric(18,4)`。
2. **输入校验**：录入/编辑接口强制限制小数位 ≤ 4 位、绝对值上限 `100,000,000`，拒绝静默截断。
3. **计算引擎（C# `decimal` + `MidpointRounding.AwayFromZero`）**：
   - 全程使用 128 位十进制 `decimal`（28~29 位有效数字）与标准四舍五入；
   - 所有预置归一化模板严格遵循**先乘后除**（如 `DIV(MAX(ctf, 0) * 20, MAX_RAW(ctf))`），避免 `1/3 * 30` 中间精度漂移导致后续 `IF`/`FLOOR` 边界误判；
   - 数字字面量统一用 `CultureInfo.InvariantCulture` 解析。
4. **缓存、前端与 Excel**：MemoryPack 直接序列化 `decimal` 16 字节定点结构；前端仅作 `formatScoreNumber` 只读展示，不参与加权求和；Excel 显式绑定数字单元格格式（`0.00` / `0.####`）。

---

## 2. 总分模式（4 态隔离）

```csharp
public enum TotalScoreMode
{
    Disabled,       // 默认：不计算总分，各评分项独立展示与临时排序
    Composite,      // 结构化配置：每项单独配公式与权重，先舍入再求和
    CustomFormula,  // 新增：类 Excel 自定义总分公式（支持跨项逻辑与动态预置模板）
    LegacySum       // 历史初赛兼容：CTF + 调分 1:1 累加（GameId=2 0 差异）
}
```

---

## 3. 类 Excel 公式语法、词法与安全规范

### 3.1 `Key` 规范与保留字黑名单（P0 #4 修复）

- **统一收紧校验**：`ScoreComponentController` 与 `GameImportService` 同步收紧新创建/导入的 `Key` 正则为：
  ```text
  ^[a-z][a-z0-9_]{0,31}$
  ```
  - 禁止数字开头（如 `0day`）与连字符 `-`（如 `zero-day`，避免词法拆成减法）；
  - 留空自动生成易读顺序 Key：`item_1`、`item_2`...（取代随机十六进制 `custom_xxxxxxxx`）。
- **大小写不敏感保留字黑名单**（禁止作为评分项 `Key`）：
  `if`, `and`, `or`, `not`, `div`, `mod`, `round`, `floor`, `ceil`, `abs`, `min`, `max`, `clamp`, `sum`, `avg`, `raw`, `max_raw`, `min_raw`, `avg_raw`, `full`, `solved`, `true`, `false`。
- **历史不合规 `Key` 兼容**：如库中已存在历史不合规 `Key`（如含 `-`），管理端组件表标示不可直接用于公式，导入旧 ZIP 时若检测到不合规 `Key` 且未冲突则自动规范化（`-` → `_`、数字开头加 `item_` 前缀）并同步重写引用。

### 3.2 内置数据访问器与边界语义（P0 #2 / #3 修复）

| 写法 | 含义 | 精确边界语义 |
| :--- | :--- | :--- |
| `key` 或 `RAW(key)` | 当前队伍在 `key` 项的原始分 | `decimal`（允许正/零/负） |
| `MAX_RAW(key)` | 全场有效排榜队（`RankOverall`）最高原始分 $R_{\max}$ | **下界截断为 `0m`**（`Math.Max(0m, max)`），彻底防止全队为负分时出现负负得正得满分；无 Division 视为拥有 `RankOverall` |
| `MIN_RAW(key)` | 全场有效排榜队最低原始分 | 如实取最小值（可为负）；无有效排榜队返回 `0m` |
| `AVG_RAW(key)` | 全场有效排榜队平均原始分 | 分母为**全部有效排榜队数（含 0 分队）**；无有效排榜队返回 `0m` |
| `FULL(key)` | 固定满分基准 | `CtfChallenges` 取启用题目静态满分和（`ConfiguredScore ?? OriginalScore`）；`ManualAdjustment` 取 `MaxScore ?? 0m` |
| `SOLVED()` | 当前队伍解出的 `(Track, Level)` 总数 | 时间轴回放时按每对 `(TrackId, Level)` 首次正分达成的真实时刻动态累加 |

> `RAW` / `MAX_RAW` / `MIN_RAW` / `AVG_RAW` / `FULL` 的参数必须是静态评分项标识，在解析期校验存在性并静态提取 `ReferencedComponentKeys`。

### 3.3 运算符与内置函数（P1 #5 修复）

- **算术运算符**：
  - 二元：`+`、`-`、`*`、`/`（安全除法：分母为 `0m` 时返回 `0m`）
  - 一元前缀：`+`、`-`（支持 `+a`、`-a`、`-(a + b)`）
  - **后缀百分比 `%`**（类 Excel 语义）：`20%` 解析为 `0.2m`（如 `ctf * 20% + roadshow * 30%` 等价于 `ctf * 0.2 + roadshow * 0.3`）。**绝不将 `%` 用作二元取模**；取模使用显式函数 `MOD(a, b)`（`b == 0` 安全返回 `0m`）。
  - 括号：`( )`
- **比较运算符**（强类型返回 `Bool`，仅限条件位置）：
  - `>`、`>=`、`<`、`<=`、`==` / `=`（兼容 Excel 单等号判等）、`!=` / `<>`（兼容 Excel 不等号）
  - **禁止前导 `=`**：若公式以 `=` 开头，解析期明确报错 `"请直接输入表达式，无需以 '=' 开头"`，同时防 Excel 导出副表被当公式单元格触发 `#NAME?`。
- **逻辑函数（短路求值）**：`AND(b1, b2, ...)`、`OR(b1, b2, ...)`、`NOT(b)`
- **条件分支（惰性求值）**：`IF(cond, thenExpr, elseExpr)`
- **数学与聚合函数**：
  - `DIV(a, b)` / `DIV(a, b, fallback)`：安全除法（`b == 0` 返回 `fallback`，默认 `0m`）
  - `MOD(a, b)`：安全取模（`b == 0` 返回 `0m`）
  - `ROUND(x, digits)`：`MidpointRounding.AwayFromZero`，`digits` 必须为 `0..4` 的静态整数常量（明确要求双参数避免歧义）
  - `FLOOR(x)`、`CEIL(x)`、`ABS(x)`
  - `MIN(a, b, ...)`、`MAX(a, b, ...)`
  - `CLAMP(x, lo, hi)`：**安全区间截断**——当 `lo > hi`（例如开赛初期 `CLAMP(ctf, 10, MAX_RAW(ctf))` 遇到 `MAX_RAW == 0`）时不抛 `ArgumentException`，统一规范为 `Math.Clamp(x, Math.Min(lo, hi), Math.Max(lo, hi))`
  - `SUM(a, b, ...)`、`AVG(a, b, ...)`

### 3.4 安全与硬资源限制

- 最大长度 `2000` 字符、最大 `256` Token、最大 AST 深度 `32`、最大 AST 节点 `256`、单函数最多 `16` 参数；无循环、无赋值、无反射/代码执行。
- 静态类型检查：顶层返回必须为 `Number`；条件位置必须为 `Bool`；未知或已归档 `Key` 报错精准到 `(startPos, length)`。
- 算术溢出防护：`checked` 捕获 `OverflowException`；Dry-Run 预览返回具体报错与队伍名，运行时记 Warning 日志并兜底返回 `0m`。

---

## 4. 系统内置 6 套动态预置模板（P0 #2 精度与等价性修复）

由 `GET /api/admin/games/{gameId}/score-config` 根据当前比赛未归档评分项动态生成（不入库持久化）：

| 模板 ID | 名称 | 生成公式（严格先乘后除 + 负分截零） |
| :--- | :--- | :--- |
| `from_current_composite` | 按当前分项配置生成等价公式 | 精确镜像 `Composite` 逻辑：`MaxNormalized` 展开为 `ROUND(CLAMP(DIV(MAX(k, 0) * w, MAX_RAW(k)), 0, w), d)`（未开 `ClampNegativeToZero` 时去 `MAX(k, 0)`）；`FixedMaxNormalized` 展开为 `ROUND(DIV(MAX(k, 0) * w, FULL(k)), d)`；`LinearWeight` 展开为 `ROUND(k * w, d)` |
| `ohctf_20_30_50` | 决赛三段式（20 / 30 / 50 最高分归一化） | `ROUND(DIV(MAX(ctf, 0) * 20, MAX_RAW(ctf)), 2) + ROUND(DIV(MAX(k2, 0) * 30, MAX_RAW(k2)), 2) + ROUND(DIV(MAX(k3, 0) * 50, MAX_RAW(k3)), 2)` |
| `max_norm_equal` | 全场最高分归一化（各项均分 100 分） | 为各未归档公开项均分权重，使用 `ROUND(DIV(MAX(k, 0) * w, MAX_RAW(k)), 2)` |
| `fixed_max_norm` | 固定满分制归一化 | 按 `ROUND(DIV(MAX(k, 0) * w, FULL(k)), 2)` 展开（无 `MaxScore` 项以 `100` 占位） |
| `direct_sum` | 原始分 1:1 直接累加 | `k1 + k2 + k3` |
| `threshold_and_cap` | 达标门槛 + 上限封顶示例 | `ROUND(DIV(MAX(ctf, 0) * 40, MAX_RAW(ctf)), 2) + ROUND(MAX(k2, 0) * 30%, 2) + IF(ctf >= 100, CLAMP(k3, 0, 30), 0)` |

---

## 5. 数据模型、内部安全通道与缓存版本（P0 #1 & P1 #6 修复）

### 5.1 数据库变更（仅 3 列，零新增表）
- `Games` 表新增：
  - `CustomTotalFormula` (`varchar(2000)`, nullable)
  - `CustomFormulaRoundingDigits` (`integer`, default `2`, 范围 `0..4`)
- `GameScoreCalculationSnapshots` 表新增：
  - `FormulaExpression` (`varchar(2000)`, nullable)
- `SnapshotComponentMeta`（快照 JSON）增量补充可选字段：`MinRaw`、`AvgRaw`、`FixedFullScore`、`ReferencedByFormula`（完全兼容已有快照反序列化）。

### 5.2 `ScoreboardModel` 的 `[JsonIgnore]` 内部安全通道（P0 #1 核心修复）
在 `ScoreboardModel` 上新增 4 个**仅用于 MemoryPack 缓存与后端内部服务消费、严格标注 `[JsonIgnore]` 绝不输出到公开 JSON** 的字段：
```csharp
[JsonIgnore]
public string? InternalCustomFormula { get; set; }

[JsonIgnore]
public int InternalCustomFormulaRoundingDigits { get; set; } = 2;

[JsonIgnore]
public List<InternalScoreComponentMeta> InternalAllComponents { get; set; } = [];

[JsonIgnore]
public Dictionary<int, Dictionary<Guid, decimal>> InternalAllTeamRawScores { get; set; } = [];
```
- **公开 `/api/game/{id}/scoreboard`**：`System.Text.Json` 忽略所有 `Internal*` 字段；公开 `ScoreComponents` 与 `item.ComponentScores` 在 `CustomFormula` 模式下**严格只包含 `ShowOnScoreboard == true` 的未归档项**，做到 **0 公式泄露、0 隐藏项泄露**。
- **`ScoreboardSnapshotService.BuildPayloads` 与 `ExcelHelper.GetScoreboardExcel`**：优先读取 `Internal*` 字段，完整记录生效公式原文、全部未归档项（含隐藏内部项）的 `R_max / MIN / AVG / FULL` 基准及全队原始分；即使所有项都取消了公开展示，Excel 副表与快照依然完整无缺。
- **硬性集成测试兜底**：对 `GET /api/game/{id}/scoreboard` 原始响应字符串断言 `DoesNotContain(formulaText)` 且 `DoesNotContain(hiddenComponentKey)`、`DoesNotContain(hiddenComponentName)`。

### 5.3 缓存键直接升 `_v3_`（P1 #6 修复）
- `CacheKey.ScoreBoard(int)` / `CacheKey.ScoreBoard(string)` → `_ScoreBoard_v3_{id}`
- `CacheKey.GameCache(int)` → `_GameCache_v3_{id}`
- 彻底杜绝本地/测试/预发 Redis 中已存在的 `_v2_` MemoryPack 缓存引发反序列化冲突。

---

## 6. 计分引擎、折线图 `SOLVED()` 精确回放与状态机联动（P0 #3 & P1 #6 修复）

1. **折线图 `'total'` 曲线与 `SOLVED()` 0.00 误差回放（P0 #3 修复）**：
   - 在 `GameRepository.GenScoreboard` 构建 `CtfTimelineRecord` 时，按提交时间排序记录每队每个 `(TrackId, Level)` 首次达成正分的事件，新增 `bool IsFirstSolvedPair` 字段；
   - 回放 `CustomFormula` 的 `'total'` 曲线时，在每个时间点同步累加 `runningRaw[key]` 与 `runningSolvedCount`，调用同一套 `CompiledFormula.Evaluate` 并 `RoundScore`；
   - 若某队无任何得分事件（`events.Count == 0`）但公式返回非零结果（如含保底常量），补单点 `[gameStartUtc, finalTotalScore]`，确保任意公式下折线图终点与排行榜总分 **0.00 偏差**。
2. **同分打破（Tie-Break）**：
   - `CustomFormula` 模式下，`ScoreboardScoringEngine.CompareItems` **强制忽略 `TieBreakMetric`、一律按 `RawScore` 降序比较**，随后按 `LastSubmissionTime` 升序（`MinValue` 视为 `MaxValue`），最后 `TeamId` 升序；管理端前端在 `CustomFormula` 模式下隐藏/禁用 `TieBreakMetric` 选择框避免误导。
3. **跨模式切换与保护/归档闭环（P1 #6 修复）**：
   - **`PUT /score-config` 切入 `CustomFormula` 时强制重校验**：哪怕未改公式文本（例如 `CustomFormula → Disabled → 删除/归档了某项 → 切回 CustomFormula`），也必须重新解析并校验原 `CustomTotalFormula` 引用的所有项依然存在且未归档，否则返回 `400`；
   - **删除 / 归档引用拦截**：当 `TotalScoreMode == CustomFormula` 时，`DeleteComponent` 与 `SetArchiveStatus(IsArchived=true)` 静态检查 `CustomTotalFormula` 的引用集，被引用项返回 `400` 拒绝操作；
   - **自动归档触发全覆盖**：`ScoreComponentController` 中 `UpdateScoreConfig`、`UpdateComponent`（如修改被 `FULL(key)` 引用项的 `MaxScore` 或修改 `TieBreakOrder`）、`ReorderComponents`（修改 `TieBreakOrder`）、`SetArchiveStatus` 均将 `ConfigChanged` 自动归档条件从 `Composite` 扩展至 `Composite or CustomFormula`；
   - **`ScoreboardCacheHandler`**：`TotalScoreMode is Composite or CustomFormula` 均自动维护 `LiveLatest`，切出时自动清理；
   - **`GameImportService`**：导入含 `CustomTotalFormula` 的 ZIP 包时，在 `ImportScoreComponentsAsync` 末尾调用公式校验器，校验不通过则回滚导入事务。

---

## 7. API 与全前端 4 态清单（P1 #6 修复）

### 7.1 后端 API（全在 `ScoreComponentController`）
- `GET /api/admin/games/{gameId}/score-config`（`[RequireAdmin]`）：补充 `customTotalFormula`、`customFormulaRoundingDigits`、`builtinFormulaPresets`。
- `PUT /api/admin/games/{gameId}/score-config`（`[RequireAdmin]`）：补充 `customTotalFormula`、`customFormulaRoundingDigits`，强校验并自动归档快照 + 清缓存。
- `POST /api/admin/games/{gameId}/score-config/formula/preview`（`[RequireAdmin]`）：无副作用 Dry-Run 试算，返回 `{ valid, errors: [{ message, startPos, length }], warnings, referencedKeys, globalStats, rows: [{ teamId, teamName, currentRank, previewRank, currentTotal, previewTotal, rawByKey }] }`。

### 7.2 前端全量 4 态适配清单（覆盖全部硬编码 `Composite` 位置）
1. **`score-adjustment.tsx`**：总分模式新增 `CustomFormula`；展开公式工作台（6 套动态模板套用、评分项 `名称 (key)` / `MAX_RAW` / `FULL` 芯片、函数芯片、等宽输入框 + 舍入位数、实时「试算预览」排名/总分对比表与错误字符高亮）；新建评分项开放可选 `Key` 输入框（默认 `item_1`/`item_2`）；`CustomFormula` 下禁用 `TieBreakMetric`。
2. **`ScoreboardTable.tsx` & `mobile/ScoreboardTable.tsx`**：`hasTotalColumn = mode === 'Composite' || mode === 'CustomFormula'`；`CustomFormula` 展示 `总分` 列（按 `CustomFormulaRoundingDigits` 或 2 位展示）+ 公开分项原始分列，**不显示公式原文与单项折算 Tooltip**。
3. **`ScoreboardItemModal.tsx` & `mobile/ScoreboardItemModal.tsx`**：`CustomFormula` 顶部展示 `总分`，下方展示「分项原始分明细」（不展示单项折算列与公式原文）。
4. **`TeamRank.tsx`**：`mode === 'Composite' || mode === 'CustomFormula'` 统一按总分小数格式展示。
5. **`ScoreTimeLine.tsx`**：`CustomFormula` 模式下 `'total'` 曲线顶部显示中性提示 `"注：总分曲线按当前统计基准实时回放"`（不泄露公式原文）。
6. **`ScoreAuditPanel.tsx`（Admin + Monitor 只读）**：快照明细弹窗在 `CustomFormula` 模式下顶部展示 **`公式原文`** 与全部评分项（含内部隐藏项）的 `R_max / MIN / AVG / FULL` 基准及每队原始分/总分明细。

---

## 8. 迭代计划（Iteration A–D）

- **Iteration A**：纯 `decimal` 表达式引擎（Lexer / Parser / AST / TypeCheck / Evaluator，含后缀 `%`、`MOD`、安全 `CLAMP`、`MAX_RAW` 下界 0、精确错误定位）+ 45+ 单元测试。
- **Iteration B**：`Game` / `GameScoreCalculationSnapshot` 迁移 + `CacheKey` `_v3_` + `ScoreboardModel` `[JsonIgnore] Internal*` 通道 + `ScoreboardScoringEngine`（含 `IsFirstSolvedPair` `SOLVED()` 时间线精确回放）+ `ScoreboardSnapshotService` / `ScoreboardCacheHandler` / `ExcelHelper` / `TransferGame` / `GameImportService`。
- **Iteration C**：`ScoreComponentController`（规范 `Key` + 保留字黑名单、Dry-Run 预览、6 套动态内置模板、引用防删/归档、切入重校验、`CustomFormula` 自动归档）+ 全量后端集成测试（含公开 `/scoreboard` 原始 JSON 零泄露硬断言）。
- **Iteration D**：前端 7 处组件 4 态适配 + 公式工作台 + 在真实决赛 3-Level Track 数据（`db_final_test`）上跑完整浏览器 E2E 验收。
