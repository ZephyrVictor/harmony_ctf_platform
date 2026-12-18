import { FC } from 'react'
import { useParams } from 'react-router'
import { WithGameMonitor } from '@Components/WithGameMonitor'
import { ScoreAuditPanel } from '@Components/admin/ScoreAuditPanel'

const MonitorScoreAudit: FC = () => {
  const { id } = useParams()
  const gameId = Number(id)

  return (
    <WithGameMonitor>
      <ScoreAuditPanel gameId={gameId} readOnly={true} />
    </WithGameMonitor>
  )
}

export default MonitorScoreAudit
