import {
  ActionIcon,
  Alert,
  Badge,
  Button,
  Card,
  Checkbox,
  Code,
  Collapse,
  Divider,
  Group,
  Modal,
  NumberInput,
  ScrollArea,
  SegmentedControl,
  Select,
  SimpleGrid,
  Stack,
  Switch,
  Table,
  Text,
  Textarea,
  TextInput,
  Title,
  Tooltip,
} from '@mantine/core'
import { showNotification } from '@mantine/notifications'
import {
  mdiArchiveArrowDownOutline,
  mdiArchiveArrowUpOutline,
  mdiArrowDown,
  mdiArrowUp,
  mdiCameraOutline,
  mdiChevronDown,
  mdiChevronUp,
  mdiCogOutline,
  mdiDeleteOutline,
  mdiFunctionVariant,
  mdiPencilOutline,
  mdiPlayOutline,
  mdiPlus,
} from '@mdi/js'
import { Icon } from '@mdi/react'
import { FC, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useParams } from 'react-router'
import { WithGameEditTab } from '@Components/admin/WithGameEditTab'
import { showErrorMsg } from '@Utils/Shared'
import { ScoreFormulaMode, TieBreakMetric, TotalScoreMode } from '@Api'
import {
  archiveScoreComponent,
  createScoreAdjustment,
  createScoreComponent,
  createScoreSnapshot,
  deleteScoreComponent,
  formatScoreNumber,
  FormulaPreviewResponseDto,
  GameScoreConfigDto,
  previewScoreFormula,
  getScoreConfig,
  getTeamComponentSummary,
  reorderScoreComponents,
  ScoreAdjustmentCategory,
  ScoreComponentDto,
  searchTeams,
  TeamComponentScoreSummary,
  TeamSearchResult,
  updateScoreComponent,
  updateScoreConfig,
  ZeroDaySeverity,
} from '@Utils/AdminScoreApi'

const SeverityMultipliers: Record<ZeroDaySeverity, number> = {
  Critical: 100,
  High: 60,
  Medium: 30,
  Low: 10,
}

const SeverityOptions = [
  { value: 'Critical', label: 'Critical（严重 ×100）' },
  { value: 'High', label: 'High（高危 ×60）' },
  { value: 'Medium', label: 'Medium（中危 ×30）' },
  { value: 'Low', label: 'Low（低危 ×10）' },
]

const FormulaOptions: { value: ScoreFormulaMode; label: string }[] = [
  { value: 'Excluded', label: '不计入总分（仅独立记录与展示）' },
  { value: 'MaxNormalized', label: '全场最高分归一化（原始分 / 最高分 × 权重）' },
  { value: 'FixedMaxNormalized', label: '固定满分归一化（原始分 / 设定满分 × 权重）' },
  { value: 'LinearWeight', label: '直接线性加权（原始分 × 权重）' },
]

const FormulaShortLabels: Record<ScoreFormulaMode, string> = {
  Excluded: '不计入总分',
  MaxNormalized: '最高分归一化',
  FixedMaxNormalized: '固定满分归一化',
  LinearWeight: '直接线性加权',
}

const ModeLabels: Record<TotalScoreMode, string> = {
  Disabled: '不计算总分（各列独立展示）',
  Composite: '启用综合加权总分',
  CustomFormula: '启用类 Excel 自定义公式',
  LegacySum: '历史初赛兼容模式（1:1 累加）',
}

const VALID_FORMULA_KEY_RE = /^[a-z][a-z0-9_]{0,31}$/

const QUICK_FUNCTIONS: { label: string; snippet: string; tip: string }[] = [
  { label: 'DIV(a, b)', snippet: 'DIV( , )', tip: '安全除法（分母为 0 自动返回 0）' },
  { label: 'ROUND(x, 2)', snippet: 'ROUND( , 2)', tip: '标准四舍五入（0~4 位小数）' },
  { label: 'MAX(x, 0)', snippet: 'MAX( , 0)', tip: '取最大值 / 负分截零' },
  { label: 'MIN(a, b)', snippet: 'MIN( , )', tip: '取最小值 / 上限截断' },
  { label: 'CLAMP(x, 0, 100)', snippet: 'CLAMP( , 0, 100)', tip: '安全区间限制' },
  { label: 'IF(条件, 真, 假)', snippet: 'IF( >= 100, , 0)', tip: '条件分支（惰性求值）' },
  { label: 'SUM(...)', snippet: 'SUM( , )', tip: '多项求和' },
  { label: 'AVG(...)', snippet: 'AVG( , )', tip: '多项平均' },
  { label: 'MOD(a, b)', snippet: 'MOD( , )', tip: '安全取模' },
  { label: 'SOLVED()', snippet: 'SOLVED()', tip: '队伍已解出 (Track, Level) 关卡数' },
  { label: '20%', snippet: '20%', tip: '类 Excel 百分比后缀（= 0.2）' },
]

