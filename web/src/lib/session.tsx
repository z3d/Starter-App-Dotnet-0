import { createContext, type ReactNode, useCallback, useContext, useEffect, useState } from 'react'
import { client } from './api'
import { browser, isSignOutReason, sessionEndedHeader, setCsrfToken, signIn, signOut } from './auth'
import type { components } from './api.generated'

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

  // Somebody else may have signed in, or this person out, in another tab, and Back may bring a page from before a sign-out: what the last
  // person was shown is in this page's memory, so the page starts again.
  const who = session ? `${session.tenantId}/${session.subject}` : null
  useEffect(() => {
    if (!who) return
    const check = async () => {
      if (document.visibilityState !== 'visible') return
      try {
        const { data, response } = await client.GET('/api/auth/session')
        const now = data ? `${data.tenantId}/${data.subject}` : null
        if (response.status === 401 || (now && now !== who)) browser.reload()
      } catch {
        // No answer says nothing about who is signed in.
      }
    }
    const restored = (event: PageTransitionEvent) => {
      if (event.persisted) browser.reload()
    }
    const looked = () => void check()
    document.addEventListener('visibilitychange', looked)
    window.addEventListener('pageshow', restored)
    return () => {
      document.removeEventListener('visibilitychange', looked)
      window.removeEventListener('pageshow', restored)
    }
  }, [who])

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
