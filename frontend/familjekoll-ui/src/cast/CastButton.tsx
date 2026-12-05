import { useQuery } from '@tanstack/react-query'
import { IconButton, Tooltip } from '@mui/material'
import CastRoundedIcon from '@mui/icons-material/CastRounded'
import CastConnectedRoundedIcon from '@mui/icons-material/CastConnectedRounded'
import { api } from '../api'
import { useCast } from './useCast'

// Shown only when Cast is configured and a Cast device is found (Chrome on computer/Android).
export function CastButton() {
  const config = useQuery({ queryKey: ['public-config'], queryFn: api.publicConfig, staleTime: Infinity })
  const { availability, open } = useCast(config.data?.castAppId)
  if (availability === 'unavailable') return null
  const connected = availability === 'connected'
  return (
    <Tooltip title={connected ? 'Visas på skärmen' : 'Visa veckan på skärm'}>
      <IconButton onClick={open} aria-label={connected ? 'Hantera castning' : 'Casta veckan till skärm'} color={connected ? 'secondary' : 'default'}>
        {connected ? <CastConnectedRoundedIcon /> : <CastRoundedIcon />}
      </IconButton>
    </Tooltip>
  )
}
