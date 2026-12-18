import {
  Alert,
  alpha,
  Avatar,
  Badge,
  Box,
  Button,
  Center,
  Grid,
  Group,
  Pagination,
  Paper,
  Select,
  Stack,
  Table,
  Text,
  TextInput,
  Tooltip,
  useMantineColorScheme,
  useMantineTheme,
} from '@mantine/core'
import { useDebouncedValue } from '@mantine/hooks'
import {
  mdiAccountGroup,
  mdiArrowDown,
  mdiArrowUp,
  mdiFlagOutline,
  mdiMagnify,
  mdiSortVariant,
} from '@mdi/js'
import { Icon } from '@mdi/react'
import cx from 'clsx'
import dayjs from 'dayjs'
import React, { FC, useEffect, useState, useMemo } from 'react'
import { useTranslation } from 'react-i18next'
import { useParams } from 'react-router'
import { ScoreboardItemModal } from '@Components/ScoreboardItemModal'
import { ScrollingText } from '@Components/ScrollingText'
import { formatScoreNumber } from '@Utils/AdminScoreApi'
import { useLanguage } from '@Utils/I18n'
import {
  BloodBonus,
  BloodsTypes,
  useChallengeCategoryLabelMap,
  SubmissionTypeIconMap,
  useBonusLabels,
  PartialIconProps,
} from '@Utils/Shared'
import { useGameScoreboard } from '@Hooks/useGame'
import {
  ChallengeInfo,
  ChallengeCategory,
  ComponentScoreDetail,
  ScoreboardItem,
  ScoreComponentMeta,
  SubmissionType,
  TotalScoreMode,
} from '@Api'
import misc from '@Styles/Misc.module.css'
import classes from '@Styles/ScoreboardTable.module.css'

const LEGACY_WIDTHS = [60, 60, 175, 60, 70, 80]
const COMPOSITE_WIDTHS = [60, 60, 175, 60, 85]
const DISABLED_WIDTHS = [60, 60, 175, 60]

const computeLefts = (widths: number[]) =>
  widths.reduce(
    (acc, cur) => {
      acc.push(acc[acc.length - 1] + cur)
      return acc
    },
    [0]
  )

const LEGACY_LEFTS = computeLefts(LEGACY_WIDTHS)
const COMPOSITE_LEFTS = computeLefts(COMPOSITE_WIDTHS)
const DISABLED_LEFTS = computeLefts(DISABLED_WIDTHS)

const COMPONENT_COL_MIN_WIDTH = 104

function formulaSummary(comp: ScoreComponentMeta, detail?: ComponentScoreDetail): string {
  if (!comp.includedInTotal || comp.formulaMode === 'Excluded') {
    return '未计入总分（独立展示）'
  }
  const denom = detail?.denominator ?? comp.effectiveDenominator ?? comp.maxScore
  switch (comp.formulaMode) {
    case 'MaxNormalized':
      return `按最高分归一化 · 权重 ${formatScoreNumber(comp.weight)} · 当前 R_max = ${formatScoreNumber(denom ?? 0)}`
    case 'FixedMaxNormalized':
      return `按固定满分归一化 · 权重 ${formatScoreNumber(comp.weight)} · 满分 M = ${formatScoreNumber(denom ?? 0)}`
    case 'LinearWeight':
      return `线性加权 · 系数 ${formatScoreNumber(comp.weight)}`
    default:
      return ''
  }
}

interface TableHeaderProps {
  challenges?: Record<string, ChallengeInfo[]>
  mode: TotalScoreMode
  visibleComponents: ScoreComponentMeta[]
  primarySortComponentId?: string | null
  customSortComponentId: string | null
  customSortDir: 'desc' | 'asc'
  onToggleComponentSort: (componentId: string) => void
}

