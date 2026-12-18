import {
  ActionIcon,
  Alert,
  Badge,
  Button,
  Card,
  Checkbox,
  Code,
  Divider,
  Drawer,
  Group,
  Modal,
  NumberInput,
  Pagination,
  ScrollArea,
  SegmentedControl,
  Select,
  SimpleGrid,
  Stack,
  Switch,
  Table,
  Tabs,
  Text,
  Textarea,
  TextInput,
  Timeline,
  Tooltip,
} from '@mantine/core'
import { showNotification } from '@mantine/notifications'
import {
  mdiCameraOutline,
  mdiCancel,
  mdiDownload,
  mdiEyeOutline,
  mdiHistory,
  mdiPencilOutline,
  mdiRefresh,
  mdiRestore,
} from '@mdi/js'
import { Icon } from '@mdi/react'
import { FC, useCallback, useEffect, useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { showErrorMsg } from '@Utils/Shared'
import {
  createScoreSnapshot,
  formatScoreNumber,
  formatSignedScore,
  getAuditLogsExportUrl,
  getScoreAdjustmentHistory,
  getScoreSnapshotDetail,
  listScoreAdjustments,
  listScoreAuditLogs,
  listScoreSnapshots,
  restoreScoreAdjustment,
  ScoreAdjustmentAuditAction,
  ScoreAdjustmentAuditLogDto,
  ScoreAdjustmentCategory,
  ScoreAdjustmentDto,
  ScoreComponentBriefDto,
  ScoreSnapshotDetailDto,
  ScoreSnapshotSummaryDto,
  searchTeams,
  TeamSearchResult,
  updateScoreAdjustment,
  voidScoreAdjustment,
  ZeroDaySeverity,
} from '@Utils/AdminScoreApi'

const SeverityOptions = [
  { value: 'Critical', label: 'Critical（严重 ×100）' },
  { value: 'High', label: 'High（高危 ×60）' },
  { value: 'Medium', label: 'Medium（中危 ×30）' },
  { value: 'Low', label: 'Low（低危 ×10）' },
]

const ActionMeta: Record<ScoreAdjustmentAuditAction, { label: string; color: string }> = {
  Created: { label: '创建', color: 'teal' },
  Updated: { label: '编辑', color: 'blue' },
  Voided: { label: '作废', color: 'red' },
  Restored: { label: '恢复', color: 'grape' },
}

const TriggerLabels: Record<string, { label: string; color: string }> = {
  LiveLatest: { label: '最新实时核算', color: 'teal' },
  ConfigChanged: { label: '配置变更自动归档', color: 'orange' },
  ManualArchive: { label: '管理员手动归档', color: 'indigo' },
}

const FormulaLabels: Record<string, string> = {
  Excluded: '不计入总分',
  MaxNormalized: '全场最高分归一化',
  FixedMaxNormalized: '固定满分归一化',
  LinearWeight: '直接线性加权',
}

export interface ScoreAuditPanelProps {
  gameId: number
  readOnly?: boolean
}

export const ScoreAuditPanel: FC<ScoreAuditPanelProps> = ({ gameId, readOnly = false }) => {
  const { t } = useTranslation()
  const [activeTab, setActiveTab] = useState<string>('ledger')

  // Ledger state
  const [items, setItems] = useState<ScoreAdjustmentDto[]>([])
  const [components, setComponents] = useState<ScoreComponentBriefDto[]>([])
  const [total, setTotal] = useState(0)
  const [page, setPage] = useState(1)
  const pageSize = 20
  const [componentFilter, setComponentFilter] = useState<string>('')
  const [includeVoided, setIncludeVoided] = useState(true)
  const [teamQuery, setTeamQuery] = useState('')
  const [teamOptions, setTeamOptions] = useState<TeamSearchResult[]>([])
  const [teamIdFilter, setTeamIdFilter] = useState<string>('')
  const [loading, setLoading] = useState(false)

  // Global Audit Logs state
  const [auditLogs, setAuditLogs] = useState<ScoreAdjustmentAuditLogDto[]>([])
  const [auditTotal, setAuditTotal] = useState(0)
  const [auditPage, setAuditPage] = useState(1)
  const [auditActionFilter, setAuditActionFilter] = useState<string>('')
  const [auditLoading, setAuditLoading] = useState(false)

  // Snapshots state
  const [snapshots, setSnapshots] = useState<ScoreSnapshotSummaryDto[]>([])
  const [snapLoading, setSnapLoading] = useState(false)
  const [snapDetail, setSnapDetail] = useState<ScoreSnapshotDetailDto | null>(null)
  const [snapDetailOpen, setSnapDetailOpen] = useState(false)
  const [newSnapOpen, setNewSnapOpen] = useState(false)
  const [newSnapNote, setNewSnapNote] = useState('')
  const [savingSnap, setSavingSnap] = useState(false)

  // History drawer state
  const [historyOpen, setHistoryOpen] = useState(false)
  const [historyTitle, setHistoryTitle] = useState('')
  const [historyRows, setHistoryRows] = useState<ScoreAdjustmentAuditLogDto[]>([])
  const [historyLoading, setHistoryLoading] = useState(false)

  // Edit modal state (Admin only)
  const [editOpen, setEditOpen] = useState(false)
  const [editing, setEditing] = useState<ScoreAdjustmentDto | null>(null)
  const [editComponentId, setEditComponentId] = useState<string>('')
  const [editCategory, setEditCategory] = useState<ScoreAdjustmentCategory>('Manual')
  const [editSeverity, setEditSeverity] = useState<ZeroDaySeverity>('High')
  const [editDelta, setEditDelta] = useState<string | number>(0)
  const [editReason, setEditReason] = useState('')
  const [editRelatedInfo, setEditRelatedInfo] = useState('')
  const [editComment, setEditComment] = useState('')
  const [editPublishNotice, setEditPublishNotice] = useState(false)
  const [savingEdit, setSavingEdit] = useState(false)

  // Void / Restore modal state (Admin only)
  const [voidOpen, setVoidOpen] = useState(false)
  const [voidTarget, setVoidTarget] = useState<ScoreAdjustmentDto | null>(null)
  const [voidMode, setVoidMode] = useState<'void' | 'restore'>('void')
  const [voidComment, setVoidComment] = useState('')
  const [voidPublishNotice, setVoidPublishNotice] = useState(false)
  const [savingVoid, setSavingVoid] = useState(false)

  const activeComponents = useMemo(
    () => components.filter((c) => !c.isArchived),
    [components]
  )

  const selectedEditComp = useMemo(
    () => activeComponents.find((c) => c.id === editComponentId),
    [activeComponents, editComponentId]
  )

  const loadLedger = useCallback(async () => {
    setLoading(true)
    try {
      const res = await listScoreAdjustments(gameId, {
        page,
        pageSize,
        componentId: componentFilter || undefined,
        teamId: teamIdFilter ? Number(teamIdFilter) : undefined,
        includeVoided,
      })
      setItems(res.data)
      setTotal(res.total)
      setComponents(res.components ?? [])
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setLoading(false)
    }
  }, [gameId, page, pageSize, componentFilter, teamIdFilter, includeVoided, t])

  const loadAuditLogs = useCallback(async () => {
    setAuditLoading(true)
    try {
      const res = await listScoreAuditLogs(gameId, {
        page: auditPage,
        pageSize: 25,
        componentId: componentFilter || undefined,
        teamId: teamIdFilter ? Number(teamIdFilter) : undefined,
        action: auditActionFilter ? (auditActionFilter as ScoreAdjustmentAuditAction) : undefined,
      })
      setAuditLogs(res.data)
      setAuditTotal(res.total)
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setAuditLoading(false)
    }
  }, [gameId, auditPage, componentFilter, teamIdFilter, auditActionFilter, t])

  const loadSnapshots = useCallback(async () => {
    setSnapLoading(true)
    try {
      setSnapshots(await listScoreSnapshots(gameId))
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setSnapLoading(false)
    }
  }, [gameId, t])

  useEffect(() => {
    loadLedger()
  }, [loadLedger])

  useEffect(() => {
    if (activeTab === 'audit') loadAuditLogs()
    if (activeTab === 'snapshots') loadSnapshots()
  }, [activeTab, loadAuditLogs, loadSnapshots])

  const onSearchTeams = async () => {
    if (!teamQuery.trim()) {
      setTeamOptions([])
      setTeamIdFilter('')
      return
    }
    try {
      const found = await searchTeams(gameId, teamQuery.trim())
      setTeamOptions(found)
      if (found.length === 1) {
        setTeamIdFilter(String(found[0].teamId))
        setPage(1)
        setAuditPage(1)
      }
    } catch (e) {
      showErrorMsg(e, t)
    }
  }

  const openHistory = async (row: ScoreAdjustmentDto) => {
    setHistoryTitle(`${row.teamName} · ${row.componentName}（当前 v${row.revision}）`)
    setHistoryOpen(true)
    setHistoryLoading(true)
    try {
      setHistoryRows(await getScoreAdjustmentHistory(gameId, row.id))
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setHistoryLoading(false)
    }
  }

  const openEditModal = (row: ScoreAdjustmentDto) => {
    setEditing(row)
    setEditComponentId(row.componentId)
    setEditCategory(row.category)
    setEditSeverity(row.zeroDaySeverity ?? 'High')
    setEditDelta(row.delta)
    setEditReason(row.reason)
    setEditRelatedInfo(row.relatedInfo ?? '')
    setEditComment('')
    setEditPublishNotice(false)
    setEditOpen(true)
  }

  const submitEdit = async () => {
    if (!editing) return
    if (!editReason.trim() || !editComment.trim()) {
      showNotification({ color: 'red', message: '请填写理由和本次修改说明' })
      return
    }
    const numericDelta = typeof editDelta === 'number' ? editDelta : Number(editDelta)
    if (editCategory === 'Manual' && (Number.isNaN(numericDelta) || numericDelta === 0)) {
      showNotification({ color: 'red', message: '请输入非零的有效分值（支持最多 4 位小数）' })
      return
    }
    setSavingEdit(true)
    try {
      await updateScoreAdjustment(gameId, editing.id, {
        expectedRevision: editing.revision,
        componentId: editComponentId,
        delta: editCategory === 'Manual' ? numericDelta : editing.delta,
        reason: editReason.trim(),
        category: selectedEditComp?.enableZeroDayPreset ? editCategory : 'Manual',
        zeroDaySeverity:
          selectedEditComp?.enableZeroDayPreset && editCategory === 'ZeroDayBonus' ? editSeverity : null,
        relatedInfo: editRelatedInfo.trim() || null,
        editComment: editComment.trim(),
        publishCorrectionNotice: editPublishNotice,
      })
      showNotification({ color: 'teal', message: '调分记录已更新并写入审计历史' })
      setEditOpen(false)
      await loadLedger()
      if (activeTab === 'audit') await loadAuditLogs()
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setSavingEdit(false)
    }
  }

  const openVoidModal = (row: ScoreAdjustmentDto, mode: 'void' | 'restore') => {
    setVoidTarget(row)
    setVoidMode(mode)
    setVoidComment('')
    setVoidPublishNotice(false)
    setVoidOpen(true)
  }

  const submitVoid = async () => {
    if (!voidTarget) return
    if (!voidComment.trim()) {
      showNotification({ color: 'red', message: '请填写作废/恢复原因' })
      return
    }
    setSavingVoid(true)
    try {
      const payload = {
        expectedRevision: voidTarget.revision,
        editComment: voidComment.trim(),
        publishCorrectionNotice: voidPublishNotice,
      }
      if (voidMode === 'void') {
        await voidScoreAdjustment(gameId, voidTarget.id, payload)
        showNotification({ color: 'orange', message: '记录已软作废并写入审计历史' })
      } else {
        await restoreScoreAdjustment(gameId, voidTarget.id, payload)
        showNotification({ color: 'teal', message: '记录已恢复并写入审计历史' })
      }
      setVoidOpen(false)
      await loadLedger()
      if (activeTab === 'audit') await loadAuditLogs()
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setSavingVoid(false)
    }
  }

  const openSnapshotDetail = async (snap: ScoreSnapshotSummaryDto) => {
    try {
      setSnapDetail(await getScoreSnapshotDetail(gameId, snap.id))
      setSnapDetailOpen(true)
    } catch (e) {
      showErrorMsg(e, t)
    }
  }

  const submitNewSnapshot = async () => {
    setSavingSnap(true)
    try {
      await createScoreSnapshot(gameId, newSnapNote.trim() || undefined)
      showNotification({ color: 'teal', message: '成绩归档快照已保存' })
      setNewSnapOpen(false)
      setNewSnapNote('')
      await loadSnapshots()
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setSavingSnap(false)
    }
  }

  const exportUrl = getAuditLogsExportUrl(gameId, {
    componentId: componentFilter || undefined,
    teamId: teamIdFilter ? Number(teamIdFilter) : undefined,
    action: auditActionFilter ? (auditActionFilter as ScoreAdjustmentAuditAction) : undefined,
  })

  const componentFilterOptions = [
    { value: '', label: '全部评分项' },
    ...components.map((c) => ({
      value: c.id,
      label: c.isArchived ? `${c.name}（已归档）` : c.name,
    })),
  ]

  return (
    <Card withBorder p="lg">
      <Stack gap="md">
        <Group justify="space-between" wrap="wrap">
          <Group gap="xs" wrap="wrap">
            <Select
              placeholder="筛选评分项"
              data={componentFilterOptions}
              value={componentFilter}
              onChange={(v) => {
                setComponentFilter(v ?? '')
                setPage(1)
                setAuditPage(1)
              }}
              w={200}
            />
            <Group gap={4}>
              <TextInput
                placeholder="搜队伍名筛选..."
                value={teamQuery}
                onChange={(e) => setTeamQuery(e.currentTarget.value)}
                onKeyDown={(e) => e.key === 'Enter' && onSearchTeams()}
                w={170}
              />
              <Button size="sm" variant="light" onClick={onSearchTeams}>
                搜索
              </Button>
            </Group>
            {teamOptions.length > 0 && (
              <Select
                placeholder="选择队伍"
                clearable
                data={teamOptions.map((tm) => ({ value: String(tm.teamId), label: `${tm.teamName} (#${tm.teamId})` }))}
                value={teamIdFilter || null}
                onChange={(v) => {
                  setTeamIdFilter(v ?? '')
                  setPage(1)
                  setAuditPage(1)
                }}
                w={200}
              />
            )}
            {teamIdFilter && (
              <Button
                size="xs"
                variant="subtle"
                onClick={() => {
                  setTeamIdFilter('')
                  setTeamQuery('')
                  setTeamOptions([])
                }}
              >
                清除队伍筛选
              </Button>
            )}
          </Group>

          <Group gap="xs">
            <Button
              size="xs"
              variant="light"
              leftSection={<Icon path={mdiDownload} size={0.75} />}
              component="a"
              href={exportUrl}
              target="_blank"
            >
              导出审计 CSV
            </Button>
            <ActionIcon
              variant="light"
              onClick={() => {
                if (activeTab === 'ledger') loadLedger()
                else if (activeTab === 'audit') loadAuditLogs()
                else loadSnapshots()
              }}
            >
              <Icon path={mdiRefresh} size={0.85} />
            </ActionIcon>
          </Group>
        </Group>

        <Tabs value={activeTab} onChange={(v) => v && setActiveTab(v)}>
          <Tabs.List>
            <Tabs.Tab value="ledger">调分记录 ({total})</Tabs.Tab>
            <Tabs.Tab value="audit">全局编辑历史</Tabs.Tab>
            <Tabs.Tab value="snapshots">归一化成绩快照</Tabs.Tab>
          </Tabs.List>

          <Tabs.Panel value="ledger" pt="md">
            <Group justify="space-between" mb="sm">
              <Switch
                label="显示已作废记录"
                checked={includeVoided}
                onChange={(e) => {
                  setIncludeVoided(e.currentTarget.checked)
                  setPage(1)
                }}
              />
              {readOnly && (
                <Badge variant="light" color="gray">
                  监控员只读视图
                </Badge>
              )}
            </Group>

            <ScrollArea>
              <Table striped highlightOnHover miw={860}>
                <Table.Thead>
                  <Table.Tr>
                    <Table.Th>时间</Table.Th>
                    <Table.Th>队伍</Table.Th>
                    <Table.Th>评分项</Table.Th>
                    <Table.Th>分值</Table.Th>
                    <Table.Th>状态</Table.Th>
                    <Table.Th>理由 / 备注</Table.Th>
                    <Table.Th>操作人</Table.Th>
                    <Table.Th>操作</Table.Th>
                  </Table.Tr>
                </Table.Thead>
                <Table.Tbody>
                  {items.length === 0 && !loading && (
                    <Table.Tr>
                      <Table.Td colSpan={8} align="center" style={{ opacity: 0.6 }}>
                        暂无调分记录
                      </Table.Td>
                    </Table.Tr>
                  )}
                  {items.map((a) => (
                    <Table.Tr key={a.id} style={a.isVoided ? { opacity: 0.55 } : undefined}>
                      <Table.Td fz="xs">{new Date(a.createdAt).toLocaleString()}</Table.Td>
                      <Table.Td>
                        <Text size="sm" fw={500} td={a.isVoided ? 'line-through' : undefined}>
                          {a.teamName}
                        </Text>
                        <Code fz="xs">#{a.teamId}</Code>
                      </Table.Td>
                      <Table.Td>
                        <Badge variant="light" color={a.category === 'ZeroDayBonus' ? 'grape' : 'blue'}>
                          {a.componentName}
                        </Badge>
                      </Table.Td>
                      <Table.Td>
                        <Text
                          c={a.isVoided ? 'dimmed' : a.delta > 0 ? 'green' : 'red'}
                          fw={700}
                          ff="monospace"
                          td={a.isVoided ? 'line-through' : undefined}
                        >
                          {formatSignedScore(a.delta)}
                        </Text>
                      </Table.Td>
                      <Table.Td>
                        <Group gap={4}>
                          {a.isVoided ? (
                            <Badge size="xs" color="red" variant="filled">
                              已作废
                            </Badge>
                          ) : (
                            <Badge size="xs" color="teal" variant="light">
                              有效
                            </Badge>
                          )}
                          {a.revision > 1 && (
                            <Badge size="xs" color="blue" variant="outline">
                              已改 {a.revision - 1} 次
                            </Badge>
                          )}
                        </Group>
                      </Table.Td>
                      <Table.Td maw={260}>
                        <Text size="sm" lineClamp={2}>
                          {a.reason}
                        </Text>
                        {(a.zeroDaySeverity || a.relatedInfo) && (
                          <Text size="xs" c="dimmed">
                            {[a.zeroDaySeverity, a.relatedInfo].filter(Boolean).join(' / ')}
                          </Text>
                        )}
                      </Table.Td>
                      <Table.Td fz="xs">
                        <Text size="xs">{a.operatorName || '-'}</Text>
                        {a.updatedByName && (
                          <Text size="xs" c="dimmed">
                            改: {a.updatedByName}
                          </Text>
                        )}
                      </Table.Td>
                      <Table.Td>
                        <Group gap={4} wrap="nowrap">
                          {!readOnly && (
                            <>
                              <Tooltip label="直接编辑">
                                <ActionIcon
                                  size="sm"
                                  variant="light"
                                  color="blue"
                                  onClick={() => openEditModal(a)}
                                >
                                  <Icon path={mdiPencilOutline} size={0.7} />
                                </ActionIcon>
                              </Tooltip>
                              {!a.isVoided ? (
                                <Tooltip label="软作废">
                                  <ActionIcon
                                    size="sm"
                                    variant="light"
                                    color="red"
                                    onClick={() => openVoidModal(a, 'void')}
                                  >
                                    <Icon path={mdiCancel} size={0.7} />
                                  </ActionIcon>
                                </Tooltip>
                              ) : (
                                <Tooltip label="恢复记录">
                                  <ActionIcon
                                    size="sm"
                                    variant="light"
                                    color="teal"
                                    onClick={() => openVoidModal(a, 'restore')}
                                  >
                                    <Icon path={mdiRestore} size={0.7} />
                                  </ActionIcon>
                                </Tooltip>
                              )}
                            </>
                          )}
                          <Tooltip label="查看编辑历史">
                            <ActionIcon size="sm" variant="light" color="gray" onClick={() => openHistory(a)}>
                              <Icon path={mdiHistory} size={0.7} />
                            </ActionIcon>
                          </Tooltip>
                        </Group>
                      </Table.Td>
                    </Table.Tr>
                  ))}
                </Table.Tbody>
              </Table>
            </ScrollArea>

            <Group justify="center" mt="md">
              <Pagination total={Math.max(1, Math.ceil(total / pageSize))} value={page} onChange={setPage} />
            </Group>
          </Tabs.Panel>

          <Tabs.Panel value="audit" pt="md">
            <Group mb="sm">
              <Select
                placeholder="操作类型"
                data={[
                  { value: '', label: '全部操作' },
                  { value: 'Created', label: '创建' },
                  { value: 'Updated', label: '编辑' },
                  { value: 'Voided', label: '作废' },
                  { value: 'Restored', label: '恢复' },
                ]}
                value={auditActionFilter}
                onChange={(v) => {
                  setAuditActionFilter(v ?? '')
                  setAuditPage(1)
                }}
                w={160}
              />
            </Group>

            <ScrollArea>
              <Table striped highlightOnHover miw={900}>
                <Table.Thead>
                  <Table.Tr>
                    <Table.Th>时间</Table.Th>
                    <Table.Th>版本 / 操作</Table.Th>
                    <Table.Th>队伍</Table.Th>
                    <Table.Th>评分项变更</Table.Th>
                    <Table.Th>分值变更</Table.Th>
                    <Table.Th>修改说明 / 理由</Table.Th>
                    <Table.Th>操作人</Table.Th>
                  </Table.Tr>
                </Table.Thead>
                <Table.Tbody>
                  {auditLogs.length === 0 && !auditLoading && (
                    <Table.Tr>
                      <Table.Td colSpan={7} align="center" style={{ opacity: 0.6 }}>
                        暂无审计日志
                      </Table.Td>
                    </Table.Tr>
                  )}
                  {auditLogs.map((log) => {
                    const meta = ActionMeta[log.action] ?? { label: log.action, color: 'gray' }
                    return (
                      <Table.Tr key={log.id}>
                        <Table.Td fz="xs">{new Date(log.createdAt).toLocaleString()}</Table.Td>
                        <Table.Td>
                          <Group gap={4}>
                            <Badge size="xs" color={meta.color}>
                              v{log.revision} · {meta.label}
                            </Badge>
                          </Group>
                        </Table.Td>
                        <Table.Td fz="sm">{log.teamName}</Table.Td>
                        <Table.Td fz="xs">
                          {log.oldComponentName && log.oldComponentName !== log.newComponentName
                            ? `${log.oldComponentName} → ${log.newComponentName ?? '-'}`
                            : log.newComponentName ?? log.oldComponentName ?? '-'}
                        </Table.Td>
                        <Table.Td ff="monospace" fz="xs">
                          {log.oldDelta !== null && log.oldDelta !== log.newDelta
                            ? `${formatScoreNumber(log.oldDelta)} → ${formatScoreNumber(log.newDelta)}`
                            : formatScoreNumber(log.newDelta ?? log.oldDelta)}
                        </Table.Td>
                        <Table.Td maw={280}>
                          <Text size="xs" fw={600}>
                            {log.editComment}
                          </Text>
                          {log.newReason && (
                            <Text size="xs" c="dimmed" lineClamp={1}>
                              理由: {log.newReason}
                            </Text>
                          )}
                        </Table.Td>
                        <Table.Td fz="xs">{log.operatorName}</Table.Td>
                      </Table.Tr>
                    )
                  })}
                </Table.Tbody>
              </Table>
            </ScrollArea>

            <Group justify="center" mt="md">
              <Pagination total={Math.max(1, Math.ceil(auditTotal / 25))} value={auditPage} onChange={setAuditPage} />
            </Group>
          </Tabs.Panel>

          <Tabs.Panel value="snapshots" pt="md">
            <Group justify="space-between" mb="sm">
              <Text size="sm" c="dimmed">
                留存归一化计算中间产物（各环节分母 R_max / 满分、原始分、折算分与最终排名），便于赛后复核。
              </Text>
              {!readOnly && (
                <Button
                  size="xs"
                  leftSection={<Icon path={mdiCameraOutline} size={0.75} />}
                  onClick={() => setNewSnapOpen(true)}
                >
                  保存归档快照
                </Button>
              )}
            </Group>

            <Table striped highlightOnHover>
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>生成时间</Table.Th>
                  <Table.Th>类型</Table.Th>
                  <Table.Th>总分模式</Table.Th>
                  <Table.Th>备注</Table.Th>
                  <Table.Th>操作人</Table.Th>
                  <Table.Th>操作</Table.Th>
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {snapshots.length === 0 && !snapLoading && (
                  <Table.Tr>
                    <Table.Td colSpan={6} align="center" style={{ opacity: 0.6 }}>
                      暂无快照（在 Composite 模式下刷新榜单将自动生成最新实时核算快照，或由管理员手动归档）
                    </Table.Td>
                  </Table.Tr>
                )}
                {snapshots.map((s) => {
                  const tm = TriggerLabels[s.triggerType] ?? { label: s.triggerType, color: 'gray' }
                  return (
                    <Table.Tr key={s.id}>
                      <Table.Td fz="xs">{new Date(s.createdAt).toLocaleString()}</Table.Td>
                      <Table.Td>
                        <Badge size="sm" color={tm.color} variant={s.isArchive ? 'light' : 'filled'}>
                          {tm.label}
                        </Badge>
                      </Table.Td>
                      <Table.Td>
                        <Code>{s.totalScoreMode}</Code>
                      </Table.Td>
                      <Table.Td fz="sm">{s.note || '-'}</Table.Td>
                      <Table.Td fz="xs">{s.operatorName || '系统'}</Table.Td>
                      <Table.Td>
                        <Button
                          size="xs"
                          variant="light"
                          leftSection={<Icon path={mdiEyeOutline} size={0.7} />}
                          onClick={() => openSnapshotDetail(s)}
                        >
                          查看明细
                        </Button>
                      </Table.Td>
                    </Table.Tr>
                  )
                })}
              </Table.Tbody>
            </Table>
          </Tabs.Panel>
        </Tabs>
      </Stack>

      {/* 编辑历史抽屉 */}
      <Drawer opened={historyOpen} onClose={() => setHistoryOpen(false)} title={historyTitle} position="right" size="lg">
        {historyLoading ? (
          <Text size="sm" c="dimmed">
            加载中...
          </Text>
        ) : (
          <Timeline active={historyRows.length} bulletSize={22} lineWidth={2}>
            {historyRows.map((log) => {
              const meta = ActionMeta[log.action] ?? { label: log.action, color: 'gray' }
              return (
                <Timeline.Item
                  key={log.id}
                  color={meta.color}
                  title={
                    <Group gap="xs">
                      <Badge size="xs" color={meta.color}>
                        v{log.revision} · {meta.label}
                      </Badge>
                      <Text size="xs" c="dimmed">
                        {log.operatorName} · {new Date(log.createdAt).toLocaleString()}
                      </Text>
                    </Group>
                  }
                >
                  <Stack gap={4} mt={4}>
                    <Text size="sm" fw={500}>
                      说明：{log.editComment}
                    </Text>
                    {log.oldDelta !== log.newDelta && (
                      <Text size="xs" ff="monospace">
                        分值：{log.oldDelta === null ? '(新建)' : formatScoreNumber(log.oldDelta)} →{' '}
                        <b>{formatScoreNumber(log.newDelta)}</b>
                      </Text>
                    )}
                    {log.oldComponentName !== log.newComponentName && (
                      <Text size="xs">
                        评分项：{log.oldComponentName ?? '(无)'} → <b>{log.newComponentName ?? '-'}</b>
                      </Text>
                    )}
                    {log.oldReason !== log.newReason && (
                      <Text size="xs">
                        理由：{log.oldReason ?? '(无)'} → {log.newReason ?? '-'}
                      </Text>
                    )}
                    {log.oldZeroDaySeverity !== log.newZeroDaySeverity && (
                      <Text size="xs">
                        0day 级别：{log.oldZeroDaySeverity ?? '无'} → {log.newZeroDaySeverity ?? '无'}
                      </Text>
                    )}
                    {log.oldRelatedInfo !== log.newRelatedInfo && (
                      <Text size="xs">
                        备注：{log.oldRelatedInfo ?? '无'} → {log.newRelatedInfo ?? '无'}
                      </Text>
                    )}
                    {log.oldIsVoided !== log.newIsVoided && (
                      <Text size="xs" c={log.newIsVoided ? 'red' : 'teal'}>
                        状态：{log.oldIsVoided ? '已作废' : '有效'} → {log.newIsVoided ? '已作废' : '有效'}
                      </Text>
                    )}
                  </Stack>
                </Timeline.Item>
              )
            })}
          </Timeline>
        )}
      </Drawer>

      {/* 编辑调分弹窗（Admin） */}
      <Modal opened={editOpen} onClose={() => setEditOpen(false)} title="编辑调分记录" size="md">
        <Stack gap="sm">
          {editing && (
            <Alert color="blue" variant="light">
              队伍：<b>{editing.teamName}</b> · 当前版本 <b>v{editing.revision}</b>（并发修改将被乐观锁拦截）
            </Alert>
          )}
          <Select
            label="所属评分项"
            data={activeComponents.map((c) => ({ value: c.id, label: c.name }))}
            value={editComponentId}
            onChange={(v) => {
              if (!v) return
              setEditComponentId(v)
              const next = activeComponents.find((c) => c.id === v)
              if (!next?.enableZeroDayPreset) setEditCategory('Manual')
            }}
            required
          />
          {selectedEditComp?.enableZeroDayPreset && (
            <SegmentedControl
              value={editCategory}
              onChange={(v) => setEditCategory(v as ScoreAdjustmentCategory)}
              data={[
                { value: 'ZeroDayBonus', label: '按 0day 等级算分' },
                { value: 'Manual', label: '直接输入精确分值' },
              ]}
            />
          )}
          {selectedEditComp?.enableZeroDayPreset && editCategory === 'ZeroDayBonus' ? (
            <Select
              label="0day 严重等级"
              description="仅当切换等级时才会按当前比赛基数重算分值；仅改理由/备注时保留原分值"
              data={SeverityOptions}
              value={editSeverity}
              onChange={(v) => v && setEditSeverity(v as ZeroDaySeverity)}
              required
            />
          ) : (
            <NumberInput
              label="分值（支持正负精确小数，最多 4 位）"
              value={editDelta}
              onChange={setEditDelta}
              decimalScale={4}
              step={0.5}
              required
            />
          )}
          <TextInput
            label="附加备注 / CVE 编号"
            value={editRelatedInfo}
            onChange={(e) => setEditRelatedInfo(e.currentTarget.value)}
          />
          <Textarea
            label="调分理由"
            value={editReason}
            onChange={(e) => setEditReason(e.currentTarget.value)}
            required
            autosize
            minRows={2}
          />
          <Divider />
          <Textarea
            label="本次修改说明（必填，记入不可篡改审计日志）"
            placeholder="例如：修正评委答辩均分录入错误 85.0 → 86.75"
            value={editComment}
            onChange={(e) => setEditComment(e.currentTarget.value)}
            required
            autosize
            minRows={2}
          />
          <Checkbox
            label="补发一条全员更正公告（原公告保留不动）"
            checked={editPublishNotice}
            onChange={(e) => setEditPublishNotice(e.currentTarget.checked)}
          />
          <Group justify="flex-end" mt="xs">
            <Button variant="default" onClick={() => setEditOpen(false)}>
              取消
            </Button>
            <Button onClick={submitEdit} loading={savingEdit}>
              保存修改
            </Button>
          </Group>
        </Stack>
      </Modal>

      {/* 作废 / 恢复确认弹窗（Admin） */}
      <Modal
        opened={voidOpen}
        onClose={() => setVoidOpen(false)}
        title={voidMode === 'void' ? '软作废调分记录' : '恢复已作废记录'}
      >
        <Stack gap="sm">
          {voidTarget && (
            <Text size="sm">
              队伍：<b>{voidTarget.teamName}</b> · 评分项：<b>{voidTarget.componentName}</b> · 分值：
              <b>{formatSignedScore(voidTarget.delta)}</b>
            </Text>
          )}
          <Textarea
            label={voidMode === 'void' ? '作废原因（必填）' : '恢复原因（必填）'}
            value={voidComment}
            onChange={(e) => setVoidComment(e.currentTarget.value)}
            required
            autosize
            minRows={2}
          />
          <Checkbox
            label={voidMode === 'void' ? '同时补发一条撤销公告' : '同时补发一条恢复公告'}
            checked={voidPublishNotice}
            onChange={(e) => setVoidPublishNotice(e.currentTarget.checked)}
          />
          <Group justify="flex-end">
            <Button variant="default" onClick={() => setVoidOpen(false)}>
              取消
            </Button>
            <Button color={voidMode === 'void' ? 'red' : 'teal'} onClick={submitVoid} loading={savingVoid}>
              {voidMode === 'void' ? '确认作废' : '确认恢复'}
            </Button>
          </Group>
        </Stack>
      </Modal>

      {/* 手动保存快照弹窗 */}
      <Modal opened={newSnapOpen} onClose={() => setNewSnapOpen(false)} title="保存不可变成绩归档快照">
        <Stack gap="sm">
          <TextInput
            label="快照备注"
            placeholder="例如：现场测评结束快照 / 决赛最终颁奖定稿"
            value={newSnapNote}
            onChange={(e) => setNewSnapNote(e.currentTarget.value)}
          />
          <Group justify="flex-end">
            <Button variant="default" onClick={() => setNewSnapOpen(false)}>
              取消
            </Button>
            <Button onClick={submitNewSnapshot} loading={savingSnap}>
              保存快照
            </Button>
          </Group>
        </Stack>
      </Modal>

      {/* 快照中间产物详情弹窗 */}
      <Modal
        opened={snapDetailOpen}
        onClose={() => setSnapDetailOpen(false)}
        title={snapDetail ? `成绩核算快照明细 · ${snapDetail.note || snapDetail.triggerType}` : '快照明细'}
        size="xl"
      >
        {snapDetail && (
          <Stack gap="md">
            <Group gap="sm">
              <Badge>{snapDetail.totalScoreMode}</Badge>
              <Text size="xs" c="dimmed">
                时间：{new Date(snapDetail.createdAt).toLocaleString()}
              </Text>
              {snapDetail.operatorName && (
                <Text size="xs" c="dimmed">
                  操作人：{snapDetail.operatorName}
                </Text>
              )}
            </Group>

            {snapDetail.totalScoreMode === 'CustomFormula' && snapDetail.formulaExpression && (
              <Stack gap={4}>
                <Text fw={600} size="sm">
                  生效自定义总分公式（仅管理员与监控员可见）
                </Text>
                <Code block fz="xs">
                  {snapDetail.formulaExpression}
                </Code>
              </Stack>
            )}

            <Text fw={600} size="sm">
              一、计分项参数与归一化 / 统计基准
            </Text>
            {snapDetail.totalScoreMode === 'CustomFormula' ? (
              <Table withTableBorder fz="xs">
                <Table.Thead>
                  <Table.Tr>
                    <Table.Th>评分项</Table.Th>
                    <Table.Th>Key</Table.Th>
                    <Table.Th>公开展示</Table.Th>
                    <Table.Th>公式引用</Table.Th>
                    <Table.Th>MAX_RAW</Table.Th>
                    <Table.Th>MIN_RAW</Table.Th>
                    <Table.Th>AVG_RAW</Table.Th>
                    <Table.Th>FULL</Table.Th>
                  </Table.Tr>
                </Table.Thead>
                <Table.Tbody>
                  {snapDetail.componentsMeta.map((c) => (
                    <Table.Tr key={c.id}>
                      <Table.Td>{c.name}</Table.Td>
                      <Table.Td ff="monospace">{c.key}</Table.Td>
                      <Table.Td>{c.showOnScoreboard ? '是' : '隐藏'}</Table.Td>
                      <Table.Td>{c.referencedByFormula ? '是' : '否'}</Table.Td>
                      <Table.Td ff="monospace">{formatScoreNumber(c.effectiveDenominator ?? 0)}</Table.Td>
                      <Table.Td ff="monospace">{formatScoreNumber(c.minRaw ?? 0)}</Table.Td>
                      <Table.Td ff="monospace">{formatScoreNumber(c.avgRaw ?? 0)}</Table.Td>
                      <Table.Td ff="monospace">{formatScoreNumber(c.fixedFullScore ?? 0)}</Table.Td>
                    </Table.Tr>
                  ))}
                </Table.Tbody>
              </Table>
            ) : (
              <Table withTableBorder fz="xs">
                <Table.Thead>
                  <Table.Tr>
                    <Table.Th>评分项</Table.Th>
                    <Table.Th>公式</Table.Th>
                    <Table.Th>权重</Table.Th>
                    <Table.Th>有效分母 (R_max / 满分)</Table.Th>
                    <Table.Th>计入总分</Table.Th>
                  </Table.Tr>
                </Table.Thead>
                <Table.Tbody>
                  {snapDetail.componentsMeta.map((c) => (
                    <Table.Tr key={c.id}>
                      <Table.Td>{c.name}</Table.Td>
                      <Table.Td>{FormulaLabels[c.formulaMode] ?? c.formulaMode}</Table.Td>
                      <Table.Td ff="monospace">{formatScoreNumber(c.weight)}</Table.Td>
                      <Table.Td ff="monospace">{formatScoreNumber(c.effectiveDenominator)}</Table.Td>
                      <Table.Td>{c.includedInTotal ? '是' : '否'}</Table.Td>
                    </Table.Tr>
                  ))}
                </Table.Tbody>
              </Table>
            )}

            <Text fw={600} size="sm">
              二、全队原始分与总分计算明细
            </Text>
            <ScrollArea h={360}>
              <Table striped withTableBorder fz="xs">
                <Table.Thead>
                  <Table.Tr>
                    <Table.Th>排名</Table.Th>
                    <Table.Th>队伍</Table.Th>
                    {snapDetail.totalScoreMode !== 'Disabled' && <Table.Th>总分</Table.Th>}
                    {snapDetail.componentsMeta.map((c) => (
                      <Table.Th key={c.id}>
                        {c.name}
                        {snapDetail.totalScoreMode === 'CustomFormula'
                          ? c.showOnScoreboard
                            ? ' (原始分)'
                            : ' (内部原始分)'
                          : c.includedInTotal
                            ? ' (原 / 折)'
                            : ' (原始分)'}
                      </Table.Th>
                    ))}
                  </Table.Tr>
                </Table.Thead>
                <Table.Tbody>
                  {snapDetail.teamBreakdown.map((row) => (
                    <Table.Tr key={row.teamId}>
                      <Table.Td ff="monospace">{row.rank || '-'}</Table.Td>
                      <Table.Td>{row.teamName}</Table.Td>
                      {snapDetail.totalScoreMode !== 'Disabled' && (
                        <Table.Td ff="monospace" fw={700}>
                          {snapDetail.totalScoreMode === 'CustomFormula'
                            ? formatScoreNumber(row.totalScore ?? row.score)
                            : formatScoreNumber(row.totalScore ?? row.score, 2)}
                        </Table.Td>
                      )}
                      {snapDetail.componentsMeta.map((c) => {
                        const d = row.components[c.id]
                        return (
                          <Table.Td key={c.id} ff="monospace">
                            {d
                              ? snapDetail.totalScoreMode !== 'CustomFormula' && c.includedInTotal
                                ? `${formatScoreNumber(d.rawScore)} / ${formatScoreNumber(d.weightedScore, c.roundingDigits)}`
                                : formatScoreNumber(d.rawScore)
                              : '0'}
                          </Table.Td>
                        )
                      })}
                    </Table.Tr>
                  ))}
                </Table.Tbody>
              </Table>
            </ScrollArea>
          </Stack>
        )}
      </Modal>
    </Card>
  )
}
