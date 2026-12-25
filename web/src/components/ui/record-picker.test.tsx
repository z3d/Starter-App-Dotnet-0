import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { type ComponentProps, useState } from 'react'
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
  add,
  toRecords,
}: {
  search?: (text: string) => Promise<{ data: PickedRecord[]; hasMore?: boolean }>
  chooseOnly?: boolean
  onSubmit?: () => void
  onPicked?: (record: PickedRecord | null) => void
  add?: ComponentProps<typeof RecordPicker>['add']
  toRecords?: ComponentProps<typeof RecordPicker>['toRecords']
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
          add={add}
          toRecords={toRecords}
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

  it('names nobody, and asks for nobody, until two letters are typed: a customer can see the screen', async () => {
    const search = vi.fn(() => Promise.resolve({ data: people }))
    render(<Form search={search} />)
    await userEvent.click(box())
    await userEvent.type(box(), 'k')
    expect((await screen.findAllByText('Type 2 letters or more.')).length).toBeGreaterThan(0)
    await new Promise((resolve) => setTimeout(resolve, 300))
    expect(search).not.toHaveBeenCalled()
    expect(screen.queryAllByRole('option')).toHaveLength(0)

    await userEvent.type(box(), 'i')
    expect(await screen.findAllByRole('option')).toHaveLength(people.length)
    await userEvent.type(box(), '{Backspace}')
    expect(screen.queryAllByRole('option')).toHaveLength(0)
  })

  it('chooses neither of two that read the same, by mouse or by keyboard, and says so', async () => {
    const twins = [
      { id: '1', label: 'Sam Lee', detail: 'Carina' },
      { id: '2', label: 'Sam Lee', detail: 'Carina' },
      { id: '3', label: 'Sam Lee', detail: 'Cairns' },
    ]
    render(<Form search={() => Promise.resolve({ data: twins })} />)
    await userEvent.type(box(), 'sam')
    expect(await screen.findAllByText(/Another reads the same/)).toHaveLength(2)
    await userEvent.click(screen.getAllByRole('option')[1]!)
    await userEvent.keyboard('{Enter}')
    expect(chosen()).toBe('nobody')

    await userEvent.click(screen.getAllByRole('option')[2]!)
    expect(chosen()).not.toBe('nobody')
  })

  it('leads to the records of those that read the same, and to nobody else', async () => {
    const three = [
      { id: '1', label: 'Sam Lee', detail: 'Carina' },
      { id: '2', label: 'Sam Lee', detail: 'Carina' },
      { id: '3', label: 'Sam Lee', detail: 'Cairns' },
    ]
    render(
      <Form
        search={() => Promise.resolve({ data: three })}
        toRecords={(alike) => alike.map((r) => <a key={r.id} href={`/people/${r.id}`} children={`Open ${r.id}`} />)}
      />,
    )
    await userEvent.type(box(), 'sam')
    expect((await screen.findAllByRole('link')).map((link) => link.textContent)).toEqual(['Open 1', 'Open 2'])
    await userEvent.click(screen.getAllByRole('option')[2]!)
    expect(screen.queryByRole('link')).not.toBeInTheDocument()
  })

  it('chooses the one just made, though another reads the same', async () => {
    const add: ComponentProps<typeof RecordPicker>['add'] = {
      label: 'New customer',
      form: (_, made) => (
        <button type="button" onClick={() => made({ id: 'new', label: 'Sam Lee', detail: 'Carina' })}>
          Make
        </button>
      ),
    }
    const here = [{ id: '1', label: 'Sam Lee', detail: 'Carina' }]
    render(<Form search={() => Promise.resolve({ data: here })} add={add} />)
    await userEvent.type(box(), 'sam lee')
    await userEvent.click(await screen.findByRole('option', { name: /New customer/ }))
    await userEvent.click(screen.getByRole('button', { name: 'Make' }))
    expect(chosen()).toBe('new')
  })

  it('closes on Escape, and says when the list is cut short or empty', async () => {
    render(<Form search={(text) => Promise.resolve(text === 'zz' ? { data: [] } : { data: people, hasMore: true })} />)
    await userEvent.type(box(), 'ki')
    expect(
      (await screen.findAllByText(/The first 3\. Others are left out, and one may read the same/)).length,
    ).toBeGreaterThan(0)
    await userEvent.keyboard('{Escape}')
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()

    await userEvent.clear(box())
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

  it('offers to add one only once the list has answered, and adds nobody on an early Enter', async () => {
    let answer = (_: { data: PickedRecord[] }) => {}
    render(
      <Form
        search={() => new Promise((resolve) => (answer = resolve))}
        add={{ label: 'Add a customer', form: (typed) => <p>New: {typed}</p> }}
      />,
    )
    await userEvent.type(box(), 'Sam{Enter}')
    expect(screen.queryByRole('option')).not.toBeInTheDocument()
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()

    await waitFor(() => {
      answer({ data: [] })
      expect(screen.getByRole('option', { name: 'Add a customer: “Sam”' })).toBeInTheDocument()
    })
    await userEvent.keyboard('{Enter}')
    expect(await screen.findByText('New: Sam')).toBeInTheDocument()
  })

  it('chooses from a list the page holds by any word of it, and says when that list could not be read', async () => {
    const [who, onChange] = [null, vi.fn()]
    const picker = (records: ComponentProps<typeof RecordPicker>['records']) => (
      <QueryClientProvider client={new QueryClient()}>
        <RecordPicker label="Customer" value={who} onChange={onChange} records={records} />
      </QueryClientProvider>
    )
    const { rerender } = render(picker({ data: people, error: null }))
    await userEvent.type(box(), 'cairns berl')
    expect(screen.getAllByRole('option')).toHaveLength(1)
    await userEvent.keyboard('{Enter}')
    expect(onChange).toHaveBeenCalledWith(people[1])

    rerender(picker({ data: undefined, error: new Error('500') }))
    await userEvent.click(box())
    expect(screen.getAllByText('The list could not be read.').length).toBeGreaterThan(0)
  })
})