const TableHeader: FC<TableHeaderProps> = React.memo(
  ({
    challenges,
    mode,
    visibleComponents,
    primarySortComponentId,
    customSortComponentId,
    customSortDir,
    onToggleComponentSort,
  }) => {
    const theme = useMantineTheme()
    const { colorScheme } = useMantineColorScheme()
    const { t } = useTranslation()
    const challengeCategoryLabelMap = useChallengeCategoryLabelMap()

    const isLegacy = mode === 'LegacySum'
    const isComposite = mode === 'Composite'
    const isCustomFormula = mode === 'CustomFormula'
    const hasTotalColumn = isComposite || isCustomFormula
    const isDisabled = mode === 'Disabled'

    const stickyWidths = isLegacy ? LEGACY_WIDTHS : hasTotalColumn ? COMPOSITE_WIDTHS : DISABLED_WIDTHS
    const stickyLefts = isLegacy ? LEGACY_LEFTS : hasTotalColumn ? COMPOSITE_LEFTS : DISABLED_LEFTS
    const challengeKeys = Object.keys(challenges ?? {})

    const hiddenCols = stickyWidths.map((w, i) => (
      <Table.Th
        key={`sticky-${i}`}
        className={classes.left}
        style={{
          left: stickyLefts[i],
          width: w,
          minWidth: w,
          maxWidth: w,
        }}
      >
        &nbsp;
      </Table.Th>
    ))

    const baseHeaders = isLegacy
      ? [
          t('game.label.score_table.rank_total'),
          t('game.label.score_table.rank_division'),
          t('common.label.team'),
          t('game.label.score_table.solved_count'),
          t('game.label.score_table.score_total'),
          t('game.label.score_table.zero_day_score', { defaultValue: '0day得分' }),
        ]
      : hasTotalColumn
        ? [
            t('game.label.score_table.rank_total'),
            t('game.label.score_table.rank_division'),
            t('common.label.team'),
            t('game.label.score_table.solved_count'),
            t('game.label.score_table.score_total'),
          ]
        : [
            t('game.label.score_table.rank_total'),
            t('game.label.score_table.rank_division'),
            t('common.label.team'),
            t('game.label.score_table.solved_count'),
          ]

    return (
      <Table.Thead className={classes.thead}>
        <Table.Tr className={misc.noBorder}>
          {hiddenCols}
          {!isLegacy && visibleComponents.length > 0 && (
            <Table.Th colSpan={visibleComponents.length} h="3rem">
              &nbsp;
            </Table.Th>
          )}
          {challengeKeys.length === 0 && isLegacy && <Table.Th h="3rem">&nbsp;</Table.Th>}
          {challenges &&
            challengeKeys.map((key) => {
              const cate = challengeCategoryLabelMap.get(key as ChallengeCategory)!
              return (
                <Table.Th
                  key={key}
                  colSpan={challenges[key].length}
                  h="3rem"
                  style={{
                    backgroundColor: alpha(
                      theme.colors[cate.color][colorScheme === 'dark' ? 8 : 6],
                      colorScheme === 'dark' ? 0.15 : 0.2
                    ),
                  }}
                >
                  <Group gap={4} wrap="nowrap" justify="center" w="100%">
                    <Icon path={cate.icon} size={1} color={theme.colors[cate.color][colorScheme === 'dark' ? 8 : 6]} />
                    <Text c={cate.color} className={classes.text} ff="text" fz="sm">
                      {key}
                    </Text>
                  </Group>
                </Table.Th>
              )
            })}
        </Table.Tr>
        {/* Challenge Name */}
        <Table.Tr>
          {hiddenCols}
          {!isLegacy && visibleComponents.length > 0 && (
            <Table.Th colSpan={visibleComponents.length} h="1.8rem">
              &nbsp;
            </Table.Th>
          )}
          {challenges &&
            challengeKeys.map((key) =>
              challenges[key].map((item) => <Table.Th key={item.id}>{item.title}</Table.Th>)
            )}
        </Table.Tr>
        {/* Headers & Score */}
        <Table.Tr>
          {baseHeaders.map((header, idx) => (
            <Table.Th
              key={idx}
              className={cx(classes.left, classes.header)}
              style={{
                left: stickyLefts[idx],
                width: stickyWidths[idx],
                minWidth: stickyWidths[idx],
                maxWidth: stickyWidths[idx],
              }}
            >
              {header}
            </Table.Th>
          ))}
          {!isLegacy &&
            visibleComponents.map((comp) => {
              const isActiveSort = isDisabled && customSortComponentId === comp.id
              const isPrimaryDefault = isDisabled && !customSortComponentId && primarySortComponentId === comp.id
              return (
                <Table.Th
                  key={comp.id}
                  className={cx(classes.header, isDisabled && classes.pointer)}
                  style={{ minWidth: COMPONENT_COL_MIN_WIDTH }}
                  onClick={isDisabled ? () => onToggleComponentSort(comp.id) : undefined}
                >
                  <Tooltip
                    label={
                      isDisabled
                        ? `点击按「${comp.name}」临时排序（显示原始分）`
                        : isCustomFormula
                          ? `${comp.name}（展示原始分）`
                          : `${comp.name}（展示原始分）· ${formulaSummary(comp)}`
                    }
                    transitionProps={{ transition: 'pop' }}
                  >
                    <Group gap={4} justify="center" wrap="nowrap">
                      <Text fz="xs" fw={700} span>
                        {comp.name}
                      </Text>
                      {isComposite && comp.includedInTotal && (
                        <Badge size="xs" variant="light" color="blue" px={4}>
                          {formatScoreNumber(comp.weight)}
                        </Badge>
                      )}
                      {isComposite && !comp.includedInTotal && (
                        <Badge size="xs" variant="outline" color="gray" px={4}>
                          独立
                        </Badge>
                      )}
                      {isDisabled && isActiveSort && (
                        <Icon
                          path={customSortDir === 'desc' ? mdiArrowDown : mdiArrowUp}
                          size={0.65}
                          color={theme.colors.blue[5]}
                        />
                      )}
                      {isDisabled && isPrimaryDefault && (
                        <Icon path={mdiArrowDown} size={0.6} color={theme.colors.gray[5]} />
                      )}
                      {isDisabled && !isActiveSort && !isPrimaryDefault && (
                        <Icon path={mdiSortVariant} size={0.55} color={theme.colors.gray[5]} />
                      )}
                    </Group>
                  </Tooltip>
                </Table.Th>
              )
            })}
          {challenges &&
            challengeKeys.map((key) =>
              challenges[key].map((item) => (
                <Table.Th key={item.id} className={classes.mono}>
                  {item.score}
                </Table.Th>
              ))
            )}
        </Table.Tr>
      </Table.Thead>
    )
  }
)

