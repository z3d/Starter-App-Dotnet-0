import { renderHook } from '@testing-library/react'
import { expect, it } from 'vitest'
import { useSentOnce } from './sent-once'

function asking() {
  const once = renderHook(() => useSentOnce()).result.current
  return {
    done: (asked: unknown) => once(asked, (key) => Promise.resolve(key)),
    lost: (asked: unknown) =>
      once(asked, (key) => Promise.reject(new Error(key))).catch((error: Error) => error.message),
  }
}

it('sends the same key until it is answered or something else is asked, and a new one for the next', async () => {
  const { done, lost } = asking()
  const first = await lost({ order: '1', quantity: 4 })
  expect(await lost({ order: '1', quantity: 4 })).toBe(first)
  expect(await done({ order: '1', quantity: 4 })).toBe(first)

  const second = await lost({ order: '1', quantity: 4 })
  expect(second).not.toBe(first)
  expect(await lost({ order: '1', quantity: 5 })).not.toBe(second)
})

it('keeps the key for two presses at once', async () => {
  const { done } = asking()
  const [a, b] = await Promise.all([done('x'), done('x')])
  expect(a).toBe(b)
})
