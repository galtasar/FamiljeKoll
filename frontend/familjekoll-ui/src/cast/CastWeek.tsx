import { useCallback, useEffect, useRef, useState } from 'react'
import { Alert, CircularProgress } from '@mui/material'
import dayjs from 'dayjs'
import { Box, Stack, Typography } from '../ui'
import { useRange } from '../hooks'
import { ActivityCard } from '../ActivityCard'
import { ISO, startOfWeek } from '../dates'

const DAYS = 14 // this week and next
const VISIBLE = 3.5 // the half column hints that you can swipe
const GAP_PX = 10
const BACK_TO_TODAY_MS = 60_000

// Re-render every minute so the days and "today" follow the clock on an always-on display.
function useNow() {
  const [now, setNow] = useState(() => dayjs())
  useEffect(() => {
    const id = setInterval(() => setNow(dayjs()), 60_000)
    return () => clearInterval(id)
  }, [])
  return now
}

// Nest Hub (1024×600): wide, swipeable day columns starting at today. Touch a card to mark it done.
export function CastWeek() {
  const now = useNow()
  const start = startOfWeek(now)
  const t = now.format(ISO)
  const todayIndex = now.startOf('day').diff(start, 'day')
  const q = useRange(start.format(ISO), start.add(DAYS - 1, 'day').format(ISO))
  const list = q.data ?? []
  const days = Array.from({ length: DAYS }, (_, i) => start.add(i, 'day'))

  const scroller = useRef<HTMLDivElement>(null)
  const [firstVisible, setFirstVisible] = useState(todayIndex)

  const columnWidth = () => {
    const el = scroller.current
    return el ? (el.clientWidth - GAP_PX * Math.floor(VISIBLE)) / VISIBLE + GAP_PX : 1
  }
  const scrollToToday = useCallback((smooth: boolean) => {
    const el = scroller.current
    if (el) el.scrollTo({ left: todayIndex * columnWidth(), behavior: smooth ? 'smooth' : 'instant' })
  }, [todayIndex])

  // Start at today, and go back there (also when the day changes) after a while without touch.
  useEffect(() => { scrollToToday(false) }, [scrollToToday])
  const idleTimer = useRef<ReturnType<typeof setTimeout>>(undefined)
  const onScroll = () => {
    const el = scroller.current
    if (!el) return
    setFirstVisible(Math.round(el.scrollLeft / columnWidth()))
    clearTimeout(idleTimer.current)
    idleTimer.current = setTimeout(() => scrollToToday(true), BACK_TO_TODAY_MS)
  }
  useEffect(() => () => clearTimeout(idleTimer.current), [])

  const shownWeek = days[Math.min(Math.max(firstVisible, 0), DAYS - 1)]

  return (
    <Stack spacing={1} sx={{ height: '100dvh', p: 1.5, boxSizing: 'border-box' }}>
      <Stack direction="row" alignItems="baseline" spacing={1.5} sx={{ px: 0.5 }}>
        <Typography variant="h5">Vecka {shownWeek.isoWeek()}</Typography>
        <Typography variant="body2" color="text.secondary">{now.format('dddd D MMMM')}</Typography>
        <Box flex={1} />
        {q.isFetching && <CircularProgress size={16} />}
      </Stack>
      {q.error && <Alert severity="error">Kunde inte hämta aktiviteter.</Alert>}
      <Box
        ref={scroller}
        onScroll={onScroll}
        sx={{
          flex: 1, minHeight: 0, display: 'grid', gridAutoFlow: 'column', gap: `${GAP_PX}px`,
          gridAutoColumns: `calc((100% - ${Math.floor(VISIBLE) * GAP_PX}px) / ${VISIBLE})`,
          overflowX: 'auto', overflowY: 'hidden', scrollSnapType: 'x mandatory', overscrollBehaviorX: 'contain',
          scrollbarWidth: 'none', '&::-webkit-scrollbar': { display: 'none' },
        }}
      >
        {days.map((d) => {
          const iso = d.format(ISO)
          const isToday = iso === t
          const items = list.filter((a) => a.date === iso).sort((a, b) => a.title.localeCompare(b.title, 'sv'))
          return (
            <Box
              key={iso}
              sx={{
                scrollSnapAlign: 'start', bgcolor: 'background.paper', borderRadius: '14px', p: 1.25,
                display: 'flex', flexDirection: 'column', gap: 1, minHeight: 0, overflowY: 'auto',
                border: '1px solid', borderColor: isToday ? 'primary.main' : 'divider', boxShadow: isToday ? 2 : 0,
                opacity: iso < t ? 0.7 : 1,
              }}
            >
              <Stack direction="row" alignItems="center" spacing={1}
                sx={{ borderBottom: '1px solid', borderColor: 'divider', pb: 0.75 }}>
                <Box
                  sx={{
                    fontSize: 18, fontWeight: 700, width: 36, height: 36, borderRadius: '50%', display: 'grid', placeItems: 'center', flex: 'none',
                    bgcolor: isToday ? 'primary.main' : 'transparent', color: isToday ? 'primary.contrastText' : 'text.primary',
                  }}
                >
                  {d.date()}
                </Box>
                <Box minWidth={0}>
                  <Typography sx={{ fontSize: 16, fontWeight: 600, lineHeight: 1.2, textTransform: 'capitalize' }}>
                    {isToday ? 'Idag' : d.format('dddd')}
                  </Typography>
                  <Typography sx={{ fontSize: 12, color: 'text.secondary', lineHeight: 1.2 }}>
                    {d.format('D MMM')}{d.isoWeekday() === 1 ? ` · v. ${d.isoWeek()}` : ''}
                  </Typography>
                </Box>
              </Stack>
              {items.length === 0 && (
                <Typography sx={{ fontSize: 14, color: 'text.secondary', textAlign: 'center', pt: 2 }}>Inget planerat</Typography>
              )}
              {items.map((a) => <ActivityCard key={a.id} activity={a} compact touchOnly />)}
            </Box>
          )
        })}
      </Box>
    </Stack>
  )
}