const TableRow: FC<{
  item: ScoreboardItem
  mode: TotalScoreMode
  totalDigits: number
  visibleComponents: ScoreComponentMeta[]
  isCustomSortActive: boolean
  allRank: boolean
  tableRank: number
  onOpenDetail: () => void
  iconMap: Map<SubmissionType, PartialIconProps | undefined>
  challenges?: Record<string, ChallengeInfo[]>
  divisionMap: Map<number, string>
}> = React.memo(
  ({
    item,
    mode,
    totalDigits,
    visibleComponents,
    isCustomSortActive,
    challenges,
    onOpenDetail,
    iconMap,
    tableRank,
    allRank,
    divisionMap,
  }) => {
    const challengeCategoryLabelMap = useChallengeCategoryLabelMap()
    const solved = item.solvedChallenges
    const theme = useMantineTheme()
    const { colorScheme } = useMantineColorScheme()
    const { locale } = useLanguage()
    const divisionName =
      item.divisionId !== undefined && item.divisionId !== null ? divisionMap.get(item.divisionId) : undefined

    const isLegacy = mode === 'LegacySum'
    const isComposite = mode === 'Composite'
    const hasTotalColumn = isComposite || mode === 'CustomFormula'
    const stickyWidths = isLegacy ? LEGACY_WIDTHS : hasTotalColumn ? COMPOSITE_WIDTHS : DISABLED_WIDTHS
    const stickyLefts = isLegacy ? LEGACY_LEFTS : hasTotalColumn ? COMPOSITE_LEFTS : DISABLED_LEFTS

    const zeroScoreIcon = useMemo(() => {
      const normalIcon = iconMap.get(SubmissionType.Normal)
      const color = colorScheme === 'dark' ? theme.colors.gray[4] : theme.colors.gray[6]

      return {
        path: mdiFlagOutline,
        size: normalIcon?.size ?? 1,
        color,
      }
    }, [iconMap, theme, colorScheme])

    const displayRank = isCustomSortActive ? tableRank : item.rank || '-'
    const displayDivRank = isCustomSortActive ? tableRank : allRank ? item.rank : (item.divisionRank ?? tableRank)

    return (
      <Table.Tr>
        <Table.Td className={cx(classes.mono, classes.left)} style={{ left: stickyLefts[0], width: stickyWidths[0] }}>
          {displayRank}
        </Table.Td>
        <Table.Td className={cx(classes.mono, classes.left)} style={{ left: stickyLefts[1], width: stickyWidths[1] }}>
          {displayDivRank}
        </Table.Td>
        <Table.Td className={classes.left} style={{ left: stickyLefts[2], width: stickyWidths[2] }}>
          <Group
            justify="left"
            gap={5}
            wrap="nowrap"
            onClick={onOpenDetail}
            maw={stickyWidths[2] - 10}
            className={classes.pointer}
          >
            <Avatar alt="avatar" src={item.avatar} radius="xl" size={30} color={theme.primaryColor}>
              {item.name?.slice(0, 1) ?? 'T'}
            </Avatar>
            <Stack gap={0} h="2.5rem" justify="center" w={stickyWidths[2] - 45}>
              <ScrollingText size="sm" text={item.name || ''} onClick={onOpenDetail} />
              {!!divisionName && (
                <Text size="xs" c="dimmed" ta="start" truncate className={classes.text}>
                  {divisionName}
                </Text>
              )}
            </Stack>
          </Group>
        </Table.Td>
        <Table.Td className={cx(classes.mono, classes.left)} style={{ left: stickyLefts[3], width: stickyWidths[3] }}>
          {solved?.length ?? item.solvedCount}
        </Table.Td>

        {isLegacy && (
          <>
            <Table.Td
              className={cx(classes.mono, classes.left)}
              style={{ left: stickyLefts[4], width: stickyWidths[4] }}
            >
              {formatScoreNumber(item.score)}
            </Table.Td>
            <Table.Td
              className={cx(classes.mono, classes.left)}
              style={{ left: stickyLefts[5], width: stickyWidths[5] }}
            >
              {formatScoreNumber(item.zeroDayScore ?? 0)}
            </Table.Td>
          </>
        )}

        {hasTotalColumn && (
          <Table.Td
            className={cx(classes.mono, classes.left)}
            style={{ left: stickyLefts[4], width: stickyWidths[4] }}
          >
            <Text fw={800} ff="monospace" fz="xs" c="blue">
              {formatScoreNumber(item.totalScore ?? item.score, totalDigits)}
            </Text>
          </Table.Td>
        )}

        {!isLegacy &&
          visibleComponents.map((comp) => {
            const detail = item.componentScores?.[comp.id]
            const rawVal = detail?.rawScore ?? 0
            if (isComposite) {
              return (
                <Table.Td key={comp.id} className={classes.mono}>
                  <Tooltip
                    transitionProps={{ transition: 'pop' }}
                    multiline
                    w={240}
                    label={
                      <Stack gap={2}>
                        <Text fz="xs" fw={700}>
                          {comp.name}
                        </Text>
                        <Text fz="xs" ff="monospace">
                          原始分：{formatScoreNumber(rawVal)}
                        </Text>
                        {comp.includedInTotal ? (
                          <>
                            <Text fz="xs" c="dimmed">
                              {formulaSummary(comp, detail)}
                            </Text>
                            <Text fz="xs" ff="monospace" fw={700} c="teal.3">
                              折算分：{formatScoreNumber(detail?.weightedScore ?? 0, comp.roundingDigits)}
                            </Text>
                          </>
                        ) : (
                          <Text fz="xs" c="dimmed">
                            未计入总分（独立展示）
                          </Text>
                        )}
                      </Stack>
                    }
                  >
                    <Text span ff="monospace" fz="xs" style={{ cursor: 'help' }}>
                      {formatScoreNumber(rawVal)}
                    </Text>
                  </Tooltip>
                </Table.Td>
              )
            }
            return (
              <Table.Td key={comp.id} className={classes.mono}>
                {formatScoreNumber(rawVal)}
              </Table.Td>
            )
          })}

        {challenges &&
          Object.keys(challenges).map((key) =>
            challenges[key].map((chalInfo) => {
              const chal = solved?.find((c) => c.id === chalInfo.id)
              const isZeroScore = chal && chal.type === SubmissionType.Normal && (chal.score ?? 0) === 0
              const icon = isZeroScore ? zeroScoreIcon : iconMap.get(chal?.type ?? SubmissionType.Unaccepted)

              if (!icon) return <Table.Td key={chalInfo.id} className={classes.mono} />

              const cate = challengeCategoryLabelMap.get(chalInfo.category as ChallengeCategory)!

              return (
                <Table.Td key={chalInfo.id} className={classes.mono}>
                  <Tooltip
                    transitionProps={{ transition: 'pop' }}
                    label={
                      <Stack align="flex-start" gap={0} maw="20rem">
                        <Text lineClamp={3} fz="xs" className={classes.text}>
                          {chalInfo.title}
                        </Text>
                        <Text c={cate.color} fz="xs" className={cx(classes.text, classes.mono)}>
                          + {chal?.score} pts
                        </Text>
                        <Text c="dimmed" fz="xs" className={cx(classes.text, classes.mono)}>
                          # {dayjs(chal?.time).locale(locale).format('L LTS')}
                        </Text>
                      </Stack>
                    }
                  >
                    <Center>
                      <Icon {...icon} />
                    </Center>
                  </Tooltip>
                </Table.Td>
              )
            })
          )}
      </Table.Tr>
    )
  }
)

