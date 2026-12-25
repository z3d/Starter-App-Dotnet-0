import { act, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { client } from './api'
import { browser, tellOtherTabs } from './auth'
import { SessionProvider, useSession } from './session'

vi.mock('./auth', async (load) => {
  const real = await load<typeof import('./auth')>()
  const heard = new Set<(subject: string | null) => void>()
  return {
    ...real,
    tellOtherTabs: vi.fn(),
    onOtherTab: (listen: (subject: string | null) => void) => {
      heard.add(listen)
      return () => heard.delete(listen)
    },
    fromAnotherTab: (subject: string | null) => heard.forEach((listen) => listen(subject)),
  }
})
const { fromAnotherTab } = (await import('./auth')) as unknown as { fromAnotherTab: (subject: string | null) => void }

function Page() {
  const { status, displayName } = useSession()
  return <p>{status === 'signed-in' ? `The records of ${displayName}` : status}</p>
}

beforeEach(() => {
  vi.spyOn(browser, 'go').mockImplementation(() => {})
  vi.spyOn(client, 'GET').mockResolvedValue({
    data: { subject: 'kim', displayName: 'Kim', csrfToken: 'c' },
    response: new Response(null, { status: 200 }),
  } as never)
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
  expect(tellOtherTabs).toHaveBeenCalledWith('kim')
  act(() => fromAnotherTab('kim'))
  expect(screen.getByText('The records of Kim')).toBeInTheDocument()
  expect(browser.go).not.toHaveBeenCalled()
})

it.each([
  ['signed out', null, '/signed-out?reason=signed-out'],
  ['somebody else signed in', 'erik', '/'],
])('takes the last person’s records away when another tab says %s', async (_, subject, to) => {
  await open()
  act(() => fromAnotherTab(subject))
  expect(screen.queryByText('The records of Kim')).not.toBeInTheDocument()
  expect(browser.go).toHaveBeenCalledWith(to)
})
