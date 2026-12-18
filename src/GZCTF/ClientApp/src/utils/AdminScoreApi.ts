import {
  ScoreComponentKind,
  ScoreFormulaMode,
  TieBreakMetric,
  TotalScoreMode,
} from '@Api'

const BASE = `${import.meta.env.BASE_URL.replace(/\/$/, '')}/api/admin`

export type ZeroDaySeverity = 'Critical' | 'High' | 'Medium' | 'Low'
export type ScoreAdjustmentCategory = 'Manual' | 'ZeroDayBonus'
export type ScoreAdjustmentAuditAction = 'Created' | 'Updated' | 'Voided' | 'Restored'
export type ScoreSnapshotTrigger = 'LiveLatest' | 'ConfigChanged' | 'ManualArchive'

export interface ScoreComponentBriefDto {
  id: string
  key: string
  name: string
  kind: ScoreComponentKind
  enableZeroDayPreset: boolean
  publishNotice: boolean
  isArchived: boolean
  sortOrder: number
}

export interface ScoreComponentDto {
  id: string
  gameId: number
  key: string
  name: string
  kind: ScoreComponentKind
  formulaMode: ScoreFormulaMode
  weight: number
  maxScore: number | null
  roundingDigits: number
  clampNegativeToZero: boolean
  enableZeroDayPreset: boolean
  showOnScoreboard: boolean
  publishNotice: boolean
  sortOrder: number
  tieBreakOrder: number | null
  tieBreakMetric: TieBreakMetric
  isArchived: boolean
  adjustmentCount: number
  currentMaxRawPreview: number | null
  createdAt: string | number
  updatedAt: string | number
}

export interface BuiltinFormulaPresetDto {
  id: string
  name: string
  description: string
  formula: string
  roundingDigits: number
}

export interface FormulaErrorDto {
  message: string
  startPos: number
  length: number
}

export interface FormulaGlobalStatDto {
  key: string
  name: string
  maxRaw: number
  minRaw: number
  avgRaw: number
  fullScore: number
}

export interface FormulaPreviewTeamRowDto {
  teamId: number
  teamName: string
  currentRank: number
  previewRank: number
  currentTotal: number | null
  previewTotal: number
  rawByKey: Record<string, number>
}

export interface FormulaPreviewResponseDto {
  valid: boolean
  errors: FormulaErrorDto[]
  warnings: string[]
  referencedKeys: string[]
  globalStats: Record<string, FormulaGlobalStatDto>
  rows: FormulaPreviewTeamRowDto[]
}

export interface FormulaPreviewRequestModel {
  formula: string
  roundingDigits: number
}

export interface GameScoreConfigDto {
  gameId: number
  totalScoreMode: TotalScoreMode
  primarySortComponentId: string | null
  defaultTimelineComponentId: string | null
  customTotalFormula: string | null
  customFormulaRoundingDigits: number
  staticEnabledChallengeScoreSum: number
  components: ScoreComponentDto[]
  builtinFormulaPresets: BuiltinFormulaPresetDto[]
}

export interface GameScoreConfigUpdateModel {
  totalScoreMode: TotalScoreMode
  primarySortComponentId: string | null
  defaultTimelineComponentId: string | null
  customTotalFormula?: string | null
  customFormulaRoundingDigits?: number
}

export interface ScoreComponentUpsertModel {
  key?: string | null
  name: string
  formulaMode: ScoreFormulaMode
  weight: number
  maxScore?: number | null
  roundingDigits: number
  clampNegativeToZero: boolean
  enableZeroDayPreset: boolean
  showOnScoreboard: boolean
  publishNotice: boolean
  sortOrder?: number | null
  tieBreakOrder?: number | null
  tieBreakMetric: TieBreakMetric
}

export interface ScoreComponentReorderItem {
  id: string
  sortOrder: number
  tieBreakOrder?: number | null
  tieBreakMetric?: TieBreakMetric | null
}

