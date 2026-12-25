import {
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
  Outlet,
  RouterProvider,
} from '@tanstack/react-router'
import { act, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, it } from 'vitest'
import { useAddress, useSetAddress } from './address'

function Page() {
  const [find, setFind] = useAddress('find')
  const [open, setOpen] = useAddress('customer', { back: true })
  const set = useSetAddress()
  return (
    <>
      <button type="button" onClick={() => setFind('kim')}>
        Find
      </button>
      <button type="button" onClick={() => setOpen('12')}>
        Open
      </button>
      <button type="button" onClick={() => set({ find: 'sam', customer: '' })}>
        Both
      </button>
      <output>{`${find}/${open}`}</output>
    </>
  )
}

function start(at: string) {
  const root = createRootRoute({ component: Outlet })
  const page = createRoute({
    getParentRoute: () => root,
    path: '/',
    // A page that checks some of its address does not lose the rest.
    validateSearch: (search: Record<string, unknown>) => (search.business ? { business: String(search.business) } : {}),
    component: Page,
  })
  const router = createRouter({
    routeTree: root.addChildren([page]),
    history: createMemoryHistory({ initialEntries: [at] }),
  })
  render(<RouterProvider router={router as never} />)
  return router
}
const shown = (words: string) => screen.findByText(words, { selector: 'output' })

it('keeps a filter and the open record through a reload, and Back closes the record and keeps the filter', async () => {
  const router = start('/?business=b1')
  await shown('/')
  await userEvent.click(screen.getByRole('button', { name: 'Find' }))
  await shown('kim/')
  await userEvent.click(screen.getByRole('button', { name: 'Open' }))
  await shown('kim/12')
  const address = router.history.location.href
  expect(router.state.location.search).toEqual({ business: 'b1', find: 'kim', customer: '12' })

  act(() => router.history.back())
  await shown('kim/')
  document.body.innerHTML = ''
  start(address)
  await shown('kim/12')
  await userEvent.click(screen.getByRole('button', { name: 'Both' }))
  await shown('sam/')
})
