import {
  Alert,
  Avatar,
  Box,
  Button,
  Group,
  Pagination,
  Paper,
  Select,
  Stack,
  Table,
  Text,
  useMantineTheme,
} from '@mantine/core'
import cx from 'clsx'
import React, { FC, useEffect, useState, useMemo } from 'react'
import { useTranslation } from 'react-i18next'
import { useParams } from 'react-router'
import { ScoreboardProps } from '@Components/ScoreboardTable'
import { ScrollingText } from '@Components/ScrollingText'
import { MobileScoreboardItemModal } from '@Components/mobile/ScoreboardItemModal'
import { formatScoreNumber } from '@Utils/AdminScoreApi'
import { BloodBonus, useBonusLabels } from '@Utils/Shared'
import { useGameScoreboard } from '@Hooks/useGame'
import { ScoreboardItem, ScoreComponentMeta, TotalScoreMode } from '@Api'
import misc from '@Styles/Misc.module.css'
import classes from '@Styles/ScoreboardTable.module.css'

const RANK_WIDTH = 46
const SCORE_WIDTH = 72
const ZERO_DAY_SCORE_WIDTH = 76
const COMP_WIDTH = 82

const TableRow: FC<{
  item: ScoreboardItem
  mode: TotalScoreMode
  totalDigits: number
  visibleComponents: ScoreComponentMeta[]
  displayRank: number | string
  onOpenDetail: () => void
}> = React.memo(({ item, mode, totalDigits, visibleComponents, displayRank, onOpenDetail }) => {
  const theme = useMantineTheme()
  const isLegacy = mode === 'LegacySum'
  const hasTotalColumn = mode === 'Composite' || mode === 'CustomFormula'

  return (
    <Table.Tr>
      <Table.Td className={classes.mono}>{displayRank}</Table.Td>
      <Table.Td className={classes.teamCell} style={{ minWidth: 120 }}>
        <Group justify="left" gap={5} wrap="nowrap" style={{ minWidth: 0, flex: 1 }}>
          <Avatar
            alt="avatar"
            src={item.avatar}
            radius="xl"
            size={28}
            color={theme.primaryColor}
            className={misc.cPointer}
          >
            {item.name?.slice(0, 1) ?? 'T'}
          </Avatar>
          <ScrollingText
            text={item.name || ''}
            size="sm"
            onClick={onOpenDetail}
            style={{ width: '100%', minWidth: 0 }}
          />
        </Group>
      </Table.Td>
      {isLegacy && (
        <>
          <Table.Td className={classes.mono}>{formatScoreNumber(item.score)}</Table.Td>
          <Table.Td className={classes.mono}>{formatScoreNumber(item.zeroDayScore ?? 0)}</Table.Td>
        </>
      )}
      {hasTotalColumn && (
        <Table.Td className={classes.mono}>
          <Text fw={700} ff="monospace" fz="xs" c="blue">
            {formatScoreNumber(item.totalScore ?? item.score, totalDigits)}
          </Text>
        </Table.Td>
      )}
      {!isLegacy &&
        visibleComponents.map((comp) => (
          <Table.Td key={comp.id} className={classes.mono}>
            {formatScoreNumber(item.componentScores?.[comp.id]?.rawScore ?? 0)}
          </Table.Td>
        ))}
    </Table.Tr>
  )
})

const ITEM_COUNT_PER_PAGE = 10