export interface ScoreAdjustmentDto {
  id: string
  gameId: number
  teamId: number
  teamName: string
  componentId: string
  componentName: string
  delta: number
  reason: string
  category: ScoreAdjustmentCategory
  zeroDaySeverity: ZeroDaySeverity | null
  relatedInfo: string | null
  isVoided: boolean
  revision: number
  operatorId: string
  operatorName: string
  createdAt: string | number
  updatedById: string | null
  updatedByName: string | null
  updatedAt: string | number | null
}

export interface ScoreAdjustmentListResponse {
  data: ScoreAdjustmentDto[]
  length: number
  total: number
  components: ScoreComponentBriefDto[]
}

export interface ScoreAdjustmentAuditLogDto {
  id: string
  adjustmentId: string
  gameId: number
  teamId: number
  teamName: string
  revision: number
  action: ScoreAdjustmentAuditAction
  oldComponentId: string | null
  oldComponentName: string | null
  newComponentId: string | null
  newComponentName: string | null
  oldDelta: number | null
  newDelta: number | null
  oldReason: string | null
  newReason: string | null
  oldZeroDaySeverity: ZeroDaySeverity | null
  newZeroDaySeverity: ZeroDaySeverity | null
  oldRelatedInfo: string | null
  newRelatedInfo: string | null
  oldIsVoided: boolean
  newIsVoided: boolean
  editComment: string
  operatorId: string
  operatorName: string
  createdAt: string | number
}

export interface AuditLogListResponse {
  data: ScoreAdjustmentAuditLogDto[]
  length: number
  total: number
}

export interface ZeroDayBonusStats {
  totalScore: number
  critical: number
  high: number
  medium: number
  low: number
  manualCount: number
}

export interface TeamSearchResult {
  teamId: number
  teamName: string
  teamToken: string
  members: string[]
  ndayScore: number
  zeroDayNdayScoreRequirement: number
  zeroDayBaseScore: number
  canReceiveZeroDayBonus: boolean
}

export interface TeamComponentScoreSummary {
  componentId: string
  componentName: string
  enableZeroDayPreset: boolean
  totalDelta: number
  activeCount: number
  voidedCount: number
}

export interface ScoreAdjustmentCreateModel {
  componentId: string
  teamId: number
  delta: number
  reason: string
  category: ScoreAdjustmentCategory
  zeroDaySeverity?: ZeroDaySeverity | null
  relatedInfo?: string | null
  publishNotice?: boolean | null
}

export interface ScoreAdjustmentUpdateModel {
  expectedRevision: number
  componentId: string
  delta: number
  reason: string
  category: ScoreAdjustmentCategory
  zeroDaySeverity?: ZeroDaySeverity | null
  relatedInfo?: string | null
  editComment: string
  publishCorrectionNotice: boolean
}

export interface ScoreAdjustmentVoidModel {
  expectedRevision: number
  editComment: string
  publishCorrectionNotice: boolean
}

export interface SnapshotComponentMeta {
  id: string
  key: string
  name: string
  kind: ScoreComponentKind
  formulaMode: ScoreFormulaMode
  weight: number
  maxScore: number | null
  effectiveDenominator: number | null
  minRaw?: number | null
  avgRaw?: number | null
  fixedFullScore?: number | null
  roundingDigits: number
  showOnScoreboard: boolean
  includedInTotal: boolean
  referencedByFormula?: boolean
}

export interface SnapshotTeamComponentBreakdown {
  rawScore: number
  denominator: number | null
  weightedScore: number
  includedInTotal: boolean
}

export interface SnapshotTeamRow {
  teamId: number
  teamName: string
  divisionId: number | null
  rank: number
  divisionRank: number | null
  score: number
  totalScore: number | null
  zeroDayScore: number
  solvedCount: number
  lastSubmissionTime: string | number
  components: Record<string, SnapshotTeamComponentBreakdown>
}

