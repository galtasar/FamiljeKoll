import { useEffect, useRef, useState } from 'react'
import { Alert, Button, CircularProgress, IconButton, LinearProgress } from '@mui/material'
import ChevronLeftRoundedIcon from '@mui/icons-material/ChevronLeftRounded'
import ChevronRightRoundedIcon from '@mui/icons-material/ChevronRightRounded'
import dayjs from 'dayjs'
import { Box, Stack, Typography } from '../ui'
import { useRange } from '../hooks'
import { ActivityCard } from '../ActivityCard'
import { ISO } from '../dates'

const VISIBLE_DAYS = 3
const BACK_TO_TODAY_MS = 60_000

// Re-render every minute so "today" follows the clock on an always-on display.
function useNow() {
  const [now, setNow] = useState(() => dayjs())
  useEffect(() => {
    const id = setInterval(() => setNow(dayjs()), 60_000)
    return () => clearInterval(id)
  }, [])
  return now
}

// Nest Hub (1024×600). Tap-only: horizontal swipes are the Hub's own "back" gesture and end the cast.
export function CastWeek() {
  const now = useNow()
  const t = now.format(ISO)
  const [offset, setOffset] = useState(0) // days from today

  // Go back to today after a while without touch.
  const idle = useRef<ReturnType<typeof setTimeout>>(undefined)
  const step = (delta: number | null) => {
    setOffset((o) => (delta === null ? 0 : o + delta))
    clearTimeout(idle.current)
    idle.current = setTimeout(() => setOffset(0), BACK_TO_TODAY_MS)
  }
  useEffect(() => () => clearTimeout(idle.current), [])

  const first = now.startOf('day').add(offset, 'day')
  const days = Array.from({ length: VISIBLE_DAYS }, (_, i) => first.add(i, 'day'))
  const q = useRange(first.format(ISO), first.add(VISIBLE_DAYS - 1, 'day').format(ISO))
  const list = q.data ?? []

  return (
    <Stack spacing={1.25} sx={{ height: '100dvh', p: 1.5, boxSizing: 'border-box' }}>
      <Stack direction="row" alignItems="center" spacing={1.5} sx={{ pl: 0.5 }}>
        <Box>
          <Typography variant="h4" sx={{ lineHeight: 1.1, fontWeight: 700 }}>Vecka {first.isoWeek()}</Typography>
          <Typography sx={{ fontSize: 18, color: 'text.secondary', '&::first-letter': { textTransform: 'uppercase' } }}>
            {now.format('dddd D MMMM')}
          </Typography>
        </Box>
        <Box flex={1} />
        {q.isFetching && <CircularProgress size={18} />}
        <IconButton aria-label="Föregående dag" onClick={() => step(-1)} sx={{ width: 56, height: 56, bgcolor: 'background.paper', boxShadow: 1 }}>
          <ChevronLeftRoundedIcon fontSize="large" />
        </IconButton>
        <Button variant={offset === 0 ? 'contained' : 'outlined'} onClick={() => step(null)} sx={{ minHeight: 56, px: 3.5, fontSize: 18 }}>
          Idag
        </Button>
        <IconButton aria-label="Nästa dag" onClick={() => step(1)} sx={{ width: 56, height: 56, bgcolor: 'background.paper', boxShadow: 1 }}>
          <ChevronRightRoundedIcon fontSize="large" />
        </IconButton>
      </Stack>
      {q.error && <Alert severity="error">Kunde inte hämta aktiviteter.</Alert>}
      <Box display="grid" gap={1.25} gridTemplateColumns={`repeat(${VISIBLE_DAYS}, minmax(0, 1fr))`} sx={{ flex: 1, minHeight: 0 }}>
        {days.map((d) => {
          const iso = d.format(ISO)
          const isToday = iso === t
          const items = list.filter((a) => a.date === iso).sort((a, b) => Number(a.isDone) - Number(b.isDone) || a.title.localeCompare(b.title, 'sv'))
          const done = items.filter((a) => a.isDone).length
          return (
            <Box
              key={iso}
              sx={{
                display: 'flex', flexDirection: 'column', minHeight: 0, borderRadius: '16px', overflow: 'hidden',
                bgcolor: 'background.paper', border: isToday ? '2px solid' : '1px solid',
                borderColor: isToday ? 'secondary.main' : 'divider', boxShadow: isToday ? 3 : 0,
              }}
            >
              <Box sx={{ bgcolor: isToday ? 'secondary.main' : 'background.default', color: isToday ? 'secondary.contrastText' : 'text.primary', px: 1.5, pt: 1, pb: 1.25 }}>
                <Stack direction="row" alignItems="center" spacing={1}>
                  <Typography sx={{ fontSize: 24, fontWeight: 700, textTransform: 'capitalize', flex: 1, minWidth: 0 }}>
                    {d.format('dddd')}
                  </Typography>
                  {isToday && (
                    <Box sx={{ bgcolor: 'secondary.contrastText', color: 'secondary.main', fontSize: 14, fontWeight: 700, px: 1, py: 0.25, borderRadius: '8px' }}>
                      Idag
                    </Box>
                  )}
                </Stack>
                <Typography sx={{ fontSize: 16, color: isToday ? 'inherit' : 'text.secondary', opacity: isToday ? 0.85 : 1 }}>
                  {d.format('D MMMM')}{items.length > 0 ? ` · ${done} av ${items.length} klara` : ''}
                </Typography>
                {items.length > 0 && (
                  <LinearProgress
                    variant="determinate"
                    value={(done / items.length) * 100}
                    color={isToday ? 'inherit' : 'secondary'}
                    sx={{ mt: 0.75, height: 6, borderRadius: 3, bgcolor: isToday ? 'rgba(255,255,255,.3)' : 'divider' }}
                  />
                )}
              </Box>
              <Stack spacing={1} sx={{ p: 1, flex: 1, minHeight: 0, overflowY: 'auto' }}>
                {items.length === 0 && (
                  <Typography sx={{ fontSize: 18, color: 'text.secondary', textAlign: 'center', pt: 3 }}>Inget planerat 🌤️</Typography>
                )}
                {items.map((a) => <ActivityCard key={a.id} activity={a} compact touchOnly />)}
              </Stack>
            </Box>
          )
        })}
      </Box>
    </Stack>
  )
}

