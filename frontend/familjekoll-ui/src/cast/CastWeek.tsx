import { useEffect, useState } from 'react'
import { Alert, CircularProgress } from '@mui/material'
import dayjs from 'dayjs'
import { Box, Stack, Typography } from '../ui'
import { useRange } from '../hooks'
import { ActivityCard } from '../ActivityCard'
import { ISO, startOfWeek } from '../dates'

// Re-render every minute so the week and "today" follow the clock on an always-on display.
function useNow() {
  const [now, setNow] = useState(() => dayjs())
  useEffect(() => {
    const id = setInterval(() => setNow(dayjs()), 60_000)
    return () => clearInterval(id)
  }, [])
  return now
}

// Fixed current week for the Nest Hub (1024×600 / 1280×800). Touch a card to mark it done.
export function CastWeek() {
  const now = useNow()
  const start = startOfWeek(now)
  const end = start.add(6, 'day')
  const q = useRange(start.format(ISO), end.format(ISO))
  const list = q.data ?? []
  const t = now.format(ISO)
  const days = Array.from({ length: 7 }, (_, i) => start.add(i, 'day'))

  return (
    <Stack spacing={1.5} sx={{ height: '100dvh', p: 2, boxSizing: 'border-box' }}>
      <Stack direction="row" alignItems="baseline" spacing={1.5}>
        <Typography variant="h5">Vecka {start.isoWeek()}</Typography>
        <Typography variant="body2" color="text.secondary">{start.format('D MMM')} – {end.format('D MMM YYYY')}</Typography>
        <Box flex={1} />
        {q.isFetching && <CircularProgress size={16} />}
      </Stack>
      {q.error && <Alert severity="error">Kunde inte hämta aktiviteter.</Alert>}
      <Box display="grid" gap={1} gridTemplateColumns="repeat(7, minmax(0, 1fr))" sx={{ flex: 1, minHeight: 0 }}>
        {days.map((d) => {
          const iso = d.format(ISO)
          const isToday = iso === t
          const items = list.filter((a) => a.date === iso).sort((a, b) => a.title.localeCompare(b.title, 'sv'))
          return (
            <Box
              key={iso}
              sx={{
                bgcolor: 'background.paper', borderRadius: '12px', p: 1, display: 'flex', flexDirection: 'column', gap: 0.75,
                minHeight: 0, overflowY: 'auto', border: '1px solid', borderColor: isToday ? 'primary.main' : 'divider',
              }}
            >
              <Stack direction="row" justifyContent="space-between" alignItems="center"
                sx={{ borderBottom: '1px solid', borderColor: 'divider', pb: 0.5 }}>
                <Typography sx={{ fontSize: 13, fontWeight: 600, textTransform: 'uppercase', letterSpacing: '.06em', color: 'text.secondary' }}>
                  {d.format('ddd')}
                </Typography>
                <Box
                  sx={{
                    fontSize: 16, fontWeight: 600, width: 30, height: 30, borderRadius: '50%', display: 'grid', placeItems: 'center',
                    bgcolor: isToday ? 'primary.main' : 'transparent', color: isToday ? 'primary.contrastText' : 'text.primary',
                  }}
                >
                  {d.date()}
                </Box>
              </Stack>
              {items.map((a) => <ActivityCard key={a.id} activity={a} compact touchOnly />)}
            </Box>
          )
        })}
      </Box>
    </Stack>
  )
}
