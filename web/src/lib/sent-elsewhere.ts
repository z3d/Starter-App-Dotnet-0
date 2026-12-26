import { csrfToken } from './auth'

// A change whose answer was lost, for the other tabs and for this page loaded again: they send the same key. What was asked is kept as a digest
// that is keyed with this session's token, which the API gives and only memory holds, so storage says neither what was asked nor of whom, and
// no guess can be tried against it. A browser without either (a page not on https) goes without.
export interface Lost {
  key: string
  at: number
}

const prefix = 'sent-once:'
const aDay = 24 * 60 * 60 * 1000

async function digest(text: string): Promise<string | null> {
  const secret = csrfToken()
  if (!secret || !globalThis.crypto?.subtle) return null
  const bytes = new TextEncoder()
  const key = await crypto.subtle.importKey('raw', bytes.encode(secret), { name: 'HMAC', hash: 'SHA-256' }, false, [
    'sign',
  ])
  return [...new Uint8Array(await crypto.subtle.sign('HMAC', key, bytes.encode(text)))]
    .map((byte) => byte.toString(16).padStart(2, '0'))
    .join('')
}

// Storage that is full or forbidden must not stop a payment.
async function quietly<T>(work: () => Promise<T>): Promise<T | null> {
  try {
    return await work()
  } catch {
    return null
  }
}

export const lostElsewhere = (text: string) =>
  quietly(async () => {
    const at = await digest(text)
    const kept = at && localStorage.getItem(prefix + at)
    const lost = kept ? (JSON.parse(kept) as Lost) : null
    return lost && Date.now() - lost.at < aDay ? lost : null
  })

export const tellOthers = (text: string, lost: Lost | null) =>
  quietly(async () => {
    const at = await digest(text)
    if (!at) return
    for (const name of Object.keys(localStorage).filter((name) => name.startsWith(prefix)))
      if (Date.now() - (JSON.parse(localStorage.getItem(name)!) as Lost).at >= aDay) localStorage.removeItem(name)
    if (lost) localStorage.setItem(prefix + at, JSON.stringify(lost))
    else localStorage.removeItem(prefix + at)
  })
