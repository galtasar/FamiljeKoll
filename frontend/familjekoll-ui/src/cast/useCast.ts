import { useEffect, useState } from 'react'
import { api } from '../api'
import { CAST_NAMESPACE, type AuthMessage } from './protocol'

// Minimal typing of the parts of the Cast Web Sender SDK that we use.
type CastEventHandler = (e: { castState?: string; sessionState?: string }) => void
interface CastSession {
  sendMessage(namespace: string, message: AuthMessage): Promise<unknown>
}
interface CastContext {
  setOptions(options: { receiverApplicationId: string; autoJoinPolicy: string }): void
  addEventListener(type: string, handler: CastEventHandler): void
  removeEventListener(type: string, handler: CastEventHandler): void
  getCastState(): string
  getCurrentSession(): CastSession | null
  requestSession(): Promise<unknown>
}
interface SenderSdk {
  framework: {
    CastContext: { getInstance(): CastContext }
    CastContextEventType: { CAST_STATE_CHANGED: string; SESSION_STATE_CHANGED: string }
    CastState: { NO_DEVICES_AVAILABLE: string; CONNECTED: string }
    SessionState: { SESSION_STARTED: string; SESSION_RESUMED: string }
  }
}
type CastWindow = Window & {
  cast?: SenderSdk
  chrome?: { cast?: { AutoJoinPolicy: { ORIGIN_SCOPED: string } } }
  __onGCastApiAvailable?: (available: boolean) => void
}

export type CastAvailability = 'unavailable' | 'available' | 'connected'

const SDK_URL = 'https://www.gstatic.com/cv/js/sender/v1/cast_sender.js?loadCastFramework=1'

let sdkPromise: Promise<SenderSdk | null> | null = null

// Loads the sender SDK once. It only works in Chrome (desktop/Android); elsewhere it resolves to null.
function loadSdk(): Promise<SenderSdk | null> {
  sdkPromise ??= new Promise((resolve) => {
    const w = window as CastWindow
    w.__onGCastApiAvailable = (available) => resolve(available && w.cast ? w.cast : null)
    const script = document.createElement('script')
    script.src = SDK_URL
    script.async = true
    script.onerror = () => resolve(null)
    document.head.appendChild(script)
  })
  return sdkPromise
}

let configuredFor: string | null = null

function configure(sdk: SenderSdk, appId: string) {
  if (configuredFor === appId) return
  configuredFor = appId
  const w = window as CastWindow
  const ctx = sdk.framework.CastContext.getInstance()
  ctx.setOptions({ receiverApplicationId: appId, autoJoinPolicy: w.chrome?.cast?.AutoJoinPolicy.ORIGIN_SCOPED ?? 'origin_scoped' })
  // Whenever a session starts (or the page reconnects to one), hand the display a fresh token.
  ctx.addEventListener(sdk.framework.CastContextEventType.SESSION_STATE_CHANGED, async (e) => {
    const { SESSION_STARTED, SESSION_RESUMED } = sdk.framework.SessionState
    if (e.sessionState !== SESSION_STARTED && e.sessionState !== SESSION_RESUMED) return
    const session = ctx.getCurrentSession()
    if (!session) return
    try {
      const { token } = await api.castToken()
      await session.sendMessage(CAST_NAMESPACE, { type: 'auth', token })
    } catch (err) {
      console.error('Kunde inte skicka inloggning till skärmen', err)
    }
  })
}

export function useCast(appId: string | null | undefined) {
  const [sdk, setSdk] = useState<SenderSdk | null>(null)
  const [availability, setAvailability] = useState<CastAvailability>('unavailable')

  useEffect(() => {
    if (!appId) return
    let active = true
    let cleanup = () => {}
    void loadSdk().then((s) => {
      if (!active || !s) return
      configure(s, appId)
      const ctx = s.framework.CastContext.getInstance()
      const map = (state: string): CastAvailability =>
        state === s.framework.CastState.NO_DEVICES_AVAILABLE ? 'unavailable'
          : state === s.framework.CastState.CONNECTED ? 'connected' : 'available'
      setSdk(s)
      setAvailability(map(ctx.getCastState()))
      const onChange: CastEventHandler = (e) => { if (e.castState) setAvailability(map(e.castState)) }
      ctx.addEventListener(s.framework.CastContextEventType.CAST_STATE_CHANGED, onChange)
      cleanup = () => ctx.removeEventListener(s.framework.CastContextEventType.CAST_STATE_CHANGED, onChange)
    })
    return () => { active = false; cleanup() }
  }, [appId])

  // Opens Chrome's device picker (also used to stop casting). Cancelling rejects; that is fine.
  const open = () => { sdk?.framework.CastContext.getInstance().requestSession().catch(() => {}) }

  return { availability, open }
}
