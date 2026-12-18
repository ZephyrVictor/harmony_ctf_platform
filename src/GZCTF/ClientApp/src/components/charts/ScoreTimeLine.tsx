import { Group, Select, Stack, Text, useMantineColorScheme, useMantineTheme } from '@mantine/core'
import dayjs from 'dayjs'
import type { EChartsOption, SeriesOption } from 'echarts'
import { FC, useEffect, useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useParams } from 'react-router'
import { EchartsContainer } from '@Components/charts/EchartsContainer'
import { formatScoreNumber } from '@Utils/AdminScoreApi'
import { normalizeLanguage, useLanguage } from '@Utils/I18n'
import { getGameStatus, useGame, useGameScoreboard } from '@Hooks/useGame'
import { TimeLine, TopTimeLine } from '@Api'

interface TimeLineProps {
  divisionId: number | null
}

function niceAxisMax(rawMax: number): number {
  if (!Number.isFinite(rawMax) || rawMax <= 0) return 100
  const padded = rawMax * 1.1
  const exp = Math.pow(10, Math.floor(Math.log10(padded)))
  const norm = padded / exp
  const step =
    norm <= 1
      ? 1
      : norm <= 1.2
        ? 1.2
        : norm <= 1.5
          ? 1.5
          : norm <= 2
            ? 2
            : norm <= 2.5
              ? 2.5
              : norm <= 3
                ? 3
                : norm <= 5
                  ? 5
                  : norm <= 8
                    ? 8
                    : 10
  return Number((step * exp).toFixed(4))
}

