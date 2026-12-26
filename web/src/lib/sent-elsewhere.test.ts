import { renderHook } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'

// A tab, or the page loaded again: the module anew, with nothing in memory but the session it reads from the API.
async function tab(token: string | null = 'token-of-this-session') {
  vi.resetModules()
  const { setCsrfToken } = await import('./auth')
  setCsrfToken(token)
  const { useSentOnce } = await import('./sent-once')
  const once = renderHook(() => useSentOnce('pay')).result.current
  const press = (asked: unknown, answer: () => Promise<unknown>) => {
    let sent = ''
    return once(asked, (key) => {
      sent = key
      return answer()
    }).then(
      () => sent,
      () => sent,
    )
  }
  return {
    lose: async (asked: unknown) => {
      const { NetworkError: Lost } = await import('./connection')
      return press(asked, () => Promise.reject(new Lost('timeout')))
    },
    done: (asked: unknown) => press(asked, () => Promise.resolve('done')),
  }
}

const asked = { payee: 'Harbour Timber', amount: 400 }

beforeEach(() => localStorage.clear())
afterEach(() => vi.useRealTimers())

it('sends the key of a lost answer from another tab and after a reload, until it is done', async () => {
  const lost = await (await tab()).lose(asked)
  expect(await (await tab()).lose(asked)).toBe(lost)
  expect(await (await tab()).done(asked)).toBe(lost)
  expect(localStorage).toHaveLength(0)
  expect(await (await tab()).done(asked)).not.toBe(lost)
})

it('says nothing in storage about what was asked, and nothing to another session', async () => {
  const lost = await (await tab()).lose(asked)
  expect(localStorage).toHaveLength(1)
  expect(JSON.stringify({ ...localStorage })).not.toMatch(/Harbour|400|pay"|token-of/)
  expect(await (await tab('token-of-the-next')).done(asked)).not.toBe(lost)
})

it('forgets it after a day, and does without where there is no session token', async () => {
  vi.useFakeTimers({ toFake: ['Date'] })
  const lost = await (await tab()).lose(asked)
  vi.setSystemTime(Date.now() + 24 * 60 * 60 * 1000)
  expect(await (await tab()).lose({ payee: 'Another' })).toBeTruthy()
  expect(localStorage).toHaveLength(1)
  expect(await (await tab()).done(asked)).not.toBe(lost)

  localStorage.clear()
  await (await tab(null)).lose(asked)
  expect(localStorage).toHaveLength(0)
})
