import { renderHook } from '@testing-library/react'
import { afterEach, beforeEach, expect, it } from 'vitest'
import { setCsrfToken } from './auth'
import { NetworkError } from './connection'
import { SentBefore } from './sent-before'
import { useSentOnce } from './sent-once'

beforeEach(() => {
  localStorage.clear()
  setCsrfToken('token-of-this-session')
})
afterEach(() => setCsrfToken(null))

// The answer was lost, the balance has moved, the page asks, and the person presses "Send another". That is a second payment they mean, and
// under the first one's key the API would not make it. sent-once.test.ts holds this without a session, where nothing is stored.
it('sends another under a key of its own, when the person says to, in a session', async () => {
  const once = renderHook(() => useSentOnce('second-look-send-another')).result.current
  const asked = { loan: '1', amount: 400 }
  const keys: string[] = []
  const lose = (key: string) => {
    keys.push(key)
    return Promise.reject(new NetworkError('timeout'))
  }
  const answer = (key: string) => {
    keys.push(key)
    return Promise.resolve('paid')
  }

  await once(asked, lose, 15000).catch(() => undefined)
  const question = await once(asked, answer, 14600).catch((error: unknown) => error)
  expect(question).toBeInstanceOf(SentBefore)
  ;(question as SentBefore).again()
  await once(asked, answer, 14600)

  expect(keys).toHaveLength(2)
  expect(keys[1]).not.toBe(keys[0])
})
