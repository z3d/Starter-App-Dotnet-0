import { renderHook } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { ApiError } from './api'
import { useSentOnce } from './sent-once'

afterEach(() => vi.useRealTimers())

function panel(change = 'order') {
  const { result, unmount } = renderHook(() => useSentOnce(change))
  const once = result.current
  return {
    once,
    done: (asked: unknown, standing?: unknown) => once(asked, (key) => Promise.resolve(key), standing),
    lost: (asked: unknown, standing?: unknown) =>
      once(asked, (key) => Promise.reject(new Error(key)), standing).catch((error: Error) => error.message),
    unmount,
  }
}

it('sends the same key until it is answered or something else is asked, and a new one for the next', async () => {
  const { done, lost } = panel()
  const first = await lost({ record: '1', amount: 400 })
  expect(await lost({ record: '1', amount: 400 })).toBe(first)
  expect(await done({ record: '1', amount: 400 })).toBe(first)

  const second = await lost({ record: '1', amount: 400 })
  expect(second).not.toBe(first)
  expect(await lost({ record: '1', amount: 500 })).not.toBe(second)
  expect(await lost({ record: '1', amount: 400 })).toBe(second)
})

it('keeps the key for two presses at once', async () => {
  const { done } = panel()
  const [a, b] = await Promise.all([done('x'), done('x')])
  expect(a).toBe(b)
})

it('keeps the key of a lost answer when another record is opened and this one again', async () => {
  const before = panel()
  const lost = await before.lost({ record: '2', amount: 400 })
  before.unmount()
  await panel().done({ record: '3', amount: 400 })
  expect(await panel().done({ record: '2', amount: 400 })).toBe(lost)
})

it('gives two changes that say the same thing a key each', async () => {
  const repaid = await panel('order').lost({ record: '4', amount: 400 })
  expect(await panel('return').done({ record: '4', amount: 400 })).not.toBe(repaid)
})

it('makes the same change again next month, and the day after a lost answer', async () => {
  vi.useFakeTimers({ toFake: ['Date'] })
  const { done, lost } = panel()
  const asked = { record: '5', amount: 400 }
  const january = await done(asked)
  expect(await done(asked)).not.toBe(january)

  const never = await lost(asked)
  vi.setSystemTime(Date.now() + 23 * 60 * 60 * 1000)
  expect(await lost(asked)).toBe(never)
  vi.setSystemTime(Date.now() + 60 * 60 * 1000)
  expect(await done(asked)).not.toBe(never)
})

it('says that a lost change may have been done when what it changes has moved, sends nothing, and then makes another', async () => {
  const { once, done, lost } = panel()
  const asked = { record: '6', amount: 400 }
  const never = await lost(asked, 15000)
  const send = vi.fn((key: string) => Promise.resolve(key))
  await expect(once(asked, send, 14600)).rejects.toThrow(/may have been done/)
  expect(send).not.toHaveBeenCalled()
  expect(await done(asked, 14600)).not.toBe(never)
})

it('ends the key of a change that was refused, since nothing was done', async () => {
  const { once, done } = panel()
  let refused = ''
  await once({ record: '7' }, (key) => {
    refused = key
    return Promise.reject(new ApiError(409, { detail: 'No' }, null))
  }).catch(() => undefined)
  expect(await done({ record: '7' })).not.toBe(refused)
})
