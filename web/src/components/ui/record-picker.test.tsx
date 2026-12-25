import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { describe, expect, it, vi } from 'vitest'
import { type PickedRecord, RecordPicker } from './record-picker'

const people: PickedRecord[] = [
  { id: 'p1', label: 'Kim Berley', detail: 'Born 4 May 1988 · Brisbane' },
  { id: 'p2', label: 'Kim Berley', detail: 'Born 9 Jan 1971 · Cairns' },
  { id: 'p3', label: 'Sam Banksia', detail: 'Born 12 Apr 1988 · Brisbane' },
]
const find = (text: string) =>
  Promise.resolve({ data: people.filter((p) => p.label.toLowerCase().includes(text.toLowerCase())) })

function Form({
  search = find,
  chooseOnly,
  onSubmit = () => {},
  onPicked = () => {},
}: {
  search?: (text: string) => Promise<{ data: PickedRecord[]; hasMore?: boolean }>
  chooseOnly?: boolean
  onSubmit?: () => void
  onPicked?: (record: PickedRecord | null) => void
}) {
  const [who, setWho] = useState<PickedRecord | null>(null)
  return (
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <form
        onSubmit={(event) => {
          event.preventDefault()
          onSubmit()
        }}
      >
        <RecordPicker
          label="Customer"
          value={who}
          onChange={(record) => {
            setWho(record)
            onPicked(record)
          }}
          search={search}
          queryKey={['people']}
          chooseOnly={chooseOnly}
        />
        <output>{who?.id ?? 'nobody'}</output>
        <button type="submit">Go</button>
      </form>
    </QueryClientProvider>
  )
}
const box = () => screen.getByRole('combobox', { name: 'Customer' })
const chosen = () => document.querySelector('output')?.textContent

describe('RecordPicker', () => {
  it('shows everybody of one name with what tells them apart, and chooses nobody by itself', async () => {
    render(<Form />)
    await userEvent.type(box(), 'kim')

    expect(await screen.findAllByRole('option')).toHaveLength(2)
    expect(screen.getByText('Born 9 Jan 1971 · Cairns')).toBeInTheDocument()
    await userEvent.tab()
    expect(chosen()).toBe('nobody')
    expect(screen.getByText('Choose one from the list.')).toBeInTheDocument()
  })

  it('works from the keyboard, and Enter in the list does not send the form', async () => {
    const onSubmit = vi.fn()
    render(<Form onSubmit={onSubmit} />)
    await userEvent.type(box(), 'kim')
    await screen.findAllByRole('option')

    await userEvent.keyboard('{ArrowDown}{Enter}')
    expect(chosen()).toBe('p2')
    expect(box()).toHaveValue('Kim Berley')
    expect(screen.getByText('Born 9 Jan 1971 · Cairns')).toBeInTheDocument()
    expect(onSubmit).not.toHaveBeenCalled()
    await userEvent.keyboard('{Enter}')
    expect(onSubmit).toHaveBeenCalledOnce()
  })

  it('undoes the choice as soon as the text changes', async () => {
    render(<Form />)
    await userEvent.type(box(), 'sam')
    await userEvent.click(await screen.findByRole('option', { name: /Sam Banksia/ }))
    expect(chosen()).toBe('p3')

    await userEvent.type(box(), 'x')
    expect(chosen()).toBe('nobody')
  })

  it('cannot be chosen from while the answer is to earlier text', async () => {
    const late: Array<() => void> = []
    const search = (text: string) =>
      text === 'ki'
        ? find(text)
        : new Promise<{ data: PickedRecord[] }>((resolve) => late.push(() => resolve({ data: [people[2]!] })))
    render(<Form search={search} />)
    await userEvent.type(box(), 'ki')
    await screen.findAllByRole('option')

    await userEvent.type(box(), 'x{Enter}')
    expect(chosen()).toBe('nobody')
    expect(screen.queryAllByRole('option')).toHaveLength(0)
  })

  it('closes on Escape, and says when the list is cut short or empty', async () => {
    render(<Form search={(text) => Promise.resolve(text === 'zz' ? { data: [] } : { data: people, hasMore: true })} />)
    await userEvent.click(box())
    expect((await screen.findAllByText(/The first 3. Type more/)).length).toBeGreaterThan(0)
    await userEvent.keyboard('{Escape}')
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()

    await userEvent.type(box(), 'zz')
    expect((await screen.findAllByText('Nobody and nothing by that name')).length).toBeGreaterThan(0)
  })

  it('chooses the only one there is when it is told to, and never one of several', async () => {
    const { unmount } = render(<Form chooseOnly search={() => Promise.resolve({ data: [people[2]!] })} />)
    await waitFor(() => expect(chosen()).toBe('p3'))
    unmount()

    const onPicked = vi.fn()
    render(<Form chooseOnly onPicked={onPicked} />)
    await userEvent.click(box())
    expect(await screen.findAllByRole('option')).toHaveLength(3)
    expect(onPicked).not.toHaveBeenCalled()
  })
})