export interface ScoreSnapshotSummaryDto {
  id: string
  gameId: number
  triggerType: ScoreSnapshotTrigger
  isArchive: boolean
  totalScoreMode: TotalScoreMode
  formulaExpression?: string | null
  note: string | null
  operatorId: string | null
  operatorName: string | null
  createdAt: string | number
}

export interface ScoreSnapshotDetailDto extends ScoreSnapshotSummaryDto {
  componentsMeta: SnapshotComponentMeta[]
  teamBreakdown: SnapshotTeamRow[]
}

export function formatScoreNumber(value: number | null | undefined, fixedDigits?: number): string {
  if (value === null || value === undefined || Number.isNaN(value)) return '-'
  if (fixedDigits !== undefined) {
    return value.toFixed(fixedDigits)
  }
  const rounded = Number(value.toFixed(4))
  return String(rounded)
}

export function formatSignedScore(value: number): string {
  const txt = formatScoreNumber(value)
  return value > 0 ? `+${txt}` : txt
}

async function request<T>(url: string, options?: RequestInit): Promise<T> {
  const res = await fetch(`${BASE}${url}`, {
    headers: { 'Content-Type': 'application/json' },
    ...options,
  })

  if (!res.ok) {
    const body = await res.json().catch(() => ({}))
    throw new Error(body.title || body.message || `HTTP ${res.status}`)
  }

  if (res.status === 204) return undefined as T
  const text = await res.text()
  return text ? JSON.parse(text) : (undefined as T)
}

// ---- Score Config & Components ----

export const getScoreConfig = (gameId: number) =>
  request<GameScoreConfigDto>(`/games/${gameId}/score-config`)

export const updateScoreConfig = (gameId: number, model: GameScoreConfigUpdateModel) =>
  request<GameScoreConfigDto>(`/games/${gameId}/score-config`, {
    method: 'PUT',
    body: JSON.stringify(model),
  })

export const previewScoreFormula = (gameId: number, model: FormulaPreviewRequestModel) =>
  request<FormulaPreviewResponseDto>(`/games/${gameId}/score-config/formula/preview`, {
    method: 'POST',
    body: JSON.stringify(model),
  })

export const createScoreComponent = (gameId: number, model: ScoreComponentUpsertModel) =>
  request<ScoreComponentDto>(`/games/${gameId}/score-config/components`, {
    method: 'POST',
    body: JSON.stringify(model),
  })

export const updateScoreComponent = (gameId: number, componentId: string, model: ScoreComponentUpsertModel) =>
  request<ScoreComponentDto>(`/games/${gameId}/score-config/components/${componentId}`, {
    method: 'PUT',
    body: JSON.stringify(model),
  })

export const reorderScoreComponents = (gameId: number, items: ScoreComponentReorderItem[]) =>
  request<GameScoreConfigDto>(`/games/${gameId}/score-config/components/reorder`, {
    method: 'PUT',
    body: JSON.stringify({ items }),
  })

export const deleteScoreComponent = (gameId: number, componentId: string) =>
  request<void>(`/games/${gameId}/score-config/components/${componentId}`, {
    method: 'DELETE',
  })

export const archiveScoreComponent = (gameId: number, componentId: string, isArchived: boolean) =>
  request<ScoreComponentDto>(`/games/${gameId}/score-config/components/${componentId}/archive`, {
    method: 'POST',
    body: JSON.stringify({ isArchived }),
  })

// ---- Score Snapshots ----

export const listScoreSnapshots = (gameId: number) =>
  request<ScoreSnapshotSummaryDto[]>(`/games/${gameId}/score-snapshots`)

export const getScoreSnapshotDetail = (gameId: number, snapshotId: string) =>
  request<ScoreSnapshotDetailDto>(`/games/${gameId}/score-snapshots/${snapshotId}`)

export const createScoreSnapshot = (gameId: number, note?: string) =>
  request<ScoreSnapshotSummaryDto>(`/games/${gameId}/score-snapshots`, {
    method: 'POST',
    body: JSON.stringify({ note: note || null }),
  })

// ---- Score Adjustments & Audit History ----

