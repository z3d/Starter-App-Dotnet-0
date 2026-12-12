import { afterEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from './api'
import { signInIssuers } from './sign-in-issuers'

function answer(body: unknown, status: number) {
  vi.stubGlobal(
    'fetch',
    async () => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } }),
  )
}

afterEach(() => vi.unstubAllGlobals())

describe('signInIssuers', () => {
  it('fails when the API refuses or errors, so a failure is never read as no issuers', async () => {
    answer({ title: 'Something went wrong' }, 500)

    await expect(signInIssuers()).rejects.toBeInstanceOf(ApiError)
  })

  it('gives the list the API answers, an empty one included', async () => {
    answer([], 200)
    expect(await signInIssuers()).toEqual([])

    answer([{ name: 'staff', displayName: 'Staff' }], 200)
    expect(await signInIssuers()).toEqual([{ name: 'staff', displayName: 'Staff' }])
  })
})
