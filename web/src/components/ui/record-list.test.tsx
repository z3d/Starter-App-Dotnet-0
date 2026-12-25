import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '@/lib/api'
import { everyPage, usePaged } from '@/lib/paged'
import { RecordList } from './record-list'

type Page = { data: string[]; hasMore: boolean }
function People({ read, start = '' }: { read: (page: number, find: string) => Promise<Page>; start?: string }) {
  const [find, setFind] = useState(start)
  const list = usePaged({ queryKey: ['people', find], queryFn: (page) => read(page, find) })
  return (
    <>
      <button type="button" onClick={() => setFind('')}>
        Back
      </button>
      <RecordList
        list={list}
        search={{ label: 'Find a person', value: find, onChange: setFind }}
        none={{ title: 'Nobody yet' }}
      >
        {(rows) => (
          <ul>
            {rows.map((name) => (
              <li key={name}>{name}</li>
            ))}
          </ul>
        )}
      </RecordList>
    </>
  )
}
const show = (read: (page: number, find: string) => Promise<Page>, start?: string) =>
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <People read={read} start={start} />
    </QueryClientProvider>,
  )
const refused = (status: number) => () => Promise.reject(new ApiError(status, undefined, null))
const page = (data: string[], hasMore = false) => Promise.resolve({ data, hasMore })

describe('RecordList', () => {
  it('says it is cut short and shows the rest', async () => {
    show((n) => (n === 1 ? page(['Ivy', 'Leo'], true) : page(['Zara'])))
    expect(await screen.findByText('The first 2 are shown. There are more.')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Show more' }))
    expect(await screen.findByText('Zara')).toBeInTheDocument()
    expect(screen.queryByText(/There are more/)).not.toBeInTheDocument()
  })

  it('never says none when the read failed or was refused', async () => {
    const read = vi.fn(refused(500))
    const { unmount } = show(read)
    expect(await screen.findByText(/could not be read, so it may not be empty/)).toBeInTheDocument()
    expect(screen.queryByText('Nobody yet')).not.toBeInTheDocument()
    read.mockImplementation((() => page(['Ivy'])) as never)
    await userEvent.click(screen.getByRole('button', { name: 'Try again' }))
    expect(await screen.findByText('Ivy')).toBeInTheDocument()
    unmount()

    show(refused(403))
    expect(await screen.findByText('Your sign-in does not let you see these.')).toBeInTheDocument()
    expect(screen.queryByText('Nobody yet')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Try again' })).not.toBeInTheDocument()
  })

  it('keeps what it has when a later page fails', async () => {
    show((n) => (n === 1 ? page(['Ivy'], true) : refused(500)()))
    await userEvent.click(await screen.findByRole('button', { name: 'Show more' }))
    expect(await screen.findByText(/Some of this list could not be read/)).toBeInTheDocument()
    expect(screen.getByText('Ivy')).toBeInTheDocument()
  })

  it('tells an empty list from a search that found nothing, asks once the typing stops, and follows Back', async () => {
    const read = vi.fn((_: number, find: string) => page(find === '' ? ['Ivy'] : []))
    show(read)
    await screen.findByText('Ivy')
    await userEvent.type(screen.getByRole('searchbox', { name: 'Find a person' }), 'zz')
    expect(await screen.findByText('Nothing matches “zz”.')).toBeInTheDocument()
    expect(read.mock.calls.map(([, find]) => find)).toEqual(['', 'zz'])
    await userEvent.click(screen.getByRole('button', { name: 'Back' }))
    expect(screen.getByRole('searchbox')).toHaveValue('')
    expect(screen.getByText('Ivy')).toBeInTheDocument()
  })

  it('says nobody yet only when that is the answer', async () => {
    show(() => page([]))
    expect(await screen.findByText('Nobody yet')).toBeInTheDocument()
  })
})

it('reads every page of a list that is chosen from', async () => {
  const pages = [page(['a'], true), page(['b'], true), page(['c'])]
  expect(await everyPage((n) => pages[n - 1]!)).toEqual(['a', 'b', 'c'])
})
