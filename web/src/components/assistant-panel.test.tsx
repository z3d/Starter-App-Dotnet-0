import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { Proposal } from '@/lib/assistant'
import { readAgain } from '@/test/read-again'
import { ProposalCard } from './assistant-panel'

const ORDER = '0193a000-0000-7000-8000-0000000000a1'

const state = vi.hoisted(() => ({
  scope: 'customers:read customers:write orders:read orders:write assistant:use',
  sent: [] as unknown[],
  keys: [] as string[],
  lost: 0,
}))

vi.mock('@tanstack/react-router', () => ({ useNavigate: () => vi.fn() }))
vi.mock('@/lib/session', () => ({
  useSession: () => ({
    scopes: String(state.scope ?? '')
      .split(' ')
      .filter(Boolean),
  }),
}))
vi.mock('sonner', () => ({ toast: { success: vi.fn(), error: vi.fn() } }))
vi.mock('@/lib/assistant', () => ({
  pageFor: () => undefined,
  send: async (proposal: unknown, header: { 'Idempotency-Key': string }) => {
    state.sent.push(proposal)
    state.keys.push(header['Idempotency-Key'])
    if (state.lost-- > 0) throw new (await import('@/lib/api')).ApiError(502, undefined, null)
    return { id: 'made-1' }
  },
}))

function json(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

function renderCard(proposal: Proposal, onConfirmed = vi.fn(), onDone = vi.fn()) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={queryClient}>
      <ProposalCard proposal={proposal} onDone={onDone} onConfirmed={onConfirmed} />
    </QueryClientProvider>,
  )
  return { onConfirmed, onDone, queryClient }
}

const request: Extract<Proposal, { kind: 'request' }> = {
  kind: 'request',
  title: 'Add Grace Hopper as a customer',
  method: 'POST',
  path: '/api/v1/customers',
  summary: 'Create a new customer',
  scope: 'customers:write',
  pathParams: {},
  body: { name: 'Grace Hopper' },
  fields: [
    { name: 'name', required: true, kind: 'text', options: [] },
    { name: 'email', required: true, kind: 'text', options: [] },
  ],
}

describe('a card after one whose answer was lost', () => {
  const orders = { ...request, title: 'Order two widgets', body: { quantity: 2 }, fields: [] }

  it('asks for the same thing when it is the same card, and asks first when the assistant proposes it again', async () => {
    state.keys = []
    state.lost = 1
    renderCard(orders)
    fireEvent.click(screen.getByRole('button', { name: 'Confirm' }))
    expect(await screen.findByText(/may or may not have been saved/)).toBeVisible()
    cleanup()

    const again = { ...orders }
    const { onConfirmed } = renderCard(again)
    const confirm = screen.getByRole('button', { name: 'Confirm' })
    fireEvent.click(confirm)
    expect(await screen.findByText(/^Order two widgets was asked for on .* no answer came/)).toBeVisible()
    const another = screen.getByRole('button', { name: 'Send another' })
    expect(confirm.compareDocumentPosition(another) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    // The rest of a double-click, wherever it lands.
    fireEvent.click(confirm)
    fireEvent.click(another)
    expect(state.keys).toHaveLength(1)

    await waitFor(() => expect(another).not.toHaveAttribute('aria-disabled'), { timeout: 2000 })
    fireEvent.click(another)
    await waitFor(() => expect(onConfirmed).toHaveBeenCalled())
    expect(state.keys[1]).not.toBe(state.keys[0])
  })
})

describe('the request card', () => {
  beforeEach(() => {
    state.scope = 'customers:read customers:write orders:read orders:write assistant:use'
    state.sent = []
    state.keys = []
    state.lost = 0
  })

  it('asks for what the model left out, and sends the request only on confirm', async () => {
    const { onConfirmed } = renderCard(request)

    const card = screen.getByTestId('assistant-proposal')
    expect(card).toHaveTextContent('Add Grace Hopper as a customer')
    expect(card).toHaveTextContent('POST /api/v1/customers')
    expect(card).toHaveTextContent('Still needed: email')
    expect(screen.getByRole('button', { name: 'Confirm' })).toBeDisabled()

    fireEvent.change(screen.getByLabelText('Email'), { target: { value: 'grace@example.com' } })
    fireEvent.click(screen.getByRole('button', { name: 'Confirm' }))

    await waitFor(() =>
      expect(state.sent).toEqual([{ ...request, body: { name: 'Grace Hopper', email: 'grace@example.com' } }]),
    )
    expect(onConfirmed).toHaveBeenCalledWith(expect.objectContaining({ said: 'Add Grace Hopper as a customer: done.' }))
  })

  it('does not say nothing was changed when the answer was lost, and asks for the same thing when confirmed again', async () => {
    state.lost = 1
    renderCard({ ...request, body: { name: 'Grace Hopper', email: 'grace@example.com' } })
    fireEvent.click(screen.getByRole('button', { name: 'Confirm' }))
    expect(await screen.findByText(/may or may not have been saved/)).toBeInTheDocument()
    expect(screen.queryByText(/Nothing was changed/)).not.toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: 'Confirm' }))
    await waitFor(() => expect(state.keys).toHaveLength(2))
    expect(state.keys[1]).toBe(state.keys[0])
  })

  it('cannot be confirmed by a token without the scope the route needs, and says which', () => {
    state.scope = 'customers:read assistant:use'
    renderCard({ ...request, body: { name: 'Grace Hopper', email: 'grace@example.com' } })

    expect(screen.getByRole('button', { name: 'Confirm' })).toBeDisabled()
    expect(screen.getByText(/needs the customers:write scope/)).toBeInTheDocument()
    expect(state.sent).toEqual([])
  })
})