const ScoreAdjustment: FC = () => {
  const { t } = useTranslation()
  const { id } = useParams()
  const gameId = Number(id)

  // Score config state
  const [config, setConfig] = useState<GameScoreConfigDto | null>(null)
  const [configOpen, setConfigOpen] = useState(true)
  const [savingConfig, setSavingConfig] = useState(false)
  const [modeDraft, setModeDraft] = useState<TotalScoreMode>('Disabled')
  const [primarySortDraft, setPrimarySortDraft] = useState<string>('')
  const [defaultTimelineDraft, setDefaultTimelineDraft] = useState<string>('')
  const [formulaDraft, setFormulaDraft] = useState<string>('')
  const [formulaDigitsDraft, setFormulaDigitsDraft] = useState<string | number>(2)
  const [selectedPresetId, setSelectedPresetId] = useState<string>('')
  const [previewingFormula, setPreviewingFormula] = useState(false)
  const [formulaPreview, setFormulaPreview] = useState<FormulaPreviewResponseDto | null>(null)
  const formulaInputRef = useRef<HTMLTextAreaElement | null>(null)

  // Component modal state
  const [compModalOpen, setCompModalOpen] = useState(false)
  const [editingComp, setEditingComp] = useState<ScoreComponentDto | null>(null)
  const [compKey, setCompKey] = useState('')
  const [compName, setCompName] = useState('')
  const [compFormula, setCompFormula] = useState<ScoreFormulaMode>('Excluded')
  const [compWeight, setCompWeight] = useState<string | number>(0)
  const [compMaxScore, setCompMaxScore] = useState<string | number>('')
  const [compRoundingDigits, setCompRoundingDigits] = useState<string | number>(2)
  const [compClampNeg, setCompClampNeg] = useState(true)
  const [compZeroDayPreset, setCompZeroDayPreset] = useState(false)
  const [compShowOnBoard, setCompShowOnBoard] = useState(true)
  const [compPublishNotice, setCompPublishNotice] = useState(false)
  const [compTieBreakOrder, setCompTieBreakOrder] = useState<string | number>('')
  const [compTieBreakMetric, setCompTieBreakMetric] = useState<TieBreakMetric>('Weighted')
  const [savingComp, setSavingComp] = useState(false)

  // Snapshot modal state
  const [snapModalOpen, setSnapModalOpen] = useState(false)
  const [snapNote, setSnapNote] = useState('')
  const [savingSnap, setSavingSnap] = useState(false)

  // Team search & entry modal state
  const [query, setQuery] = useState('')
  const [teams, setTeams] = useState<TeamSearchResult[]>([])
  const [searching, setSearching] = useState(false)

  const [entryOpen, setEntryOpen] = useState(false)
  const [selectedTeam, setSelectedTeam] = useState<TeamSearchResult | null>(null)
  const [teamSummaries, setTeamSummaries] = useState<TeamComponentScoreSummary[]>([])
  const [entryComponentId, setEntryComponentId] = useState<string>('')
  const [entryCategory, setEntryCategory] = useState<ScoreAdjustmentCategory>('Manual')
  const [entrySeverity, setEntrySeverity] = useState<ZeroDaySeverity>('High')
  const [entryDelta, setEntryDelta] = useState<string | number>(0)
  const [entryReason, setEntryReason] = useState('')
  const [entryRelatedInfo, setEntryRelatedInfo] = useState('')
  const [entryPublishNotice, setEntryPublishNotice] = useState(false)
  const [savingEntry, setSavingEntry] = useState(false)

  const loadConfig = useCallback(async () => {
    try {
      const cfg = await getScoreConfig(gameId)
      setConfig(cfg)
      setModeDraft(cfg.totalScoreMode)
      setPrimarySortDraft(cfg.primarySortComponentId ?? '')
      setDefaultTimelineDraft(cfg.defaultTimelineComponentId ?? '')
      setFormulaDraft(cfg.customTotalFormula ?? '')
      setFormulaDigitsDraft(cfg.customFormulaRoundingDigits ?? 2)
      setFormulaPreview(null)
    } catch (e) {
      showErrorMsg(e, t)
    }
  }, [gameId, t])

  useEffect(() => {
    loadConfig()
  }, [loadConfig])

  const activeComponents = useMemo(
    () => (config?.components ?? []).filter((c) => !c.isArchived),
    [config]
  )

  const activeManualComponents = useMemo(
    () => activeComponents.filter((c) => c.kind === 'ManualAdjustment'),
    [activeComponents]
  )

  const includedComponents = useMemo(
    () => activeComponents.filter((c) => c.formulaMode !== 'Excluded'),
    [activeComponents]
  )

  const weightSum = useMemo(
    () => includedComponents.reduce((acc, c) => acc + c.weight, 0),
    [includedComponents]
  )

  const selectedEntryComp = useMemo(
    () => activeManualComponents.find((c) => c.id === entryComponentId),
    [activeManualComponents, entryComponentId]
  )

  const insertFormulaSnippet = (snippet: string) => {
    const el = formulaInputRef.current
    if (!el) {
      setFormulaDraft((prev) => (prev ? `${prev} ${snippet}` : snippet))
      setFormulaPreview(null)
      return
    }
    const start = el.selectionStart ?? formulaDraft.length
    const end = el.selectionEnd ?? formulaDraft.length
    const next = formulaDraft.slice(0, start) + snippet + formulaDraft.slice(end)
    setFormulaDraft(next)
    setFormulaPreview(null)
    requestAnimationFrame(() => {
      el.focus()
      const caret = start + snippet.length
      el.setSelectionRange(caret, caret)
    })
  }

  const applySelectedPreset = () => {
    const preset = (config?.builtinFormulaPresets ?? []).find((p) => p.id === selectedPresetId)
    if (!preset) return
    setFormulaDraft(preset.formula)
    setFormulaDigitsDraft(preset.roundingDigits)
    setFormulaPreview(null)
    showNotification({ color: 'blue', autoClose: 2000, message: `已套用预置模板「${preset.name}」，可先试算预览再保存` })
  }

  const runFormulaPreview = async () => {
    const digits = typeof formulaDigitsDraft === 'number' ? formulaDigitsDraft : Number(formulaDigitsDraft || 2)
    setPreviewingFormula(true)
    try {
      const res = await previewScoreFormula(gameId, {
        formula: formulaDraft,
        roundingDigits: Math.min(4, Math.max(0, Math.round(digits))),
      })
      setFormulaPreview(res)
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setPreviewingFormula(false)
    }
  }

  const saveGameScoreConfig = async () => {
    const digits = typeof formulaDigitsDraft === 'number' ? formulaDigitsDraft : Number(formulaDigitsDraft || 2)
    if (modeDraft === 'CustomFormula' && !formulaDraft.trim()) {
      showNotification({ color: 'red', message: '请先输入或套用自定义总分公式' })
      return
    }
    setSavingConfig(true)
    try {
      const updated = await updateScoreConfig(gameId, {
        totalScoreMode: modeDraft,
        primarySortComponentId: primarySortDraft || null,
        defaultTimelineComponentId: defaultTimelineDraft || null,
        customTotalFormula: modeDraft === 'CustomFormula' || formulaDraft.trim() ? formulaDraft.trim() : null,
        customFormulaRoundingDigits: Math.min(4, Math.max(0, Math.round(digits))),
      })
      setConfig(updated)
      setFormulaDraft(updated.customTotalFormula ?? '')
      setFormulaDigitsDraft(updated.customFormulaRoundingDigits ?? 2)
      setFormulaPreview(null)
      showNotification({ color: 'teal', autoClose: 2200, message: '比赛计分模式配置已保存并刷新排行榜' })
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setSavingConfig(false)
    }
  }

  const openCreateComponent = () => {
    setEditingComp(null)
    setCompKey('')
    setCompName('')
    setCompFormula('Excluded')
    setCompWeight(0)
    setCompMaxScore('')
    setCompRoundingDigits(2)
    setCompClampNeg(true)
    setCompZeroDayPreset(false)
    setCompShowOnBoard(true)
    setCompPublishNotice(false)
    setCompTieBreakOrder('')
    setCompTieBreakMetric('Weighted')
    setCompModalOpen(true)
  }

  const openEditComponent = (comp: ScoreComponentDto) => {
    setEditingComp(comp)
    setCompKey(comp.key)
    setCompName(comp.name)
    setCompFormula(comp.formulaMode)
    setCompWeight(comp.weight)
    setCompMaxScore(comp.maxScore ?? '')
    setCompRoundingDigits(comp.roundingDigits)
    setCompClampNeg(comp.clampNegativeToZero)
    setCompZeroDayPreset(comp.enableZeroDayPreset)
    setCompShowOnBoard(comp.showOnScoreboard)
    setCompPublishNotice(comp.publishNotice)
    setCompTieBreakOrder(comp.tieBreakOrder ?? '')
    setCompTieBreakMetric(comp.tieBreakMetric)
    setCompModalOpen(true)
  }

  const submitComponent = async () => {
    if (!compName.trim()) {
      showNotification({ color: 'red', message: '请输入评分项名称' })
      return
    }
    const w = typeof compWeight === 'number' ? compWeight : Number(compWeight || 0)
    const ms = compMaxScore === '' || compMaxScore === null ? null : Number(compMaxScore)
    const rd = typeof compRoundingDigits === 'number' ? compRoundingDigits : Number(compRoundingDigits || 2)
    const tbo = compTieBreakOrder === '' || compTieBreakOrder === null ? null : Number(compTieBreakOrder)

    setSavingComp(true)
    try {
      const payload = {
        key: editingComp ? undefined : compKey.trim() || null,
        name: compName.trim(),
        formulaMode: compFormula,
        weight: w,
        maxScore: ms,
        roundingDigits: rd,
        clampNegativeToZero: compClampNeg,
        enableZeroDayPreset: compZeroDayPreset,
        showOnScoreboard: compShowOnBoard,
        publishNotice: compPublishNotice,
        tieBreakOrder: tbo,
        tieBreakMetric: compTieBreakMetric,
      }
      if (editingComp) {
        await updateScoreComponent(gameId, editingComp.id, payload)
        showNotification({ color: 'teal', autoClose: 2200, message: `评分项「${payload.name}」已更新` })
      } else {
        await createScoreComponent(gameId, payload)
        showNotification({ color: 'teal', autoClose: 2200, message: `已新建评分项「${payload.name}」（默认不计入总分）` })
      }
      setCompModalOpen(false)
      await loadConfig()
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setSavingComp(false)
    }
  }

  const moveComponent = async (index: number, direction: -1 | 1) => {
    if (!config) return
    const list = [...config.components]
    const target = index + direction
    if (target < 0 || target >= list.length) return
    ;[list[index], list[target]] = [list[target], list[index]]
    try {
      const updated = await reorderScoreComponents(
        gameId,
        list.map((c, idx) => ({
          id: c.id,
          sortOrder: idx,
          tieBreakOrder: c.tieBreakOrder,
          tieBreakMetric: c.tieBreakMetric,
        }))
      )
      setConfig(updated)
    } catch (e) {
      showErrorMsg(e, t)
    }
  }

  const handleDeleteOrArchive = async (comp: ScoreComponentDto) => {
    try {
      if (comp.isArchived) {
        await archiveScoreComponent(gameId, comp.id, false)
        showNotification({ color: 'teal', autoClose: 2200, message: `已取消归档「${comp.name}」` })
      } else if (comp.adjustmentCount > 0) {
        await archiveScoreComponent(gameId, comp.id, true)
        showNotification({ color: 'orange', message: `「${comp.name}」已有历史记录，已转为归档状态` })
      } else {
        await deleteScoreComponent(gameId, comp.id)
        showNotification({ color: 'teal', autoClose: 2200, message: `已删除评分项「${comp.name}」` })
      }
      await loadConfig()
    } catch (e) {
      showErrorMsg(e, t)
    }
  }

  const handleSearch = async () => {
    if (!query.trim()) {
      setTeams([])
      return
    }
    setSearching(true)
    try {
      setTeams(await searchTeams(gameId, query.trim()))
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setSearching(false)
    }
  }

  const openEntryModal = async (team: TeamSearchResult, preferredComponentId?: string) => {
    if (activeManualComponents.length === 0) {
      showNotification({ color: 'yellow', message: '请先在上方新增至少一个自定义评分项（如：路演、0day漏洞）' })
      return
    }
    setSelectedTeam(team)
    const chosen =
      activeManualComponents.find((c) => c.id === preferredComponentId) ?? activeManualComponents[0]
    setEntryComponentId(chosen.id)
    setEntryCategory(chosen.enableZeroDayPreset ? 'ZeroDayBonus' : 'Manual')
    setEntrySeverity('High')
    setEntryDelta(chosen.enableZeroDayPreset ? Math.max(1, team.zeroDayBaseScore) * SeverityMultipliers.High : 0)
    setEntryReason('')
    setEntryRelatedInfo('')
    setEntryPublishNotice(chosen.publishNotice)
    setEntryOpen(true)

    try {
      setTeamSummaries(await getTeamComponentSummary(gameId, team.teamId))
    } catch {
      setTeamSummaries([])
    }
  }

  const onEntryComponentChange = (nextId: string | null) => {
    if (!nextId) return
    setEntryComponentId(nextId)
    const comp = activeManualComponents.find((c) => c.id === nextId)
    if (!comp) return
    setEntryPublishNotice(comp.publishNotice)
    if (comp.enableZeroDayPreset) {
      setEntryCategory('ZeroDayBonus')
      setEntryDelta(Math.max(1, selectedTeam?.zeroDayBaseScore ?? 1) * SeverityMultipliers[entrySeverity])
    } else {
      setEntryCategory('Manual')
      setEntryDelta(0)
    }
  }

  const submitEntry = async () => {
    if (!selectedTeam || !selectedEntryComp) return
    if (!entryReason.trim()) {
      showNotification({ color: 'red', message: '请填写录入理由' })
      return
    }
    const numDelta = typeof entryDelta === 'number' ? entryDelta : Number(entryDelta)
    if (entryCategory === 'Manual' && (Number.isNaN(numDelta) || numDelta === 0)) {
      showNotification({ color: 'red', message: '请输入非零有效分值（支持最多 4 位小数）' })
      return
    }
    setSavingEntry(true)
    try {
      await createScoreAdjustment(gameId, {
        componentId: selectedEntryComp.id,
        teamId: selectedTeam.teamId,
        delta: entryCategory === 'Manual' ? numDelta : 0,
        reason: entryReason.trim(),
        category: selectedEntryComp.enableZeroDayPreset ? entryCategory : 'Manual',
        zeroDaySeverity:
          selectedEntryComp.enableZeroDayPreset && entryCategory === 'ZeroDayBonus' ? entrySeverity : null,
        relatedInfo: entryRelatedInfo.trim() || null,
        publishNotice: entryPublishNotice,
      })
      showNotification({
        color: 'teal',
        message: `已为「${selectedTeam.teamName}」录入「${selectedEntryComp.name}」分值`,
      })
      setEntryOpen(false)
      await loadConfig()
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setSavingEntry(false)
    }
  }

  const submitManualSnapshot = async () => {
    setSavingSnap(true)
    try {
      await createScoreSnapshot(gameId, snapNote.trim() || undefined)
      showNotification({ color: 'teal', autoClose: 2200, message: '已保存不可变成绩归档快照' })
      setSnapModalOpen(false)
      setSnapNote('')
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setSavingSnap(false)
    }
  }

  const zeroDayComp = activeManualComponents.find((c) => c.enableZeroDayPreset)

  return (
    <WithGameEditTab>
      <Stack gap="md">
        {/* 卡片一：评分项与总分比例配置 */}
        <Card withBorder p="lg">
          <Group justify="space-between" mb={configOpen ? 'md' : 0}>
            <Group gap="xs">
              <Icon path={mdiCogOutline} size={0.95} />
              <Title order={4}>评分项与总分比例配置</Title>
              {config && (
                <Badge color={config.totalScoreMode === 'CustomFormula' ? 'teal' : config.totalScoreMode === 'Composite' ? 'indigo' : config.totalScoreMode === 'LegacySum' ? 'grape' : 'gray'}>
                  {ModeLabels[config.totalScoreMode]}
                </Badge>
              )}
              <Badge variant="light" color="blue">
                {activeComponents.length} 个有效项
              </Badge>
            </Group>
            <Group gap="xs">
              <Button
                size="xs"
                variant="light"
                leftSection={<Icon path={mdiCameraOutline} size={0.75} />}
                onClick={() => setSnapModalOpen(true)}
              >
                保存成绩快照
              </Button>
              <Button size="xs" leftSection={<Icon path={mdiPlus} size={0.75} />} onClick={openCreateComponent}>
                新增评分项
              </Button>
              <ActionIcon variant="subtle" onClick={() => setConfigOpen((o) => !o)}>
                <Icon path={configOpen ? mdiChevronUp : mdiChevronDown} size={0.9} />
              </ActionIcon>
            </Group>
          </Group>

          <Collapse expanded={configOpen}>
            <Stack gap="md">
              <SimpleGrid cols={{ base: 1, md: 3 }} spacing="sm">
                <Select
                  label="总分计算模式"
                  description="新建比赛默认不计算总分，各列独立记录展示"
                  data={[
                    { value: 'Disabled', label: '不计算总分（默认，各列独立）' },
                    { value: 'Composite', label: '启用综合加权总分（按选列公式计算）' },
                    { value: 'CustomFormula', label: '启用类 Excel 自定义公式（跨项自由编排，不公开）' },
                    ...(config?.totalScoreMode === 'LegacySum'
                      ? [{ value: 'LegacySum', label: '历史初赛兼容模式（CTF + 调分 1:1）' }]
                      : []),
                  ]}
                  value={modeDraft}
                  onChange={(v) => v && setModeDraft(v as TotalScoreMode)}
                />
                <Select
                  label="未启用总分时的默认排序列"
                  description="缺省自动按内置 CTF（现场测评）排序"
                  data={[
                    { value: '', label: '默认（内置现场测评 / CTF）' },
                    ...activeComponents.map((c) => ({ value: c.id, label: c.name })),
                  ]}
                  value={primarySortDraft}
                  onChange={(v) => setPrimarySortDraft(v ?? '')}
                />
                <Select
                  label="折线图默认展示列"
                  description="缺省按内置现场测评（全自动狩猎）展示"
                  data={[
                    { value: '', label: '默认（内置现场测评 / 狩猎）' },
                    ...activeComponents.map((c) => ({ value: c.id, label: c.name })),
                  ]}
                  value={defaultTimelineDraft}
                  onChange={(v) => setDefaultTimelineDraft(v ?? '')}
                />
              </SimpleGrid>

              {modeDraft === 'CustomFormula' && (
                <Card withBorder p="md" radius="md">
                  <Stack gap="sm">
                    <Group justify="space-between" align="center">
                      <Group gap="xs">
                        <Icon path={mdiFunctionVariant} size={0.85} />
                        <Text fw={700} size="sm">
                          类 Excel 自定义总分公式工作台
                        </Text>
                        <Badge size="xs" color="teal" variant="light">
                          纯 decimal 精确运算 · 对选手隐藏
                        </Badge>
                      </Group>
                      <Group gap="xs">
                        <Button
                          size="xs"
                          variant="light"
                          color="blue"
                          leftSection={<Icon path={mdiPlayOutline} size={0.75} />}
                          loading={previewingFormula}
                          onClick={runFormulaPreview}
                        >
                          试算预览（不保存）
                        </Button>
                        <Button size="xs" onClick={saveGameScoreConfig} loading={savingConfig}>
                          保存并生效
                        </Button>
                      </Group>
                    </Group>

                    <SimpleGrid cols={{ base: 1, md: 3 }} spacing="sm" style={{ alignItems: "end" }}>
                      <Group gap="xs" align="end" style={{ gridColumn: 'span 2' }} wrap="nowrap">
                        <Select
                          label="系统内置动态预置模板（随当前评分项自动生成）"
                          placeholder="选择一个预置模板一键填充再微调..."
                          style={{ flex: 1 }}
                          data={(config?.builtinFormulaPresets ?? []).map((pr) => ({
                            value: pr.id,
                            label: `${pr.name} — ${pr.description}`,
                          }))}
                          value={selectedPresetId}
                          onChange={(v) => setSelectedPresetId(v ?? '')}
                        />
                        <Button
                          size="sm"
                          variant="light"
                          disabled={!selectedPresetId}
                          onClick={applySelectedPreset}
                        >
                          套用模板
                        </Button>
                      </Group>
                      <NumberInput
                        label="最终总分保留小数位（0~4）"
                        value={formulaDigitsDraft}
                        onChange={(v) => {
                          setFormulaDigitsDraft(v)
                          setFormulaPreview(null)
                        }}
                        min={0}
                        max={4}
                      />
                    </SimpleGrid>

                    <Stack gap={6}>
                      <Group gap={6} wrap="wrap" align="center">
                        <Text size="xs" fw={600} c="dimmed">
                          插入评分项变量：
                        </Text>
                        {activeComponents.map((c) => {
                          const okKey = VALID_FORMULA_KEY_RE.test(c.key)
                          return okKey ? (
                            <Group key={c.id} gap={4} wrap="nowrap">
                              <Tooltip label={`插入「${c.name}」原始分变量 ${c.key}`}>
                                <Button
                                  size="compact-xs"
                                  variant="light"
                                  color={c.showOnScoreboard ? 'cyan' : 'gray'}
                                  onClick={() => insertFormulaSnippet(c.key)}
                                >
                                  {c.name} ({c.key})
                                </Button>
                              </Tooltip>
                              <Tooltip label={`插入「${c.name}」全场最高分 MAX_RAW(${c.key})`}>
                                <Button
                                  size="compact-xs"
                                  variant="subtle"
                                  color="gray"
                                  onClick={() => insertFormulaSnippet(`MAX_RAW(${c.key})`)}
                                >
                                  MAX_RAW
                                </Button>
                              </Tooltip>
                              <Tooltip label={`插入「${c.name}」固定满分 FULL(${c.key})`}>
                                <Button
                                  size="compact-xs"
                                  variant="subtle"
                                  color="gray"
                                  onClick={() => insertFormulaSnippet(`FULL(${c.key})`)}
                                >
                                  FULL
                                </Button>
                              </Tooltip>
                            </Group>
                          ) : (
                            <Badge key={c.id} size="xs" color="yellow" variant="outline">
                              {c.name} ({c.key}: 旧 Key 不可直接引用)
                            </Badge>
                          )
                        })}
                      </Group>

                      <Group gap={6} wrap="wrap" align="center">
                        <Text size="xs" fw={600} c="dimmed">
                          插入常用函数：
                        </Text>
                        {QUICK_FUNCTIONS.map((fn) => (
                          <Tooltip key={fn.label} label={fn.tip}>
                            <Button
                              size="compact-xs"
                              variant="default"
                              ff="monospace"
                              onClick={() => insertFormulaSnippet(fn.snippet)}
                            >
                              {fn.label}
                            </Button>
                          </Tooltip>
                        ))}
                      </Group>
                    </Stack>

                    <Textarea
                      ref={formulaInputRef}
                      label="自定义总分公式表达式（直接写表达式，无需前导 '='）"
                      description="支持 + - * /、后缀百分比（20%）、比较（> >= < <= = != <>）、IF/AND/OR/NOT、DIV/MOD/ROUND/MIN/MAX/CLAMP/SUM/AVG/SOLVED()；除零自动归零，公式不对选手公开。"
                      placeholder="例如：ROUND(DIV(MAX(ctf, 0) * 20, MAX_RAW(ctf)), 2) + ROUND(DIV(MAX(item_1, 0) * 30, MAX_RAW(item_1)), 2)"
                      minRows={3}
                      autosize
                      styles={{ input: { fontFamily: 'var(--mantine-font-family-monospace)', fontSize: 13 } }}
                      value={formulaDraft}
                      onChange={(e) => {
                        setFormulaDraft(e.currentTarget.value)
                        setFormulaPreview(null)
                      }}
                    />

                    {formulaPreview && !formulaPreview.valid && (
                      <Alert color="red" title="公式校验未通过">
                        <Stack gap={4}>
                          {formulaPreview.errors.map((err, idx) => (
                            <Text key={idx} size="xs" ff="monospace">
                              • 第 {err.startPos + 1} 列：{err.message}
                            </Text>
                          ))}
                        </Stack>
                      </Alert>
                    )}

                    {formulaPreview && formulaPreview.valid && (
                      <Stack gap="xs">
                        <Alert color="teal" variant="light" py="xs">
                          <Group justify="space-between" wrap="wrap" gap="xs">
                            <Text size="xs">
                              <b>试算通过！</b> 共引用 {formulaPreview.referencedKeys.length} 个变量（
                              {formulaPreview.referencedKeys.join(', ') || '仅常量'}），已基于当前 {formulaPreview.rows.length} 支队伍试算（尚未保存）。
                            </Text>
                            <Group gap="xs" wrap="wrap">
                              {Object.values(formulaPreview.globalStats)
                                .filter((s) => formulaPreview.referencedKeys.includes(s.key))
                                .map((s) => (
                                  <Badge key={s.key} size="xs" variant="outline" color="teal">
                                    {s.key}: MAX={formatScoreNumber(s.maxRaw)} / FULL={formatScoreNumber(s.fullScore)}
                                  </Badge>
                                ))}
                            </Group>
                          </Group>
                        </Alert>

                        {formulaPreview.warnings.length > 0 && (
                          <Alert color="yellow" variant="light" py="xs">
                            {formulaPreview.warnings.map((w, i) => (
                              <Text key={i} size="xs">
                                • {w}
                              </Text>
                            ))}
                          </Alert>
                        )}

                        <ScrollArea.Autosize mah={240}>
                          <Table striped withTableBorder fz="xs">
                            <Table.Thead>
                              <Table.Tr>
                                <Table.Th>队伍</Table.Th>
                                <Table.Th>排名变化（现行 → 试算）</Table.Th>
                                <Table.Th>总分变化（现行 → 试算）</Table.Th>
                                {formulaPreview.referencedKeys.map((k) => (
                                  <Table.Th key={k}>
                                    {formulaPreview.globalStats[k]?.name ?? k} ({k})
                                  </Table.Th>
                                ))}
                              </Table.Tr>
                            </Table.Thead>
                            <Table.Tbody>
                              {formulaPreview.rows.slice(0, 30).map((row) => {
                                const deltaRank = row.currentRank > 0 && row.previewRank > 0 ? row.currentRank - row.previewRank : 0
                                const digits = typeof formulaDigitsDraft === 'number' ? formulaDigitsDraft : Number(formulaDigitsDraft || 2)
                                return (
                                  <Table.Tr key={row.teamId}>
                                    <Table.Td fw={600}>{row.teamName}</Table.Td>
                                    <Table.Td ff="monospace">
                                      #{row.currentRank || '-'} → #{row.previewRank || '-'}{' '}
                                      {deltaRank > 0 && (
                                        <Badge size="xs" color="teal" variant="light">
                                          ↑{deltaRank}
                                        </Badge>
                                      )}
                                      {deltaRank < 0 && (
                                        <Badge size="xs" color="orange" variant="light">
                                          ↓{Math.abs(deltaRank)}
                                        </Badge>
                                      )}
                                    </Table.Td>
                                    <Table.Td ff="monospace">
                                      {formatScoreNumber(row.currentTotal)} →{' '}
                                      <Text span fw={700} c="blue">
                                        {formatScoreNumber(row.previewTotal, digits)}
                                      </Text>
                                    </Table.Td>
                                    {formulaPreview.referencedKeys.map((k) => (
                                      <Table.Td key={k} ff="monospace">
                                        {formatScoreNumber(row.rawByKey[k] ?? 0)}
                                      </Table.Td>
                                    ))}
                                  </Table.Tr>
                                )
                              })}
                            </Table.Tbody>
                          </Table>
                        </ScrollArea.Autosize>
                      </Stack>
                    )}
                  </Stack>
                </Card>
              )}

              <Group justify="space-between" align="center">
                {modeDraft === 'Composite' ? (
                  <Alert color={includedComponents.length > 0 ? 'indigo' : 'yellow'} variant="light" py="xs" style={{ flex: 1 }}>
                    {includedComponents.length > 0 ? (
                      <Text size="xs">
                        <b>当前综合总分公式：</b>
                        {includedComponents
                          .map((c) => `${c.name}[${FormulaShortLabels[c.formulaMode]} × ${formatScoreNumber(c.weight)}]`)
                          .join(' + ')}{' '}
                        · 权重合计 <b>{formatScoreNumber(weightSum)}</b>（各分项先四舍五入后求和；排行榜分项列仍展示原始分）
                      </Text>
                    ) : (
                      <Text size="xs">
                        已选择“启用综合加权总分”，但尚未给任何评分项配置非 Excluded 计算公式；请点击下方评分项的编辑按钮设置公式与权重。
                      </Text>
                    )}
                  </Alert>
                ) : modeDraft === 'CustomFormula' ? (
                  <Text size="xs" c="dimmed">
                    当前为类 Excel 自定义公式模式：总分按上方公式精确计算（公式仅管理员与监控员可见），同分时按优先级比较原始分。
                  </Text>
                ) : (
                  <Text size="xs" c="dimmed">
                    当前处于独立记录模式：各评分项分别记录与展示原始分，不合成综合总分。
                  </Text>
                )}
                <Button size="sm" onClick={saveGameScoreConfig} loading={savingConfig}>
                  保存比赛计分模式
                </Button>
              </Group>

              <ScrollArea>
                <Table striped highlightOnHover withTableBorder miw={820} fz="sm">
                  <Table.Thead>
                    <Table.Tr>
                      <Table.Th>顺序</Table.Th>
                      <Table.Th>名称 / Key</Table.Th>
                      <Table.Th>类型</Table.Th>
                      <Table.Th>计算公式</Table.Th>
                      <Table.Th>权重</Table.Th>
                      <Table.Th>满分 / 最高分预览</Table.Th>
                      <Table.Th>同分优先级</Table.Th>
                      <Table.Th>属性</Table.Th>
                      <Table.Th>记录数</Table.Th>
                      <Table.Th>操作</Table.Th>
                    </Table.Tr>
                  </Table.Thead>
                  <Table.Tbody>
                    {(config?.components ?? []).map((comp, idx) => (
                      <Table.Tr key={comp.id} style={comp.isArchived ? { opacity: 0.55 } : undefined}>
                        <Table.Td>
                          <Group gap={2} wrap="nowrap">
                            <ActionIcon
                              size="xs"
                              variant="subtle"
                              disabled={idx === 0}
                              onClick={() => moveComponent(idx, -1)}
                            >
                              <Icon path={mdiArrowUp} size={0.65} />
                            </ActionIcon>
                            <ActionIcon
                              size="xs"
                              variant="subtle"
                              disabled={idx === (config?.components.length ?? 0) - 1}
                              onClick={() => moveComponent(idx, 1)}
                            >
                              <Icon path={mdiArrowDown} size={0.65} />
                            </ActionIcon>
                          </Group>
                        </Table.Td>
                        <Table.Td>
                          <Text fw={600} size="sm">
                            {comp.name}
                          </Text>
                          <Code fz="xs">{comp.key}</Code>
                        </Table.Td>
                        <Table.Td>
                          <Badge size="xs" color={comp.kind === 'CtfChallenges' ? 'cyan' : 'blue'} variant="light">
                            {comp.kind === 'CtfChallenges' ? '内置CTF' : '自定义项'}
                          </Badge>
                        </Table.Td>
                        <Table.Td>
                          <Badge
                            size="xs"
                            color={comp.formulaMode === 'Excluded' ? 'gray' : 'indigo'}
                            variant={comp.formulaMode === 'Excluded' ? 'outline' : 'light'}
                          >
                            {FormulaShortLabels[comp.formulaMode]}
                          </Badge>
                        </Table.Td>
                        <Table.Td ff="monospace">{formatScoreNumber(comp.weight)}</Table.Td>
                        <Table.Td ff="monospace" fz="xs">
                          {comp.formulaMode === 'FixedMaxNormalized'
                            ? `满分: ${
                                comp.maxScore !== null
                                  ? formatScoreNumber(comp.maxScore)
                                  : `自动(${formatScoreNumber(config?.staticEnabledChallengeScoreSum)})`
                              }`
                            : comp.currentMaxRawPreview !== null
                              ? `R_max: ${formatScoreNumber(comp.currentMaxRawPreview)}`
                              : '-'}
                        </Table.Td>
                        <Table.Td fz="xs">
                          {comp.tieBreakOrder ? `#${comp.tieBreakOrder} (${comp.tieBreakMetric === 'Raw' ? '原始' : '折算'})` : '-'}
                        </Table.Td>
                        <Table.Td>
                          <Group gap={4}>
                            {comp.isArchived && (
                              <Badge size="xs" color="red">
                                已归档
                              </Badge>
                            )}
                            {comp.showOnScoreboard ? (
                              <Badge size="xs" color="teal" variant="light">
                                公开列
                              </Badge>
                            ) : (
                              <Badge size="xs" color="gray" variant="light">
                                隐藏
                              </Badge>
                            )}
                            {comp.enableZeroDayPreset && (
                              <Badge size="xs" color="grape" variant="light">
                                0day模板
                              </Badge>
                            )}
                          </Group>
                        </Table.Td>
                        <Table.Td ff="monospace">{comp.adjustmentCount}</Table.Td>
                        <Table.Td>
                          <Group gap={4} wrap="nowrap">
                            {!comp.isArchived && (
                              <Tooltip label="编辑配置">
                                <ActionIcon size="sm" variant="light" color="blue" onClick={() => openEditComponent(comp)}>
                                  <Icon path={mdiPencilOutline} size={0.7} />
                                </ActionIcon>
                              </Tooltip>
                            )}
                            {comp.kind === 'ManualAdjustment' && (
                              <Tooltip
                                label={
                                  comp.isArchived
                                    ? '取消归档'
                                    : comp.adjustmentCount > 0
                                      ? '归档（已有记录保护）'
                                      : '删除'
                                }
                              >
                                <ActionIcon
                                  size="sm"
                                  variant="light"
                                  color={comp.isArchived ? 'teal' : comp.adjustmentCount > 0 ? 'orange' : 'red'}
                                  onClick={() => handleDeleteOrArchive(comp)}
                                >
                                  <Icon
                                    path={
                                      comp.isArchived
                                        ? mdiArchiveArrowUpOutline
                                        : comp.adjustmentCount > 0
                                          ? mdiArchiveArrowDownOutline
                                          : mdiDeleteOutline
                                    }
                                    size={0.7}
                                  />
                                </ActionIcon>
                              </Tooltip>
                            )}
                          </Group>
                        </Table.Td>
                      </Table.Tr>
                    ))}
                  </Table.Tbody>
                </Table>
              </ScrollArea>
            </Stack>
          </Collapse>
        </Card>

        {/* 卡片二：搜队直接录入分数 */}
        <Card withBorder p="lg">
          <Title order={4} mb="sm">
            直接录入队伍分数
          </Title>
          <Group mb="md">
            <TextInput
              placeholder={t('admin.score.search_placeholder', { defaultValue: '输入队名 / 成员名 / Team Token 搜索' })}
              value={query}
              onChange={(e) => setQuery(e.currentTarget.value)}
              onKeyDown={(e) => e.key === 'Enter' && handleSearch()}
              style={{ flex: 1 }}
            />
            <Button onClick={handleSearch} loading={searching}>
              {t('common.button.search', { defaultValue: '搜索' })}
            </Button>
          </Group>

          <Table striped highlightOnHover>
            <Table.Thead>
              <Table.Tr>
                <Table.Th>{t('admin.score.team', { defaultValue: '队伍' })}</Table.Th>
                <Table.Th>{t('admin.score.members', { defaultValue: '成员' })}</Table.Th>
                <Table.Th>{t('admin.score.nday_gate', { defaultValue: 'Nday 得分 / 0day 门槛' })}</Table.Th>
                <Table.Th>{t('admin.score.token', { defaultValue: 'Token' })}</Table.Th>
                <Table.Th>{t('admin.score.actions', { defaultValue: '操作' })}</Table.Th>
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {teams.length === 0 && (
                <Table.Tr>
                  <Table.Td colSpan={5} align="center" style={{ opacity: 0.6 }}>
                    {t('admin.score.no_results', { defaultValue: '请搜索队伍以录入分数' })}
                  </Table.Td>
                </Table.Tr>
              )}
              {teams.map((tm) => (
                <Table.Tr key={tm.teamId}>
                  <Table.Td fw={500}>{tm.teamName}</Table.Td>
                  <Table.Td>{tm.members.join(', ') || '-'}</Table.Td>
                  <Table.Td>
                    <Group gap="xs">
                      <Text size="sm">
                        {tm.ndayScore}
                        {tm.zeroDayNdayScoreRequirement > 0 ? ` / ${tm.zeroDayNdayScoreRequirement}` : ''}
                      </Text>
                      <Badge color={tm.canReceiveZeroDayBonus ? 'teal' : 'yellow'} variant="light">
                        {tm.canReceiveZeroDayBonus
                          ? t('admin.score.zeroday_gate_passed', { defaultValue: '已达门槛' })
                          : t('admin.score.zeroday_gate_unmet', { defaultValue: '未达门槛' })}
                      </Badge>
                    </Group>
                  </Table.Td>
                  <Table.Td>
                    <Code>{tm.teamToken}</Code>
                  </Table.Td>
                  <Table.Td>
                    <Group gap="xs">
                      <Button size="xs" variant="light" onClick={() => openEntryModal(tm)}>
                        录入分数
                      </Button>
                      {zeroDayComp && (
                        <Button
                          size="xs"
                          variant="light"
                          color="grape"
                          onClick={() => openEntryModal(tm, zeroDayComp.id)}
                        >
                          {zeroDayComp.name}
                        </Button>
                      )}
                    </Group>
                  </Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Card>
      </Stack>

      {/* 新增 / 编辑评分项弹窗 */}
      <Modal
        opened={compModalOpen}
        onClose={() => setCompModalOpen(false)}
        title={editingComp ? `编辑评分项：${editingComp.name}` : '新增自定义评分项'}
        size="lg"
        centered
      >
        <Stack gap="xs">
          <SimpleGrid cols={2} spacing="sm">
            <TextInput
              label="评分项显示名称"
              placeholder="例如：答辩路演、0day漏洞、附加分"
              value={compName}
              onChange={(e) => setCompName(e.currentTarget.value)}
              required
            />
            <TextInput
              label="公式变量名 Key（可选）"
              placeholder={editingComp ? '' : '如 roadshow、zeroday（留空自动生成 item_1）'}
              description={editingComp ? '变量名创建后不可修改，改中文名不影响公式' : '小写字母开头，仅含小写字母/数字/下划线'}
              value={compKey}
              onChange={(e) => setCompKey(e.currentTarget.value)}
              disabled={!!editingComp}
              styles={{ input: { fontFamily: 'var(--mantine-font-family-monospace)' } }}
            />
          </SimpleGrid>
          <Select
            label="计分公式（启用综合总分时生效）"
            data={FormulaOptions}
            value={compFormula}
            onChange={(v) => v && setCompFormula(v as ScoreFormulaMode)}
          />
          <SimpleGrid cols={2} spacing="sm">
            <NumberInput
              label="权重 / 占比系数"
              description="例如决赛权重填 50 / 30 / 20，或线性系数 1"
              value={compWeight}
              onChange={setCompWeight}
              min={0}
              max={10000}
              decimalScale={4}
              disabled={compFormula === 'Excluded'}
            />
            <NumberInput
              label="设定满分（仅固定满分归一化使用）"
              description={editingComp?.kind === 'CtfChallenges' ? '留空自动取启用题目静态满分之和' : '手动项选择固定满分归一化时必填'}
              value={compMaxScore}
              onChange={setCompMaxScore}
              min={0.0001}
              decimalScale={4}
              disabled={compFormula !== 'FixedMaxNormalized'}
            />
          </SimpleGrid>
          <SimpleGrid cols={3} spacing="sm">
            <NumberInput
              label="保留小数位数"
              value={compRoundingDigits}
              onChange={setCompRoundingDigits}
              min={0}
              max={4}
            />
            <NumberInput
              label="同分优先级（可选）"
              description="数字越小越优先（1, 2, 3...）"
              value={compTieBreakOrder}
              onChange={setCompTieBreakOrder}
              min={1}
            />
            <Select
              label="同分比较口径"
              description={modeDraft === 'CustomFormula' ? '自定义公式下固定比较原始分' : undefined}
              data={[
                { value: 'Weighted', label: '比较折算分' },
                { value: 'Raw', label: '比较原始分' },
              ]}
              value={modeDraft === 'CustomFormula' ? 'Raw' : compTieBreakMetric}
              disabled={modeDraft === 'CustomFormula'}
              onChange={(v) => v && setCompTieBreakMetric(v as TieBreakMetric)}
            />
          </SimpleGrid>
          <SimpleGrid cols={2} spacing="xs">
            <Switch
              label="在公开排行榜显示该列（展示原始分）"
              checked={compShowOnBoard}
              onChange={(e) => setCompShowOnBoard(e.currentTarget.checked)}
            />
            <Switch
              label="归一化时负分截断为 0"
              checked={compClampNeg}
              onChange={(e) => setCompClampNeg(e.currentTarget.checked)}
            />
            {editingComp?.kind !== 'CtfChallenges' && (
              <>
                <Switch
                  label="启用 0day 严重等级快捷模板"
                  checked={compZeroDayPreset}
                  onChange={(e) => setCompZeroDayPreset(e.currentTarget.checked)}
                />
                <Switch
                  label="录入时默认发送全员比赛公告"
                  checked={compPublishNotice}
                  onChange={(e) => setCompPublishNotice(e.currentTarget.checked)}
                />
              </>
            )}
          </SimpleGrid>
          <Group justify="flex-end" mt="sm">
            <Button variant="default" onClick={() => setCompModalOpen(false)}>
              取消
            </Button>
            <Button onClick={submitComponent} loading={savingComp}>
              保存
            </Button>
          </Group>
        </Stack>
      </Modal>

      {/* 统一按评分项录入分数弹窗 */}
      <Modal opened={entryOpen} onClose={() => setEntryOpen(false)} title="录入队伍分数" size="md">
        <Stack gap="sm">
          {selectedTeam && (
            <Card withBorder p="xs" bg="var(--mantine-color-default-hover)">
              <Group justify="space-between" mb={4}>
                <Text size="sm" fw={600}>
                  队伍：{selectedTeam.teamName}
                </Text>
                <Text size="xs" c="dimmed">
                  Nday 得分：{selectedTeam.ndayScore}
                </Text>
              </Group>
              {teamSummaries.length > 0 && (
                <Group gap="xs" wrap="wrap">
                  {teamSummaries.map((s) => (
                    <Badge key={s.componentId} size="sm" variant="light" color={s.componentId === entryComponentId ? 'blue' : 'gray'}>
                      {s.componentName}: {formatScoreNumber(s.totalDelta)} ({s.activeCount}条)
                    </Badge>
                  ))}
                </Group>
              )}
            </Card>
          )}

          <Select
            label="选择评分项"
            data={activeManualComponents.map((c) => ({ value: c.id, label: c.name }))}
            value={entryComponentId}
            onChange={onEntryComponentChange}
            required
          />

          {selectedEntryComp?.enableZeroDayPreset && selectedTeam && !selectedTeam.canReceiveZeroDayBonus && (
            <Alert color="yellow" variant="light">
              该队当前 Nday 得分 {selectedTeam.ndayScore}，未达到 0day 门槛 {selectedTeam.zeroDayNdayScoreRequirement}（仍允许管理员强制录入）。
            </Alert>
          )}

          {selectedEntryComp?.enableZeroDayPreset && (
            <SegmentedControl
              value={entryCategory}
              onChange={(v) => {
                const next = v as ScoreAdjustmentCategory
                setEntryCategory(next)
                if (next === 'ZeroDayBonus') {
                  setEntryDelta(Math.max(1, selectedTeam?.zeroDayBaseScore ?? 1) * SeverityMultipliers[entrySeverity])
                } else {
                  setEntryDelta(0)
                }
              }}
              data={[
                { value: 'ZeroDayBonus', label: '按 0day 等级算分' },
                { value: 'Manual', label: '直接输入精确分值（含小数/扣分）' },
              ]}
            />
          )}

          {selectedEntryComp?.enableZeroDayPreset && entryCategory === 'ZeroDayBonus' ? (
            <>
              <Select
                label="0day 严重等级"
                data={SeverityOptions}
                value={entrySeverity}
                onChange={(v) => {
                  if (!v) return
                  const sev = v as ZeroDaySeverity
                  setEntrySeverity(sev)
                  setEntryDelta(Math.max(1, selectedTeam?.zeroDayBaseScore ?? 1) * SeverityMultipliers[sev])
                }}
                required
              />
              <NumberInput
                label="系统计算分值"
                description={`基数 ${selectedTeam?.zeroDayBaseScore ?? 1} × ${SeverityMultipliers[entrySeverity]}`}
                value={entryDelta}
                readOnly
              />
            </>
          ) : (
            <NumberInput
              label="分值（支持正负精确小数，最多 4 位）"
              placeholder="例如：86.75 或 -10"
              value={entryDelta}
              onChange={setEntryDelta}
              decimalScale={4}
              step={0.5}
              required
            />
          )}

          <TextInput
            label={selectedEntryComp?.enableZeroDayPreset ? 'CVE / 报告编号（可选）' : '附加备注（可选）'}
            placeholder={selectedEntryComp?.enableZeroDayPreset ? '例如：CVE-2026-XXXX / OHSA-xxxx' : '例如：评委组均值 / 核验编号'}
            value={entryRelatedInfo}
            onChange={(e) => setEntryRelatedInfo(e.currentTarget.value)}
          />

          <Textarea
            label="录入理由"
            placeholder="请说明本次得分/调分依据（录入后支持在调分记录中直接编辑并保留完整历史）"
            value={entryReason}
            onChange={(e) => setEntryReason(e.currentTarget.value)}
            required
            autosize
            minRows={2}
          />

          <Checkbox
            label="同步发送全员比赛公告"
            checked={entryPublishNotice}
            onChange={(e) => setEntryPublishNotice(e.currentTarget.checked)}
          />

          <Divider />
          <Group justify="flex-end">
            <Button variant="default" onClick={() => setEntryOpen(false)}>
              取消
            </Button>
            <Button onClick={submitEntry} loading={savingEntry}>
              确认录入
            </Button>
          </Group>
        </Stack>
      </Modal>

      {/* 快速保存成绩快照弹窗 */}
      <Modal opened={snapModalOpen} onClose={() => setSnapModalOpen(false)} title="保存不可变成绩归档快照">
        <Stack gap="sm">
          <TextInput
            label="快照备注"
            placeholder="例如：现场测评结束 / 路演答辩结束 / 最终颁奖定稿"
            value={snapNote}
            onChange={(e) => setSnapNote(e.currentTarget.value)}
          />
          <Group justify="flex-end">
            <Button variant="default" onClick={() => setSnapModalOpen(false)}>
              取消
            </Button>
            <Button onClick={submitManualSnapshot} loading={savingSnap}>
              保存快照
            </Button>
          </Group>
        </Stack>
      </Modal>
    </WithGameEditTab>
  )
}

export default ScoreAdjustment
