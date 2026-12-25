import { createContext, type ReactNode, useCallback, useContext, useEffect, useLayoutEffect, useState } from 'react'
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

// One person in two organisations is two readers: what was read for one is not shown to the other.
const whose = (session: BrowserSession) => `${session.tenantId ?? ''}/${session.subject ?? ''}`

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
        tellOtherTabs(whose(data))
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

  // Somebody else signed in, or this person out: in another tab, while this one slept, or before Back brought it from the browser's memory.
  // Everything here is taken off the screen and out of memory, and what was typed is not asked about: the next person is at the screen.
  // It listens before the screen is painted, so there is no moment when a record shows and a sign-out goes unheard.
  const who = status === 'signed-in' && session ? whose(session) : undefined
  useLayoutEffect(() => {
    if (who === undefined) return
    const empty = () => {
      forgetUnsaved()
      setCsrfToken(null)
      setSession(null)
      setStatus('loading')
    }
    const heard = (now: string | null, reason: string = 'signed-out') => {
      if (now === who) return
      empty()
      browser.go(now === null ? `/signed-out?reason=${reason}` : '/')
    }
    const looked = async () => {
      if (document.visibilityState !== 'visible') return
      try {
        const { data, response } = await client.GET('/api/auth/session')
        if (data) heard(whose(data))
        else if (response.status === 401) heard(null, response.headers.get(sessionEndedHeader) ?? undefined)
      } catch {
        // No answer says nothing about who is signed in.
      }
    }
    const look = () => void looked()
    const restored = (event: PageTransitionEvent) => {
      if (!event.persisted) return
      empty()
      browser.reload()
    }
    const deaf = onOtherTab(heard)
    document.addEventListener('visibilitychange', look)
    window.addEventListener('pageshow', restored)
    return () => {
      deaf()
      document.removeEventListener('visibilitychange', look)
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