export const MobileScoreboardTable: FC<ScoreboardProps> = ({ divisionId, setDivisionId }) => {
  const { id } = useParams()
  const numId = parseInt(id ?? '-1')
  const [activePage, setPage] = useState(1)
  const [bloodBonus, setBloodBonus] = useState(BloodBonus.default)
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

  const visibleComponents = useMemo(
    () => (scoreboard?.scoreComponents ?? []).filter((c) => c.showOnScoreboard),
    [scoreboard?.scoreComponents]
  )

  useEffect(() => {
    if (mode !== 'Disabled') {
      setCustomSortComponentId(null)
      setCustomSortDir('desc')
    }
  }, [mode])

  const divisionOptions = useMemo(
    () =>
      (scoreboard?.divisions ?? [])
        .filter((div) => div.id !== undefined && div.id !== null)
        .map((div) => ({
          value: div.id!.toString(),
          label: div.name?.trim() || `#${div.id}`,
        })),
    [scoreboard?.divisions]
  )

  const selectValue = useMemo(() => (divisionId === null ? 'all' : divisionId.toString()), [divisionId])

  useEffect(() => {
    if (divisionId !== null && !divisionOptions.some((opt) => Number(opt.value) === divisionId)) {
      setDivisionId(null)
    }
  }, [divisionOptions, divisionId, setDivisionId])

  const isCustomSortActive = mode === 'Disabled' && customSortComponentId !== null
  const customSortComponent = visibleComponents.find((c) => c.id === customSortComponentId) ?? null

  const filtered = useMemo(() => {
    const baseList =
      divisionId === null
        ? (scoreboard?.items ?? []).filter((s) => s.rank > 0)
        : (scoreboard?.items ?? []).filter((s) => (s.divisionId ?? null) === divisionId)

    if (isCustomSortActive && customSortComponentId) {
      const dir = customSortDir === 'desc' ? -1 : 1
      return [...baseList].sort((a, b) => {
        const av = a.componentScores?.[customSortComponentId]?.rawScore ?? 0
        const bv = b.componentScores?.[customSortComponentId]?.rawScore ?? 0
        if (av !== bv) return (av - bv) * dir
        return (a.rank || Number.MAX_SAFE_INTEGER) - (b.rank || Number.MAX_SAFE_INTEGER)
      })
    }
    return baseList
  }, [scoreboard, divisionId, isCustomSortActive, customSortComponentId, customSortDir])

  const base = (activePage - 1) * ITEM_COUNT_PER_PAGE
  const currentItems = filtered?.slice(base, base + ITEM_COUNT_PER_PAGE)

  const [currentItem, setCurrentItem] = useState<ScoreboardItem | null>(null)
  const [itemDetailOpened, setItemDetailOpened] = useState(false)

  const { t } = useTranslation()

  useEffect(() => {
    if (scoreboard) {
      setBloodBonus(new BloodBonus(scoreboard.bloodBonus))
    }
  }, [scoreboard])

  const divisionMap = useMemo(() => {
    const map = new Map<number, string>()
    scoreboard?.divisions?.forEach((div) => {
      map.set(div.id, div.name.trim())
    })
    return map
  }, [scoreboard?.divisions])

  const bloodData = useBonusLabels(bloodBonus)
  const isLegacy = mode === 'LegacySum'
  const isComposite = mode === 'Composite' || mode === 'CustomFormula'
  const totalDigits = scoreboard?.totalScoreRoundingDigits ?? 2

  const handleToggleSort = (compId: string) => {
    if (mode !== 'Disabled') return
    if (customSortComponentId !== compId) {
      setCustomSortComponentId(compId)
      setCustomSortDir('desc')
    } else if (customSortDir === 'desc') {
      setCustomSortDir('asc')
    } else {
      setCustomSortComponentId(null)
      setCustomSortDir('desc')
    }
    setPage(1)
  }

  return (
    <Paper shadow="xs" p="sm">
      <Stack gap="xs">
        {divisionOptions.length > 0 && (
          <Select
            defaultValue="all"
            data={[{ value: 'all', label: t('game.label.score_table.all_teams') }, ...divisionOptions]}
            value={selectValue}
            onChange={(div) => {
              if (!div || div === 'all') {
                setDivisionId(null)
              } else {
                const parsed = Number(div)
                setDivisionId(Number.isNaN(parsed) ? null : parsed)
              }
              setPage(1)
            }}
          />
        )}
        {isCustomSortActive && customSortComponent && (
          <Alert color="blue" variant="light" py={6}>
            <Group justify="space-between" gap="xs">
              <Text size="xs">
                按「{customSortComponent.name}」({customSortDir === 'desc' ? '降序' : '升序'}) 临时排序
              </Text>
              <Button
                size="compact-xs"
                variant="subtle"
                onClick={() => {
                  setCustomSortComponentId(null)
                  setCustomSortDir('desc')
                  setPage(1)
                }}
              >
                重置
              </Button>
            </Group>
          </Alert>
        )}
        <Box pos="relative" maw="100%" style={{ overflow: 'auto' }}>
          <Table className={classes.table}>
            <colgroup>
              <col style={{ width: RANK_WIDTH }} />
              <col style={{ minWidth: 130 }} />
              {isLegacy && (
                <>
                  <col style={{ width: SCORE_WIDTH }} />
                  <col style={{ width: ZERO_DAY_SCORE_WIDTH }} />
                </>
              )}
              {isComposite && <col style={{ width: SCORE_WIDTH }} />}
              {!isLegacy && visibleComponents.map((c) => <col key={c.id} style={{ width: COMP_WIDTH }} />)}
            </colgroup>
            <Table.Thead className={classes.thead}>
              <Table.Tr>
                <Table.Th className={classes.header}>{t('game.label.score_table.rank_total')}</Table.Th>
                <Table.Th className={classes.header}>{t('common.label.team')}</Table.Th>
                {isLegacy && (
                  <>
                    <Table.Th className={classes.header}>{t('game.label.score_table.score_total')}</Table.Th>
                    <Table.Th className={classes.header}>
                      {t('game.label.score_table.zero_day_score', { defaultValue: '0day得分' })}
                    </Table.Th>
                  </>
                )}
                {isComposite && (
                  <Table.Th className={classes.header}>{t('game.label.score_table.score_total')}</Table.Th>
                )}
                {!isLegacy &&
                  visibleComponents.map((comp) => (
                    <Table.Th
                      key={comp.id}
                      className={cx(classes.header, mode === 'Disabled' && classes.pointer)}
                      onClick={mode === 'Disabled' ? () => handleToggleSort(comp.id) : undefined}
                    >
                      {comp.name}
                    </Table.Th>
                  ))}
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {scoreboard &&
                currentItems?.map((item, idx) => (
                  <TableRow
                    key={item.id}
                    item={item}
                    mode={mode}
                    totalDigits={totalDigits}
                    visibleComponents={visibleComponents}
                    displayRank={isCustomSortActive ? base + idx + 1 : item.rank || '-'}
                    onOpenDetail={() => {
                      setCurrentItem(item)
                      setItemDetailOpened(true)
                    }}
                  />
                ))}
            </Table.Tbody>
          </Table>
        </Box>
        <Group justify="center">
          <Pagination
            value={activePage}
            onChange={setPage}
            total={Math.max(1, Math.ceil((filtered?.length ?? 0) / ITEM_COUNT_PER_PAGE))}
            boundaries={1}
            siblings={1}
          />
        </Group>
      </Stack>
      <MobileScoreboardItemModal
        scoreboard={scoreboard}
        divisionMap={divisionMap}
        bloodBonusMap={bloodData}
        opened={itemDetailOpened}
        withCloseButton={false}
        size="lg"
        onClose={() => setItemDetailOpened(false)}
        item={currentItem}
      />
    </Paper>
  )
}