const ITEM_COUNT_PER_PAGE = 30

export interface ScoreboardProps {
  divisionId: number | null
  setDivisionId: (div: number | null) => void
}

export const ScoreboardTable: FC<ScoreboardProps> = ({ divisionId, setDivisionId }) => {
  const { id } = useParams()
  const numId = parseInt(id ?? '-1')
  const { iconMap } = SubmissionTypeIconMap(1)
  const [activePage, setPage] = useState(1)
  const [bloodBonus, setBloodBonus] = useState(BloodBonus.default)

  const [keyword, setKeyword] = useState('')
  const [debouncedKeyword] = useDebouncedValue(keyword, 400)
  const [customSortComponentId, setCustomSortComponentId] = useState<string | null>(null)
  const [customSortDir, setCustomSortDir] = useState<'desc' | 'asc'>('desc')

  const { scoreboard } = useGameScoreboard(numId)

  const mode: TotalScoreMode = useMemo(() => {
    if (!scoreboard?.totalScoreMode) return 'LegacySum'
    if (
      scoreboard.totalScoreMode !== 'LegacySum' &&
      scoreboard.totalScoreMode !== 'CustomFormula' &&
      (!scoreboard.scoreComponents || scoreboard.scoreComponents.length === 0)
    ) {
      return 'LegacySum'
    }
    return scoreboard.totalScoreMode
  }, [scoreboard?.totalScoreMode, scoreboard?.scoreComponents])

  const totalDigits = scoreboard?.totalScoreRoundingDigits ?? 2

  const visibleComponents = useMemo(
    () => (scoreboard?.scoreComponents ?? []).filter((c) => c.showOnScoreboard),
    [scoreboard?.scoreComponents]
  )

  useEffect(() => {
    if (mode !== 'Disabled') {
      setCustomSortComponentId(null)
      setCustomSortDir('desc')
    } else if (
      customSortComponentId &&
      !visibleComponents.some((c) => c.id === customSortComponentId)
    ) {
      setCustomSortComponentId(null)
      setCustomSortDir('desc')
    }
  }, [mode, visibleComponents, customSortComponentId])

  const divisionMap = useMemo(() => {
    const map = new Map<number, string>()
    scoreboard?.divisions?.forEach((div) => {
      map.set(div.id, div.name.trim())
    })
    return map
  }, [scoreboard?.divisions])

  const divisionOptions = useMemo(
    () =>
      (scoreboard?.divisions ?? []).map((div) => ({
        value: div.id.toString(),
        label: div.name.trim(),
      })),
    [scoreboard?.divisions]
  )

  const selectValue = useMemo(() => (divisionId === null ? 'all' : divisionId.toString()), [divisionId])

  useEffect(() => {
    if (divisionId !== null && !divisionMap.has(divisionId)) {
      setDivisionId(null)
    }
  }, [divisionMap, divisionId, setDivisionId])

  const isCustomSortActive = mode === 'Disabled' && customSortComponentId !== null

  const customSortComponent = useMemo(
    () => visibleComponents.find((c) => c.id === customSortComponentId) ?? null,
    [visibleComponents, customSortComponentId]
  )

  const handleToggleComponentSort = (componentId: string) => {
    if (mode !== 'Disabled') return
    if (customSortComponentId !== componentId) {
      setCustomSortComponentId(componentId)
      setCustomSortDir('desc')
    } else if (customSortDir === 'desc') {
      setCustomSortDir('asc')
    } else {
      setCustomSortComponentId(null)
      setCustomSortDir('desc')
    }
    setPage(1)
  }

  const filteredList = useMemo(() => {
    if (!scoreboard?.items) return []

    let list: ScoreboardItem[]
    if (!!debouncedKeyword && debouncedKeyword.length > 0) {
      list = scoreboard.items.filter((s) => s.name?.toLowerCase().includes(debouncedKeyword.toLowerCase()))
    } else if (divisionId !== null) {
      list = scoreboard.items.filter((s) => (s.divisionId ?? null) === divisionId)
    } else {
      list = scoreboard.items.filter((s) => s.rank > 0)
    }

    if (isCustomSortActive && customSortComponentId) {
      const dir = customSortDir === 'desc' ? -1 : 1
      return [...list].sort((a, b) => {
        const av = a.componentScores?.[customSortComponentId]?.rawScore ?? 0
        const bv = b.componentScores?.[customSortComponentId]?.rawScore ?? 0
        if (av !== bv) return (av - bv) * dir
        if (a.rank !== b.rank) return (a.rank || Number.MAX_SAFE_INTEGER) - (b.rank || Number.MAX_SAFE_INTEGER)
        return a.id - b.id
      })
    }

    return list
  }, [scoreboard, debouncedKeyword, divisionId, isCustomSortActive, customSortComponentId, customSortDir])

  useEffect(() => {
    setPage(1)
    setDivisionId(null)
    setKeyword('')
    setCustomSortComponentId(null)
    setCustomSortDir('desc')
  }, [id, setDivisionId])

  const base = (activePage - 1) * ITEM_COUNT_PER_PAGE
  const currentItems = filteredList?.slice(base, base + ITEM_COUNT_PER_PAGE)

  const [currentItem, setCurrentItem] = useState<ScoreboardItem | null>(null)
  const [itemDetailOpened, setItemDetailOpened] = useState(false)

  const { t } = useTranslation()

  useEffect(() => {
    if (scoreboard) {
      setBloodBonus(new BloodBonus(scoreboard.bloodBonus))
    }
  }, [scoreboard])

  const bloodData = useBonusLabels(bloodBonus)
  const hasDivisionFilter = divisionOptions.length > 0

  return (
    <Paper shadow="md" p="md">
      <Stack gap="xs">
        <Grid align="center">
          <Grid.Col span={3}>
            <Select
              defaultValue="all"
              data={[{ value: 'all', label: t('game.label.score_table.all_teams') }, ...divisionOptions]}
              value={selectValue}
              readOnly={!hasDivisionFilter}
              onChange={(div) => {
                if (!div || div === 'all') {
                  setDivisionId(null)
                } else {
                  const parsed = Number(div)
                  setDivisionId(Number.isNaN(parsed) ? null : parsed)
                }
                setPage(1)
              }}
              leftSection={<Icon path={mdiAccountGroup} size={1} />}
            />
          </Grid.Col>
          <Grid.Col span={6}>
            {mode === 'Disabled' && !isCustomSortActive && (
              <Text size="xs" c="dimmed" ta="center">
                当前未开启综合总分计算，各评分项独立展示原始分；点击评分项列头可临时排序。
              </Text>
            )}
            {mode === 'Composite' && (
              <Text size="xs" c="dimmed" ta="center">
                各评分项列展示原始分，总分列按配置权重折算汇总；鼠标悬浮分项分数或点击队伍查看折算明细。
              </Text>
            )}
            {mode === 'CustomFormula' && (
              <Text size="xs" c="dimmed" ta="center">
                各评分项列展示原始分，总分列按赛事计分规则精确汇总；点击队伍可查看各分项原始分明细。
              </Text>
            )}
          </Grid.Col>
          <Grid.Col span={3}>
            <TextInput
              placeholder={t('game.placeholder.search_team')}
              value={keyword}
              onChange={(e) => setKeyword(e.currentTarget.value)}
              leftSection={<Icon path={mdiMagnify} size={1} />}
            />
          </Grid.Col>
        </Grid>

        {isCustomSortActive && customSortComponent && (
          <Alert color="blue" variant="light" py="xs">
            <Group justify="space-between" align="center">
              <Text size="sm">
                当前按 <strong>「{customSortComponent.name}」</strong>（{customSortDir === 'desc' ? '降序' : '升序'}）临时排序，左侧排名为当前临时序号。
              </Text>
              <Button
                size="xs"
                variant="subtle"
                onClick={() => {
                  setCustomSortComponentId(null)
                  setCustomSortDir('desc')
                  setPage(1)
                }}
              >
                恢复默认排序
              </Button>
            </Group>
          </Alert>
        )}

        <Box pos="relative" mih="calc(100vh - 14rem)">
          <Table.ScrollContainer
            minWidth="100%"
            classNames={{
              scrollContainer: misc.noScrollBars,
            }}
          >
            <Table className={classes.table}>
              <TableHeader
                challenges={scoreboard?.challenges}
                mode={mode}
                visibleComponents={visibleComponents}
                primarySortComponentId={scoreboard?.primarySortComponentId}
                customSortComponentId={customSortComponentId}
                customSortDir={customSortDir}
                onToggleComponentSort={handleToggleComponentSort}
              />
              <Table.Tbody>
                {scoreboard &&
                  currentItems?.map((item, idx) => (
                    <TableRow
                      key={item.id}
                      mode={mode}
                      totalDigits={totalDigits}
                      visibleComponents={visibleComponents}
                      isCustomSortActive={isCustomSortActive}
                      allRank={divisionId === null}
                      tableRank={base + idx + 1}
                      item={item}
                      onOpenDetail={() => {
                        setCurrentItem(item)
                        setItemDetailOpened(true)
                      }}
                      challenges={scoreboard.challenges}
                      iconMap={iconMap}
                      divisionMap={divisionMap}
                    />
                  ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
          <Box className={classes.legend}>
            <Stack gap="xs">
              <Tooltip.Group>
                <Group gap="lg">
                  {BloodsTypes.map((type, idx) => (
                    <Tooltip key={idx} label={bloodData.get(type)?.name} transitionProps={{ transition: 'pop' }}>
                      <Group justify="left" gap={2}>
                        <Icon {...iconMap.get(type)!} />
                        <Text>{bloodData.get(type)?.descr}</Text>
                      </Group>
                    </Tooltip>
                  ))}
                </Group>
              </Tooltip.Group>
              <Text size="sm" c="dimmed">
                {t('game.content.scoreboard_note')}
              </Text>
            </Stack>
          </Box>
        </Box>
        <Group justify="space-between">
          <Text size="sm" c="dimmed">
            {t('game.content.scoreboard_tip')}
          </Text>
          <Pagination
            value={activePage}
            onChange={setPage}
            total={Math.max(1, Math.ceil((filteredList?.length ?? 0) / ITEM_COUNT_PER_PAGE))}
            boundaries={2}
          />
        </Group>
      </Stack>
      <ScoreboardItemModal
        scoreboard={scoreboard}
        divisionMap={divisionMap}
        bloodBonusMap={bloodData}
        opened={itemDetailOpened}
        withCloseButton={false}
        size="48rem"
        onClose={() => setItemDetailOpened(false)}
        item={currentItem}
      />
    </Paper>
  )
}