export const createScoreAdjustment = (gameId: number, model: ScoreAdjustmentCreateModel) =>
  request<ScoreAdjustmentDto>(`/games/${gameId}/score-adjustments`, {
    method: 'POST',
    body: JSON.stringify(model),
  })

export const updateScoreAdjustment = (gameId: number, id: string, model: ScoreAdjustmentUpdateModel) =>
  request<ScoreAdjustmentDto>(`/games/${gameId}/score-adjustments/${id}`, {
    method: 'PUT',
    body: JSON.stringify(model),
  })

export const voidScoreAdjustment = (gameId: number, id: string, model: ScoreAdjustmentVoidModel) =>
  request<ScoreAdjustmentDto>(`/games/${gameId}/score-adjustments/${id}/void`, {
    method: 'POST',
    body: JSON.stringify(model),
  })

export const restoreScoreAdjustment = (gameId: number, id: string, model: ScoreAdjustmentVoidModel) =>
  request<ScoreAdjustmentDto>(`/games/${gameId}/score-adjustments/${id}/restore`, {
    method: 'POST',
    body: JSON.stringify(model),
  })

export const listScoreAdjustments = (
  gameId: number,
  params: {
    page?: number
    pageSize?: number
    category?: ScoreAdjustmentCategory
    componentId?: string
    teamId?: number
    includeVoided?: boolean
    zeroDayOnly?: boolean
  } = {}
) => {
  const search = new URLSearchParams()
  if (params.page) search.set('page', String(params.page))
  if (params.pageSize) search.set('pageSize', String(params.pageSize))
  if (params.category) search.set('category', params.category)
  if (params.componentId) search.set('componentId', params.componentId)
  if (params.teamId) search.set('teamId', String(params.teamId))
  if (params.includeVoided !== undefined) search.set('includeVoided', String(params.includeVoided))
  if (params.zeroDayOnly) search.set('zeroDayOnly', 'true')
  return request<ScoreAdjustmentListResponse>(`/games/${gameId}/score-adjustments?${search}`)
}

export const getScoreAdjustmentHistory = (gameId: number, id: string) =>
  request<ScoreAdjustmentAuditLogDto[]>(`/games/${gameId}/score-adjustments/${id}/history`)

export const listScoreAuditLogs = (
  gameId: number,
  params: {
    page?: number
    pageSize?: number
    teamId?: number
    componentId?: string
    action?: ScoreAdjustmentAuditAction
  } = {}
) => {
  const search = new URLSearchParams()
  if (params.page) search.set('page', String(params.page))
  if (params.pageSize) search.set('pageSize', String(params.pageSize))
  if (params.teamId) search.set('teamId', String(params.teamId))
  if (params.componentId) search.set('componentId', params.componentId)
  if (params.action) search.set('action', params.action)
  return request<AuditLogListResponse>(`/games/${gameId}/score-adjustments/audit-logs?${search}`)
}

export const getAuditLogsExportUrl = (
  gameId: number,
  params: { teamId?: number; componentId?: string; action?: ScoreAdjustmentAuditAction } = {}
) => {
  const search = new URLSearchParams()
  if (params.teamId) search.set('teamId', String(params.teamId))
  if (params.componentId) search.set('componentId', params.componentId)
  if (params.action) search.set('action', params.action)
  const qs = search.toString()
  return `${BASE}/games/${gameId}/score-adjustments/audit-logs/export${qs ? `?${qs}` : ''}`
}

export const getZeroDayBonusStats = (gameId: number) =>
  request<ZeroDayBonusStats>(`/games/${gameId}/score-adjustments/zeroday-stats`)

export const getTeamComponentSummary = (gameId: number, teamId: number) =>
  request<TeamComponentScoreSummary[]>(`/games/${gameId}/score-adjustments/teams/${teamId}/summary`)

export const searchTeams = (gameId: number, q: string) => {
  const search = new URLSearchParams({ q })
  return request<TeamSearchResult[]>(`/games/${gameId}/teams/search?${search}`)
}