describe('the cancel-order card', () => {
  const calls: string[] = []

  beforeEach(() => {
    state.scope = 'customers:read orders:read orders:write assistant:use'
    calls.length = 0
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
      const request = input as Request
      const url = new URL(request.url)
      calls.push(`${request.method} ${url.pathname}`)
      if (request.method === 'GET' && url.pathname === `/api/v1/orders/${ORDER}`)
        return json({
          id: ORDER,
          customerId: 7,
          orderDate: '2026-11-02T03:00:00Z',
          status: 'Confirmed',
          totalIncludingGst: 55,
          items: [{ productName: 'Widget', quantity: 2 }],
        })
      if (url.pathname === '/api/v1/customers/7') return json({ id: 7, name: 'Ada Lovelace' })
      if (request.method === 'POST' && url.pathname === `/api/v1/orders/${ORDER}/cancel`)
        return json({ id: ORDER, status: 'Cancelled' })
      return json({ title: 'Not found' }, 404)
    })
  })
  afterEach(() => vi.restoreAllMocks())

  it('shows the order from the records and cancels it only on confirm', async () => {
    const { onConfirmed } = renderCard({ kind: 'cancel-order', orderId: ORDER })

    const card = await screen.findByTestId('assistant-proposal')
    await waitFor(() => expect(card).toHaveTextContent('Ada Lovelace'))
    expect(card).toHaveTextContent('2 × Widget')
    expect(card).toHaveTextContent('Confirmed')
    expect(calls).not.toContain(`POST /api/v1/orders/${ORDER}/cancel`)

    fireEvent.click(screen.getByRole('button', { name: 'Confirm cancelling' }))

    await waitFor(() => expect(calls).toContain(`POST /api/v1/orders/${ORDER}/cancel`))
    await waitFor(() => expect(onConfirmed).toHaveBeenCalledWith(expect.objectContaining({ said: 'Order cancelled.' })))
  })

  it('cannot be confirmed without orders:write', async () => {
    state.scope = 'orders:read assistant:use'
    renderCard({ kind: 'cancel-order', orderId: ORDER })

    await screen.findByTestId('assistant-proposal')

    expect(screen.getByRole('button', { name: 'Confirm cancelling' })).toBeDisabled()
  })

  it('says the order could not be read, not that it could not be found, when the read fails for another reason', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(async () => json({ title: 'Something went wrong' }, 500))
    renderCard({ kind: 'cancel-order', orderId: ORDER })

    expect(await screen.findByText(/could not be read\. Nothing was changed/)).toBeInTheDocument()
    expect(screen.queryByText(/could not be found/)).not.toBeInTheDocument()
  })

  it('stays when the order it shows cannot be read again, and goes when the order is gone', async () => {
    const { queryClient } = renderCard({ kind: 'cancel-order', orderId: ORDER })
    expect(await screen.findByRole('button', { name: 'Confirm cancelling' })).toBeEnabled()

    vi.spyOn(globalThis, 'fetch').mockImplementation(async () => json({ title: 'Something went wrong' }, 500))
    await readAgain(queryClient)
    expect(screen.getByRole('button', { name: 'Confirm cancelling' })).toBeEnabled()

    vi.spyOn(globalThis, 'fetch').mockImplementation(async () => json({ title: 'Not found' }, 404))
    await readAgain(queryClient)
    expect(await screen.findByText(/could not be found\. Nothing was changed/)).toBeInTheDocument()
  })

  it('says so and changes nothing when the order cannot be found', async () => {
    renderCard({ kind: 'cancel-order', orderId: '0193a000-0000-7000-8000-0000000000ff' })

    expect(await screen.findByText(/could not be found\. Nothing was changed/)).toBeInTheDocument()
    expect(calls.filter((call) => call.startsWith('POST'))).toEqual([])
  })
})

describe('the customer on the cancel-order card', () => {
  let customer: () => Promise<Response>

  beforeEach(() => {
    state.scope = 'customers:read orders:read orders:write assistant:use'
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
      const url = new URL((input as Request).url)
      if (url.pathname === `/api/v1/orders/${ORDER}`)
        return json({
          id: ORDER,
          customerId: 7,
          orderDate: '2026-11-02T03:00:00Z',
          status: 'Confirmed',
          totalIncludingGst: 55,
          items: [{ productName: 'Widget', quantity: 2 }],
        })
      if (url.pathname === '/api/v1/customers/7') return customer()
      return json({ title: 'Not found' }, 404)
    })
  })
  afterEach(() => vi.restoreAllMocks())

  async function customerCell() {
    await screen.findByTestId('assistant-proposal')
    return screen.getByText('Customer').nextElementSibling as HTMLElement
  }

  it('reads as loading while the customer is being read', async () => {
    customer = () => new Promise<Response>(() => {})
    renderCard({ kind: 'cancel-order', orderId: ORDER })

    const cell = await customerCell()
    expect(cell).toHaveTextContent('…')
    expect(cell).not.toHaveTextContent('Could not be read')
  })

  it('says the customer could not be read when that read fails, instead of loading for ever', async () => {
    customer = async () => json({ title: 'Something went wrong' }, 500)
    renderCard({ kind: 'cancel-order', orderId: ORDER })

    const cell = await customerCell()
    await waitFor(() => expect(cell).toHaveTextContent('Could not be read'))
    expect(cell).not.toHaveTextContent('…')
  })

  it('shows the customer by name once read', async () => {
    customer = async () => json({ id: 7, name: 'Ada Lovelace' })
    renderCard({ kind: 'cancel-order', orderId: ORDER })

    const cell = await customerCell()
    await waitFor(() => expect(cell).toHaveTextContent('Ada Lovelace'))
    expect(cell).not.toHaveTextContent('…')
    expect(cell).not.toHaveTextContent('Could not be read')
  })
})