export const ScoreTimeLine: FC<TimeLineProps> = ({ divisionId }) => {
  const { id } = useParams()
  const numId = parseInt(id ?? '-1')
  const theme = useMantineTheme()

  const { scoreboard } = useGameScoreboard(numId)
  const { game } = useGame(numId)

  const { startTime, endTime, progress, finished } = getGameStatus(game)

  const totDuration = Math.max(1, endTime.diff(startTime, 'd'))
  const longGame = totDuration > 14

  const weekProgress = (7 / totDuration) * 100
  const weekStart = progress - weekProgress
  const weekEnd = progress

  const drawStart = longGame && !finished ? weekStart : 0
  const drawEnd = longGame && !finished ? weekEnd : 100

  const { colorScheme } = useMantineColorScheme()
  const { t } = useTranslation()
  const { language } = useLanguage()
  const locale = normalizeLanguage(language)

  const timelineGroups = useMemo(() => scoreboard?.componentTimelines ?? [], [scoreboard?.componentTimelines])

  const defaultTimelineKey = useMemo(() => {
    if (timelineGroups.length === 0) return null
    if (scoreboard?.defaultTimelineComponentId) {
      const preferred = `component:${scoreboard.defaultTimelineComponentId}`
      if (timelineGroups.some((g) => g.key === preferred)) return preferred
    }
    return timelineGroups[0].key
  }, [timelineGroups, scoreboard?.defaultTimelineComponentId])

  const [selectedTimelineKey, setSelectedTimelineKey] = useState<string | null>(null)
  const [userPickedKey, setUserPickedKey] = useState(false)

  useEffect(() => {
    setUserPickedKey(false)
    setSelectedTimelineKey(null)
  }, [id])

  useEffect(() => {
    if (!defaultTimelineKey) {
      setSelectedTimelineKey(null)
      return
    }
    if (!userPickedKey || !selectedTimelineKey || !timelineGroups.some((g) => g.key === selectedTimelineKey)) {
      setSelectedTimelineKey(defaultTimelineKey)
    }
  }, [defaultTimelineKey, timelineGroups, userPickedKey, selectedTimelineKey])

  const activeGroup = useMemo(() => {
    if (timelineGroups.length === 0) return null
    return timelineGroups.find((g) => g.key === selectedTimelineKey) ?? timelineGroups[0]
  }, [timelineGroups, selectedTimelineKey])

  const divisionTimelineMap = useMemo(() => {
    const map = new Map<number, TopTimeLine[]>()
    const source = activeGroup ? activeGroup.divisions : (scoreboard?.timelines ?? [])

    source.forEach((item) => {
      const key = item.divisionId ?? 0
      map.set(key, item.teams ?? [])
    })

    return map
  }, [activeGroup, scoreboard?.timelines])

  const selectedDivisionId = useMemo(() => (divisionId === null ? 0 : divisionId), [divisionId])

  const activeTeams = useMemo(() => {
    if (divisionTimelineMap.size === 0) return undefined

    const direct = divisionTimelineMap.get(selectedDivisionId)
    if (direct) return direct

    const overall = divisionTimelineMap.get(0)
    if (overall) return overall

    const iterator = divisionTimelineMap.values().next()
    return iterator.done ? undefined : iterator.value
  }, [divisionTimelineMap, selectedDivisionId])

  const maxEventMs = useMemo(() => {
    let maxMs = 0
    activeTeams?.forEach((team) => {
      team.items?.forEach((pt) => {
        if (pt.time > maxMs) maxMs = pt.time
      })
    })
    return maxMs
  }, [activeTeams])

  const effectiveEndMs = useMemo(() => {
    const gameEnd = game?.end ?? 0
    if (maxEventMs > gameEnd) return maxEventMs
    return gameEnd
  }, [game?.end, maxEventMs])

  const chartData: SeriesOption[] = useMemo(() => {
    if (!activeTeams || !game) return []

    const current = dayjs()
    const gameStartMs = game.start ?? startTime.valueOf()
    const gameEndMs = game.end ?? endTime.valueOf()
    const baseLastMs = endTime.diff(current, 's') < 0 ? gameEndMs : Math.max(gameStartMs, current.valueOf())
    const lastMs = Math.max(baseLastMs, maxEventMs)
    const last = dayjs(lastMs)

    const compactItems = (items: TimeLine[]) =>
      items.filter((item, index) => item.score !== (index === 0 ? 0 : items[index - 1].score))

    return [
      {
        type: 'line',
        step: 'end',
        data: [],
        markLine:
          dayjs(effectiveEndMs).diff(dayjs(), 's') < 0
            ? undefined
            : {
                symbol: 'none',
                data: [
                  {
                    xAxis: last.toDate(),
                    lineStyle: {
                      color: colorScheme === 'dark' ? theme.colors.gray[3] : theme.colors.gray[6],
                      width: 2,
                    },
                    label: {
                      textBorderWidth: 0,
                      fontWeight: 500,
                      formatter: (time: any) => dayjs(time.value).format('YYYY-MM-DD HH:mm'),
                    },
                  },
                ],
              },
      } as SeriesOption,
      ...(activeTeams.map((team) => {
        const rawItems = team.items ?? []
        const compacted = compactItems(rawItems)
        const points: [Date, number][] = []

        if (compacted.length === 0 || compacted[0].time > gameStartMs) {
          points.push([dayjs(gameStartMs).toDate(), 0])
        }

        compacted.forEach((pt) => {
          points.push([dayjs(pt.time).toDate(), pt.score])
        })

        const finalScore = rawItems.length > 0 ? rawItems[rawItems.length - 1].score : 0
        const lastPointMs = points.length > 0 ? points[points.length - 1][0].getTime() : 0
        if (lastMs > lastPointMs) {
          points.push([last.toDate(), finalScore])
        }

        return {
          type: 'line',
          step: 'end',
          name: team.name,
          showSymbol: false,
          data: points,
        } satisfies SeriesOption
      }) ?? []),
    ]
  }, [activeTeams, game, endTime, maxEventMs, effectiveEndMs, colorScheme, theme])

  const staticOption: EChartsOption = useMemo(() => {
    const isDark = colorScheme === 'dark'
    const labelColor = isDark ? theme.colors.light[1] : theme.colors.dark[5]
    const lineColor = isDark ? theme.colors.gray[3] : theme.colors.gray[6]
    const backgroundColor = isDark ? theme.colors.gray[6] : theme.colors.light[1]

    return {
      animation: false,
      backgroundColor: 'transparent',
      toolbox: {
        show: true,
        feature: {
          dataZoom: {},
          restore: {},
          saveAsImage: {},
        },
      },
      xAxis: {
        type: 'time',
        min: dayjs(game?.start).toDate(),
        max: dayjs(effectiveEndMs).toDate(),
        splitLine: {
          show: false,
        },
      },
      yAxis: {
        type: 'value',
        name: activeGroup?.label ?? t('game.label.score'),
        nameTextStyle: {
          color: labelColor,
          fontWeight: 'normal',
        },
        boundaryGap: [0, '10%'],
        axisLabel: {
          formatter: (val: number) => `${formatScoreNumber(val)}`,
          color: labelColor,
        },
        max: (value: any) => niceAxisMax(Number(value?.max ?? 0)),
        splitLine: {
          show: true,
          lineStyle: {
            color: [lineColor],
            type: 'dashed',
          },
        },
      },
      tooltip: {
        trigger: 'axis',
        borderWidth: 0,
        textStyle: {
          fontSize: 12,
          color: labelColor,
        },
        backgroundColor: backgroundColor,
        valueFormatter: (value: any) => formatScoreNumber(Number(value)),
      },
      legend: {
        orient: 'horizontal',
        top: 420,
        textStyle: {
          fontSize: 12,
          color: labelColor,
        },
      },
      grid: {
        top: 50,
        left: 70,
        right: 40,
        bottom: 110,
      },
      dataZoom: [
        {
          type: 'inside',
          start: drawStart,
          end: drawEnd,
          xAxisIndex: 0,
          filterMode: 'none',
        },
        {
          type: 'slider',
          start: drawStart,
          end: drawEnd,
          xAxisIndex: 0,
          showDetail: false,
          bottom: 60,
          height: 20,
        },
        {
          type: 'inside',
          start: 0,
          end: 100,
          yAxisIndex: 0,
          filterMode: 'none',
        },
        {
          type: 'slider',
          start: 0,
          end: 100,
          yAxisIndex: 0,
          showDetail: false,
          right: 10,
          width: 20,
        },
      ],
    } satisfies EChartsOption
  }, [t, game?.start, effectiveEndMs, activeGroup?.label, colorScheme, theme, drawStart, drawEnd])

  const option = useMemo<EChartsOption>(
    () => ({
      ...staticOption,
      series: chartData,
    }),
    [staticOption, chartData]
  )

  const timelineCaption =
    activeGroup?.key === 'total'
      ? scoreboard?.totalScoreMode === 'CustomFormula'
        ? '注：总分曲线按当前统计基准实时回放'
        : (scoreboard?.scoreComponents ?? []).some((c) => c.includedInTotal && c.formulaMode === 'MaxNormalized')
          ? '注：综合总分曲线按当前全场最高分（R_max）实时折算回放'
          : ' '
      : ' '

  return (
    <Stack gap={4} w="100%">
      {timelineGroups.length > 1 && (
        <Group justify="space-between" align="center" px="xs">
          <Text size="xs" c="dimmed">
            {timelineCaption}
          </Text>
          <Group gap="xs" align="center">
            <Text size="xs" c="dimmed">
              曲线维度
            </Text>
            <Select
              size="xs"
              w={210}
              allowDeselect={false}
              value={activeGroup?.key ?? null}
              onChange={(val) => {
                if (val) {
                  setUserPickedKey(true)
                  setSelectedTimelineKey(val)
                }
              }}
              data={timelineGroups.map((g) => ({ value: g.key, label: g.label }))}
            />
          </Group>
        </Group>
      )}
      <EchartsContainer
        option={option}
        opts={{
          renderer: 'canvas',
          locale,
          useDirtyRect: true,
        }}
        style={{
          width: '100%',
          height: '460px',
          display: 'flex',
        }}
      />
    </Stack>
  )
}
