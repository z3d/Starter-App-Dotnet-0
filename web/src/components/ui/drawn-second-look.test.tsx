import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, it, vi } from 'vitest'
import { OneCustomer } from '@/sample/Customers'

vi.mock('sonner', () => ({ toast: { success: vi.fn(), error: vi.fn() } }))

async function show(put: (body: Record<string, any>, n: number, set: (r: object) => void) => Promise<Response>) {
  let now: Record<string, unknown> = {
    id: 7,
    version: '500',
    name: 'Riverbend',
    email: 'riverbend@example.test',
    dateCreated: '2026-02-01T00:00:00Z',
    isActive: true,
  }
  const sent: Record<string, any>[] = []
  vi.stubGlobal('fetch', async (request: Request) => {
    if (request.method === 'GET')
      return new Response(JSON.stringify(now), { status: 200, headers: { 'Content-Type': 'application/json' } })
    const body = (await request.json()) as Record<string, any>
    sent.push(body)
    return put(body, sent.length, (r) => (now = { ...now, ...r }))
  })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <OneCustomer key={7} id={7} onClose={() => undefined} />
    </QueryClientProvider>,
  )
  const user = userEvent.setup()
  await user.click(await screen.findByRole('button', { name: 'Correct the details' }))
  return { user, sent }
}
const box = () => screen.getByLabelText(/Name/)
const save = () => screen.getByRole('button', { name: 'Save the customer' })

it('does not call this page’s own save somebody else’s, when somebody types on while it is being saved', async () => {
  const { user, sent } = await show(async (body, _n, set) => {
    await new Promise((d) => setTimeout(d, 300))
    set({ name: body.name, version: '501' })
    return new Response(JSON.stringify({ id: 7, version: '501' }), {
      status: 200,
      headers: { 'Content-Type': 'application/json' },
    })
  })
  await user.type(box(), ' Pty')
  await user.click(save())
  await user.type(box(), ' Ltd')
  await waitFor(() => expect(save()).not.toHaveAttribute('aria-disabled'))
  await new Promise((d) => setTimeout(d, 100))
  expect(sent).toHaveLength(1)
  expect(screen.queryByTestId('changed-by-another')).toBeNull()
})

it('is not stuck when a save was rolled back after it had named its version', async () => {
  const { user, sent } = await show(async (_body, n) =>
    n === 1
      ? new Response(JSON.stringify({ detail: 'No' }), {
          status: 409,
          headers: { 'Content-Type': 'application/problem+json', 'Record-Versions': '7:500:601' },
        })
      : new Response(JSON.stringify({ id: 7, version: '501' }), {
          status: 200,
          headers: { 'Content-Type': 'application/json' },
        }),
  )
  void sent
  await user.type(box(), ' Pty')
  await user.click(save())
  await waitFor(() => expect(save()).not.toHaveAttribute('aria-disabled'))
  await user.click(save())
  await waitFor(() => expect(sent).toHaveLength(2))
  expect(sent[1]!.seenVersion).toBe('500')
})
