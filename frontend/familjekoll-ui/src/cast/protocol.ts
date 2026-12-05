// Shared between the sender (the regular app) and the receiver (cast.html on the Nest Hub).
export const CAST_NAMESPACE = 'urn:x-cast:se.familjekoll'

export interface AuthMessage {
  type: 'auth'
  token: string
}

export const isAuthMessage = (data: unknown): data is AuthMessage =>
  typeof data === 'object' && data !== null &&
  (data as AuthMessage).type === 'auth' && typeof (data as AuthMessage).token === 'string'
