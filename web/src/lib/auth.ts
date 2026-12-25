// The browser holds no token: the API signs the person in, keeps the tokens and gives this tab a cookie it cannot read.
// What the tab keeps is the session's CSRF token, in memory only, which every change sends back.

// The sample's resource scopes; a derived project replaces them with its modules' scopes.
export const resourceScopes = [
  'products:read',
  'products:write',
  'customers:read',
  'customers:write',
  'orders:read',
  'orders:write',
  'settings:read',
  'settings:write',
  'assistant:use',
] as const

export const csrfHeader = 'X-CSRF-Token'
export const sessionEndedHeader = 'X-Session-Ended'
export type SignOutReason = 'signed-out' | 'idle' | 'expired'

let csrf: string | undefined
let shownTo: string | undefined

export function csrfToken(): string | undefined {
  return csrf
}

export function setCsrfToken(token: string | null | undefined): void {
  csrf = token ?? undefined
}

// A seam so tests can watch the navigation; jsdom cannot replace window.location.assign.
export const browser = {
  go: (url: string) => window.location.assign(url),
  reload: () => window.location.reload(),
}

function here(): string {
  return window.location.pathname + window.location.search
}

// One person in two organisations is two readers: what was read for one is not shown to the other, or changed by them.
export const whose = (session: { tenantId?: string | null; subject?: string | null }) =>
  `${session.tenantId ?? ''}/${session.subject ?? ''}`

// Whose records this page is showing.
export function setShownTo(who: string | null): void {
  shownTo = who ?? undefined
}

// With several issuers the person picks one; it is remembered for this tab, so signing in again or stepping up goes back to it.
const issuerKey = 'starterapp.issuer'

export function rememberedIssuer(): string | undefined {
  return window.sessionStorage.getItem(issuerKey) ?? undefined
}

export function signIn(returnTo: string = here(), extra: Record<string, string> = {}, chosenIssuer?: string): void {
  if (chosenIssuer) window.sessionStorage.setItem(issuerKey, chosenIssuer)
  const issuer = chosenIssuer ?? rememberedIssuer()
  const query = new URLSearchParams({ returnTo, ...extra, ...(issuer ? { issuer } : {}) })
  browser.go(`/api/auth/login?${query.toString()}`)
}

// The session is gone (a 401): sign in again, back to the same page.
export function signInAgain(): void {
  // A session the API keeps refusing (wrong audience, clock skew) would otherwise loop through the provider's live session forever.
  const last = Number(window.sessionStorage.getItem('starterapp.signInAgainAt'))
  if (last && Date.now() - last < 30_000) return
  window.sessionStorage.setItem('starterapp.signInAgainAt', String(Date.now()))
  signIn()
}

// Sign in again asking for exactly these scopes, so the API's answer shows what the token decides.
export function signInWithScopes(scopes: readonly string[]): void {
  signIn(here(), { scope: `openid ${scopes.join(' ')}`.trim() })
}

// The API's step-up challenge (RFC 9470, a 403 with insufficient_user_authentication) names the
// authentication level it wants; sign in again at that level rather than showing a dead end.
export function isStepUp(challenge: string | null): challenge is string {
  return !!challenge && challenge.includes('insufficient_user_authentication')
}

export function stepUp(challenge: string | null): boolean {
  if (!isStepUp(challenge)) return false
  const acr = /acr_values="([^"]+)"/.exec(challenge)?.[1]
  signIn(here(), acr ? { acr_values: acr } : {})
  return true
}

// Another tab's sign-in or step-up gives the session a new CSRF token; this asks the API for the current one. When the session is now
// somebody else's, their token is not taken: what this page's person asked for would be done in the other's name.
export async function currentSession(): Promise<'signed-in' | 'signed-out' | 'somebody-else' | 'unknown'> {
  const response = await fetch('/api/auth/session', { headers: { Accept: 'application/json' } })
  if (response.status === 401) return 'signed-out'
  if (!response.ok) return 'unknown'
  const session = (await response.json()) as {
    csrfToken?: string | null
    subject?: string | null
    tenantId?: string | null
  }
  if (shownTo !== undefined && whose(session) !== shownTo) return 'somebody-else'
  setCsrfToken(session.csrfToken)
  return 'signed-in'
}

// Who is signed in, and for which organisation, told to this browser's other tabs: null when nobody is. A tab left open would otherwise go on showing one
// person's records to the next.
const people = typeof BroadcastChannel === 'undefined' ? undefined : new BroadcastChannel('starterapp.person')

export function tellOtherTabs(who: string | null): void {
  people?.postMessage({ who })
}

export function onOtherTab(heard: (who: string | null) => void): () => void {
  const listen = (event: MessageEvent<{ who: string | null }>) => heard(event.data.who)
  people?.addEventListener('message', listen)
  return () => people?.removeEventListener('message', listen)
}

export const signOutFailedReason = 'sign-out-failed'

function postLogout(reason: SignOutReason): Promise<Response> {
  return fetch('/api/auth/logout', {
    method: 'POST',
    headers: {
      Accept: 'application/json',
      [csrfHeader]: csrf ?? '',
      'Content-Type': 'application/x-www-form-urlencoded',
    },
    body: new URLSearchParams({ reason }),
  })
}

async function endSession(reason: SignOutReason): Promise<string | undefined> {
  const signedOut = `/signed-out?reason=${reason}`
  const first = await postLogout(reason).catch(() => undefined)
  if (first?.ok) return ((await first.json()) as { location?: string }).location ?? signedOut
  const session = await currentSession()
  if (session === 'signed-out' || session === 'somebody-else') return signedOut
  if (session !== 'signed-in') return undefined
  const second = await postLogout(reason)
  return second.ok ? (((await second.json()) as { location?: string }).location ?? signedOut) : undefined
}

let signingOut = false

// A fetch, then a navigation: a form post the API redirected to the provider would be blocked by the page's form-action 'self'.
export async function signOut(reason: SignOutReason = 'signed-out'): Promise<void> {
  if (signingOut) return
  signingOut = true
  try {
    const location = await endSession(reason).catch(() => undefined)
    if (location) {
      setCsrfToken(null)
      tellOtherTabs(null)
    }
    browser.go(location ?? `/signed-out?reason=${signOutFailedReason}`)
  } finally {
    signingOut = false
  }
}

export function isSignOutReason(value: string | null): value is SignOutReason {
  return value === 'signed-out' || value === 'idle' || value === 'expired'
}
