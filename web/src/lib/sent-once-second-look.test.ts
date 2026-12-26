import { renderHook } from '@testing-library/react'
import { expect, it } from 'vitest'
import { ApiError } from './api'
import { NetworkError } from './connection'
import { useSentOnce } from './sent-once'

const asking = (change: string) => renderHook(() => useSentOnce(change)).result.current

// The first press is done and its answer is lost. The second is turned away at the door, before the API looks at its key, which says
// nothing about the first. The third must still carry the key of the first.
it.each([
  ['too many requests', 429, undefined],
  ['a sign-in that ended', 401, undefined],
  ['a permission taken away', 403, undefined],
  ['a part turned off', 503, { detail: 'Ordering is turned off for now.' }],
])('keeps the key of a lost answer through %s', async (why, status, problem) => {
  const once = asking(`second-look-${why}`)
  const keys: string[] = []
  const press = (answer: () => Promise<unknown>) =>
    once({ record: '1', amount: 400 }, (key) => {
      keys.push(key)
      return answer()
    }).catch(() => undefined)

  await press(() => Promise.reject(new NetworkError('timeout')))
  await press(() => Promise.reject(new ApiError(status, problem, null)))
  await press(() => Promise.resolve('done'))

  expect(keys[2]).toBe(keys[0])
})
