import { createContext, type ReactNode, useCallback, useContext, useEffect, useState } from 'react'
import { client } from './api'
import type { components } from './api.generated'
import {
  browser,
  isSignOutReason,
  onOtherTab,
  sessionEndedHeader,
  setCsrfToken,
  signIn,
  signOut,
  tellOtherTabs,
} from './auth'
import { forgetUnsaved } from './unsaved'

export type BrowserSession = components['schemas']['BrowserSessionResponse']

export interface SessionState {
  status: 'loading' | 'signed-in' | 'signed-out' | 'unavailable'
  session: BrowserSession | null
  scopes: string[]
  displayName: string
  signIn: () => void
  signOut: () => void
  reload: () => Promise<void>
}

const SessionContext = createContext<SessionState | null>(null)

export function SessionProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<SessionState['status']>('loading')
  const [session, setSession] = useState<BrowserSession | null>(null)

  const reload = useCallback(async () => {
    try {
      const { data, response } = await client.GET('/api/auth/session')
      if (response.ok && data) {
        setCsrfToken(data.csrfToken)
        setSession(data)
        setStatus('signed-in')
        tellOtherTabs(data.subject ?? null)
      } else {
        setCsrfToken(null)
        setSession(null)
        const ended = response.headers.get(sessionEndedHeader)
        if (isSignOutReason(ended)) void signOut(ended)
        else setStatus(response.status === 401 ? 'signed-out' : 'unavailable')
      }
    } catch {
      setStatus('unavailable')
    }
  }, [])

  useEffect(() => {
    void reload()
  }, [reload])

  // Another tab signed this person out, or somebody else in: everything here is taken off the screen and out of memory.
  const subject = status === 'signed-in' ? (session?.subject ?? null) : undefined
  useEffect(() => {
    if (subject === undefined) return
    return onOtherTab((now) => {
      if (now === subject) return
      forgetUnsaved()
      setCsrfToken(null)
      setSession(null)
      setStatus('loading')
      browser.go(now === null ? '/signed-out?reason=signed-out' : '/')
    })
  }, [subject])

  const value: SessionState = {
    status,
    session,
    scopes: (session?.scope ?? '').split(' ').filter(Boolean),
    displayName: session?.displayName || session?.subject || 'You',
    signIn: () => signIn(),
    signOut: () => void signOut(),
    reload,
  }
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>
}

export function useSession(): SessionState {
  const value = useContext(SessionContext)
  if (!value) throw new Error('useSession is used outside SessionProvider')
  return value
}
