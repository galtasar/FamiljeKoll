import { StrictMode, useEffect, useState } from 'react'
import { createRoot } from 'react-dom/client'
import { QueryCache, QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { CssBaseline, ThemeProvider } from '@mui/material'
import { theme } from '../theme'
import '../dates'
import '../index.css'
import { api, ApiError, setBearerToken } from '../api'
import { FamilyProvider } from '../family'
import { Box, Stack, Typography } from '../ui'
import { CastWeek } from './CastWeek'
import { CAST_NAMESPACE, isAuthMessage } from './protocol'

// Minimal typing of the parts of the Cast Web Receiver SDK (loaded by a script tag in cast.html) that we use.
interface ReceiverContext {
  addCustomMessageListener(namespace: string, listener: (e: { data: unknown }) => void): void
  start(options: Record<string, unknown>): void
}
interface ReceiverSdk {
  framework: {
    CastReceiverContext: { getInstance(): ReceiverContext }
    system: { MessageType: { JSON: string } }
  }
}

type Status = 'waiting' | 'ready' | 'expired'

const REFRESH_EVERY_MS = 60 * 60_000

let onStatus: (s: Status) => void = () => {}

const isAuthError = (e: unknown) => e instanceof ApiError && (e.status === 401 || e.status === 403)

const queryClient = new QueryClient({
  // Poll so changes made on phones show up on the display.
  defaultOptions: { queries: { staleTime: 10_000, refetchInterval: 30_000, retry: (n, e) => !isAuthError(e) && n < 2 } },
  queryCache: new QueryCache({ onError: (e) => { if (isAuthError(e)) onStatus('expired') } }),
})

function acceptToken(token: string) {
  setBearerToken(token)
  onStatus('ready')
  void queryClient.invalidateQueries()
}

let started = false

function startCast() {
  if (started) return
  started = true
  // Opened in a normal browser during local development (auth is disabled there): just show the week.
  if (import.meta.env.DEV && !navigator.userAgent.includes('CrKey')) return onStatus('ready')
  const sdk = (window as unknown as { cast?: ReceiverSdk }).cast
  if (!sdk) return
  const context = sdk.framework.CastReceiverContext.getInstance()
  context.addCustomMessageListener(CAST_NAMESPACE, (e) => {
    if (isAuthMessage(e.data)) acceptToken(e.data.token)
  })
  context.start({
    disableIdleTimeout: true, // keep showing the week after the phone disconnects
    skipPlayersLoad: true,
    customNamespaces: { [CAST_NAMESPACE]: sdk.framework.system.MessageType.JSON },
    uiConfig: { touchScreenOptimizedApp: true },
  })
}

function Message({ title, text }: { title: string; text: string }) {
  return (
    <Box minHeight="100dvh" display="flex" alignItems="center" justifyContent="center" p={3}>
      <Stack spacing={1.5} alignItems="center" textAlign="center">
        <Typography variant="h4">{title}</Typography>
        <Typography color="text.secondary">{text}</Typography>
      </Stack>
    </Box>
  )
}

function Receiver() {
  const [status, setStatus] = useState<Status>('waiting')

  useEffect(() => {
    onStatus = setStatus
    startCast()
  }, [])

  useEffect(() => {
    if (status !== 'ready') return
    const id = setInterval(() => {
      api.refreshCastToken()
        .then((t) => setBearerToken(t.token))
        .catch((e) => { if (isAuthError(e)) setStatus('expired') })
    }, REFRESH_EVERY_MS)
    return () => clearInterval(id)
  }, [status])

  if (status === 'waiting') return <Message title="FamiljeKoll" text="Väntar på anslutning…" />
  if (status === 'expired') return <Message title="FamiljeKoll" text="Anslutningen har gått ut. Casta igen från telefonen." />
  return (
    <FamilyProvider openActivity={noop}>
      <CastWeek />
    </FamilyProvider>
  )
}

const noop = () => {}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <ThemeProvider theme={theme}>
        <CssBaseline />
        <Receiver />
      </ThemeProvider>
    </QueryClientProvider>
  </StrictMode>,
)
