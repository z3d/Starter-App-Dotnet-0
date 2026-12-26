import { readFileSync } from 'node:fs'
import { act, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import {
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
  Outlet,
  RouterProvider,
} from '@tanstack/react-router'
import { useState } from 'react'
import { expect, it } from 'vitest'
import { drawnAfreshForEachRecord } from './router'

const prices: Record<string, string> = { first: '990000', second: '450000' }

async function priceOfTheSecond(options: object) {
  const root = createRootRoute({ component: Outlet })
  const home = createRoute({
    getParentRoute: () => root,
    path: '/homes/$id',
    component: function Home() {
      const { id } = home.useParams() as { id: string }
      const [price, setPrice] = useState(prices[id]!)
      return <input aria-label="Price" value={price} onChange={(event) => setPrice(event.target.value)} />
    },
  })
  const router = createRouter({
    routeTree: root.addChildren([home]),
    history: createMemoryHistory({ initialEntries: ['/homes/first'] }),
    ...options,
  })
  render(<RouterProvider router={router as never} />)
  await userEvent.type(await screen.findByLabelText('Price'), '1')
  await act(() => router.navigate({ to: '/homes/$id' as never, params: { id: 'second' } as never }))
  return (screen.getByLabelText('Price') as HTMLInputElement).value
}

it('shows the second record its own figures, not what was filled in for the first', async () => {
  expect(await priceOfTheSecond(drawnAfreshForEachRecord)).toBe('450000')
})

it('would keep the first one’s without it, which is why the app has it', async () => {
  expect(await priceOfTheSecond({})).toBe('9900001')
  expect(readFileSync('src/main.tsx', 'utf8')).toContain('...drawnAfreshForEachRecord')
})
