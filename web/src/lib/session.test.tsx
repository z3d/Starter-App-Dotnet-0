import { act, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { client } from './api'
import { browser, tellOtherTabs } from './auth'
import { SessionProvider, useSession } from './session'

vi.mock('./auth', async (load) => {
  const real = await load<typeof import('./auth')>()
  const heard = new Set<(who: string | null) => void>()
  return {
    ...real,
    tellOtherTabs: vi.fn(),
    onOtherTab: (listen: (who: string | null) => void) => {
      heard.add(listen)
      return () => heard.delete(listen)
    },
    fromAnotherTab: (who: string | null) => heard.forEach((listen) => listen(who)),
  }
})
const { fromAnotherTab } = (await import('./auth')) as unknown as { fromAnotherTab: (who: string | null) => void }

function Page() {
  const { status, displayName } = useSession()
  return <p>{status === 'signed-in' ? `The records of ${displayName}` : status}</p>
}

const answer = (person: { tenantId: string; subject: string } | null, ended?: string) =>
  vi.spyOn(client, 'GET').mockResolvedValue({
    data: person ? { ...person, displayName: 'Kim', csrfToken: 'c' } : undefined,
    response: new Response(null, { status: person ? 200 : 401, headers: ended ? { 'X-Session-Ended': ended } : {} }),
  } as never)

beforeEach(() => {
  vi.spyOn(browser, 'go').mockImplementation(() => {})
  vi.spyOn(browser, 'reload').mockImplementation(() => {})
  answer({ tenantId: 'shop', subject: 'kim' })
})
afterEach(() => vi.restoreAllMocks())

async function open() {
  render(
    <SessionProvider>
      <Page />
    </SessionProvider>,
  )
  await screen.findByText('The records of Kim')
}

it('says who is signed in to the other tabs, and stays when they say the same', async () => {
  await open()
  expect(tellOtherTabs).toHaveBeenCalledWith('shop/kim')
  act(() => fromAnotherTab('shop/kim'))
  expect(screen.getByText('The records of Kim')).toBeInTheDocument()
  expect(browser.go).not.toHaveBeenCalled()
})

it.each([
  ['signed out', null, '/signed-out?reason=signed-out'],
  ['somebody else signed in', 'shop/erik', '/'],
  ['the same person signed in for another organisation', 'farm/kim', '/'],
])('takes the last person’s records away when another tab says %s', async (_, who, to) => {
  await open()
  act(() => fromAnotherTab(who))
  expect(screen.queryByText('The records of Kim')).not.toBeInTheDocument()
  expect(browser.go).toHaveBeenCalledWith(to)
})

async function lookAgain() {
  await act(async () => {
    document.dispatchEvent(new Event('visibilitychange'))
    await Promise.resolve()
  })
}

it.each([
  ['another person', { tenantId: 'shop', subject: 'erik' }, undefined, '/'],
  ['another organisation', { tenantId: 'farm', subject: 'kim' }, undefined, '/'],
  ['nobody', null, undefined, '/signed-out?reason=signed-out'],
  ['nobody, after too long', null, 'idle', '/signed-out?reason=idle'],
])('asks who is signed in when a sleeping tab is looked at, and leaves for %s', async (_, person, ended, to) => {
  await open()
  answer(person, ended)
  await lookAgain()
  expect(screen.queryByText('The records of Kim')).not.toBeInTheDocument()
  expect(browser.go).toHaveBeenCalledWith(to)
})

it('stays when a sleeping tab is looked at by the same person, or nothing answers', async () => {
  await open()
  await lookAgain()
  vi.spyOn(client, 'GET').mockRejectedValue(new TypeError('Failed to fetch'))
  await lookAgain()
  expect(screen.getByText('The records of Kim')).toBeInTheDocument()
  expect(browser.go).not.toHaveBeenCalled()
})

it('empties and starts again when Back restores a page the browser kept whole', async () => {
  await open()
  act(() => void window.dispatchEvent(Object.assign(new Event('pageshow'), { persisted: true })))
  expect(screen.queryByText('The records of Kim')).not.toBeInTheDocument()
  expect(browser.reload).toHaveBeenCalledOnce()
})
