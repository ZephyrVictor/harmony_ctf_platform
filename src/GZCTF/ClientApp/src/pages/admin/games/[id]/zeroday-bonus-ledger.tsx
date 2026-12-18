import { Badge, Card, Code, Group, Pagination, SimpleGrid, Table, Text } from '@mantine/core'
import { FC, useCallback, useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useParams } from 'react-router'
import { WithGameEditTab } from '@Components/admin/WithGameEditTab'
import { showErrorMsg } from '@Utils/Shared'
import {
  formatScoreNumber,
  formatSignedScore,
  getZeroDayBonusStats,
  listScoreAdjustments,
  ScoreAdjustmentDto,
  ZeroDayBonusStats,
  ZeroDaySeverity,
} from '@Utils/AdminScoreApi'

const ZeroDayBonusLedger: FC = () => {
  const { t } = useTranslation()
  const { id } = useParams()
  const gameId = Number(id)

  const [items, setItems] = useState<ScoreAdjustmentDto[]>([])
  const [total, setTotal] = useState(0)
  const [page, setPage] = useState(1)
  const [pageSize] = useState(20)
  const [loading, setLoading] = useState(false)
  const [stats, setStats] = useState<ZeroDayBonusStats>({
    totalScore: 0,
    critical: 0,
    high: 0,
    medium: 0,
    low: 0,
    manualCount: 0,
  })

  const load = useCallback(async () => {
    setLoading(true)
    try {
      const res = await listScoreAdjustments(gameId, {
        page,
        pageSize,
        zeroDayOnly: true,
        includeVoided: false,
      })
      setItems(res.data)
      setTotal(res.total)
      setStats(await getZeroDayBonusStats(gameId))
    } catch (e) {
      showErrorMsg(e, t)
    } finally {
      setLoading(false)
    }
  }, [gameId, page, pageSize, t])

  useEffect(() => {
    load()
  }, [load])

  const StatCard = ({ label, value, color }: { label: string; value: string | number; color?: string }) => (
    <Card withBorder p="sm" bg={color ? `${color}.0` : undefined}>
      <Text size="xs" c="dimmed">
        {label}
      </Text>
      <Text size="xl" fw={700} c={color}>
        {value}
      </Text>
    </Card>
  )

  const severityColor = (severity: ZeroDaySeverity) => {
    switch (severity) {
      case 'Critical':
        return 'red'
      case 'High':
        return 'orange'
      case 'Medium':
        return 'yellow'
      case 'Low':
        return 'blue'
    }
  }

  return (
    <WithGameEditTab>
      <Card withBorder p="lg">
        <SimpleGrid cols={{ base: 2, md: 6 }} mb="md">
          <StatCard label={t('admin.zeroday_bonus.total_score')} value={formatScoreNumber(stats.totalScore)} color="green" />
          <StatCard label={t('admin.zeroday_bonus.critical')} value={stats.critical} color="red" />
          <StatCard label={t('admin.zeroday_bonus.high')} value={stats.high} color="orange" />
          <StatCard label={t('admin.zeroday_bonus.medium')} value={stats.medium} color="yellow" />
          <StatCard label={t('admin.zeroday_bonus.low')} value={stats.low} color="blue" />
          <StatCard label="直接录分/扣分" value={stats.manualCount} color="gray" />
        </SimpleGrid>

        <Table striped highlightOnHover>
          <Table.Thead>
            <Table.Tr>
              <Table.Th>{t('admin.score_ledger.time')}</Table.Th>
              <Table.Th>{t('admin.score_ledger.team')}</Table.Th>
              <Table.Th>评分项</Table.Th>
              <Table.Th>{t('admin.score_ledger.delta')}</Table.Th>
              <Table.Th>{t('admin.zeroday_bonus.cve_severity')}</Table.Th>
              <Table.Th>{t('admin.score_ledger.reason')}</Table.Th>
            </Table.Tr>
          </Table.Thead>
          <Table.Tbody>
            {items.length === 0 && !loading && (
              <Table.Tr>
                <Table.Td colSpan={6} align="center" style={{ opacity: 0.6 }}>
                  {t('admin.zeroday_bonus.empty')}
                </Table.Td>
              </Table.Tr>
            )}
            {items.map((a) => (
              <Table.Tr key={a.id}>
                <Table.Td>{new Date(a.createdAt).toLocaleString()}</Table.Td>
                <Table.Td>
                  <Text size="sm" fw={500}>{a.teamName}</Text>
                  <Code fz="xs">#{a.teamId}</Code>
                </Table.Td>
                <Table.Td>
                  <Badge size="sm" variant="light" color="grape">{a.componentName}</Badge>
                </Table.Td>
                <Table.Td>
                  <Text c={a.delta > 0 ? 'green' : 'red'} fw={700} ff="monospace">
                    {formatSignedScore(a.delta)}
                  </Text>
                </Table.Td>
                <Table.Td>
                  <Group gap={4}>
                    {a.zeroDaySeverity ? (
                      <Badge size="sm" variant="light" color={severityColor(a.zeroDaySeverity)}>
                        {a.zeroDaySeverity}
                      </Badge>
                    ) : (
                      <Badge size="sm" variant="outline" color="gray">
                        直接录入
                      </Badge>
                    )}
                    {(a.relatedInfo ?? '')
                      .split(/[,;]/)
                      .map((s) => s.trim())
                      .filter(Boolean)
                      .map((s) => (
                        <Badge key={s} size="sm" variant="light">
                          {s}
                        </Badge>
                      ))}
                  </Group>
                </Table.Td>
                <Table.Td>{a.reason}</Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>

        <Group justify="center" mt="md">
          <Pagination total={Math.max(1, Math.ceil(total / pageSize))} value={page} onChange={setPage} />
        </Group>
      </Card>
    </WithGameEditTab>
  )
}

export default ZeroDayBonusLedger
