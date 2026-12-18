import { FC } from 'react'
import { useParams } from 'react-router'
import { ScoreAuditPanel } from '@Components/admin/ScoreAuditPanel'
import { WithGameEditTab } from '@Components/admin/WithGameEditTab'

const ScoreLedger: FC = () => {
  const { id } = useParams()
  const gameId = Number(id)

  return (
    <WithGameEditTab>
      <ScoreAuditPanel gameId={gameId} readOnly={false} />
    </WithGameEditTab>
  )
}

export default ScoreLedger
