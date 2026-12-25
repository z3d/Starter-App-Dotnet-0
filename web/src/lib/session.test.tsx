import { act, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { browser } from './auth'
import { SessionProvider, useSession } from './session'

const signedIn = (subject: string, tenantId = 't1') =>
  new Response(JSON.stringify({ subject, tenantId, csrfToken: 'c', roles: [], scope: '' }), {
    headers: { 'Content-Type': 'application/json' },
  })
const Who = () => <output>{useSession().session?.subject ?? 'nobody'}</output>
let reload: ReturnType<typeof vi.spyOn>

beforeEach(async () => {
  reload = vi.spyOn(browser, 'reload').mockImplementation(() => {})
  vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(signedIn('kim'))
  render(
    <SessionProvider>
      <Who />
    </SessionProvider>,
  )
  await screen.findByText('kim')
})
afterEach(() => vi.restoreAllMocks())

async function comeBackTo(answer: () => Promise<Response>) {
  vi.mocked(fetch).mockImplementation(answer)
  await act(async () => {
    document.dispatchEvent(new Event('visibilitychange'))
    await new Promise((done) => setTimeout(done, 20))
  })
}

it.each([
  ['another person', () => Promise.resolve(signedIn('sam'))],
  ['the same subject in another business', () => Promise.resolve(signedIn('kim', 't2'))],
  ['nobody', () => Promise.resolve(new Response('{}', { status: 401 }))],
])('starts the page again when the tab is looked at and %s is signed in', async (_, answer) => {
  await comeBackTo(answer)
  expect(reload).toHaveBeenCalledOnce()
})

it.each([
  ['the same person', () => Promise.resolve(signedIn('kim'))],
  ['nobody can say who', () => Promise.reject(new TypeError('Failed to fetch'))],
])('leaves the page alone when %s is signed in', async (_, answer) => {
  await comeBackTo(answer)
  expect(reload).not.toHaveBeenCalled()
})

it('starts again when Back restores a page the browser kept whole', () => {
  window.dispatchEvent(Object.assign(new Event('pageshow'), { persisted: true }))
  expect(reload).toHaveBeenCalledOnce()
})
