import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import { beforeEach, expect, it, vi } from 'vitest'
import { readAgain } from '@/test/read-again'
import { Customers } from './Customers'

const answer = vi.hoisted(() => ({ status: 200 }))

vi.mock('@/lib/address', () => ({ useAddress: () => ['7', vi.fn()] }))
vi.mock('@/lib/api', async (original) => {
  const api = await original<typeof import('@/lib/api')>()
  const customer = { id: 7, name: 'Grace Hopper', email: 'grace@example.test', dateCreated: '2026-01-02T00:00:00Z' }
  return {
    ...api,
    call: (value: unknown) => value,
    client: {
      GET: async (path: string) => {
        if (path === '/api/v1/customers') return { data: [], hasMore: false }
        if (answer.status !== 200) throw new api.ApiError(answer.status, undefined, null)
        return customer
      },
    },
  }
})

beforeEach(() => {
  answer.status = 200
})

function open() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={queryClient}>
      <Customers />
    </QueryClientProvider>,
  )
  return (status: number) => {
    answer.status = status
    return readAgain(queryClient)
  }
}

it('keeps an open record when it cannot be read again, and lets it go when the API says it is gone', async () => {
  const answerNow = open()
  expect(await screen.findByText(/grace@example.test, a customer since/)).toBeVisible()

  await answerNow(502)
  expect(screen.getByText(/grace@example.test, a customer since/)).toBeVisible()

  await answerNow(404)
  expect(await screen.findByText('Customer not found')).toBeVisible()
  expect(screen.queryByText(/grace@example.test/)).not.toBeInTheDocument()
})

it('does not say there is no such record when it could not be read at all', async () => {
  answer.status = 502
  open()
  expect(await screen.findByText(/The customer could not be read/)).toBeVisible()
  expect(screen.queryByText('Customer not found')).not.toBeInTheDocument()
})
