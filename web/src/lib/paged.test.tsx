import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { fireEvent, render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { ShowMore } from '@/components/ui/primitives'
import { countLoaded, listCount, usePaged } from './paged'

const pages: Record<number, { data: string[]; hasMore: boolean }> = {
  1: { data: ['Ivy', 'Leo'], hasMore: true },
  2: { data: ['Zara'], hasMore: false },
}

function Names({ fetchPage }: { fetchPage: (page: number) => Promise<{ data: string[]; hasMore: boolean }> }) {
  const list = usePaged({ queryKey: ['names'], queryFn: fetchPage })
  if (list.isPending) return <p>Loading</p>
  return (
    <>
      <ul>
        {list.data?.map((name) => (
          <li key={name}>{name}</li>
        ))}
      </ul>
      <ShowMore list={list} />
    </>
  )
}

describe('a paged list', () => {
  it('shows the first page, loads the next onto the end, and says nothing more once it is whole', async () => {
    const fetchPage = vi.fn(async (page: number) => pages[page]!)
    render(
      <QueryClientProvider client={new QueryClient()}>
        <Names fetchPage={fetchPage} />
      </QueryClientProvider>,
    )

    expect(await screen.findByText('Leo')).toBeInTheDocument()
    expect(screen.queryByText('Zara')).not.toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Show more' }))

    expect(await screen.findByText('Zara')).toBeInTheDocument()
    expect(screen.getAllByRole('listitem').map((item) => item.textContent)).toEqual(['Ivy', 'Leo', 'Zara'])
    expect(screen.queryByRole('button', { name: 'Show more' })).not.toBeInTheDocument()
    expect(fetchPage.mock.calls.map(([page]) => page)).toEqual([1, 2])
  })

  it('marks a count that has more to load', () => {
    expect(countLoaded(100, true)).toBe('100+')
    expect(countLoaded(7, false)).toBe('7')
  })
})

describe('the count shown for a paged list', () => {
  it('reads as loading while the first page is still on its way', () => {
    expect(listCount({ data: undefined, error: null, hasMore: false }, 0)).toBe('…')
  })

  it('says the list could not be read when the read failed and nothing was loaded', () => {
    expect(listCount({ data: undefined, error: new Error('500'), hasMore: false }, 0)).toBe('Could not be read')
  })

  it('shows nought for a list that was read and is empty', () => {
    expect(listCount({ data: [], error: null, hasMore: false }, 0)).toBe('0')
  })

  it('shows the number once the whole list is loaded', () => {
    expect(listCount({ data: ['Ivy', 'Leo', 'Zara'], error: null, hasMore: false }, 3)).toBe('3')
  })

  it('marks the number with a plus while more pages remain', () => {
    expect(listCount({ data: ['Ivy', 'Leo'], error: null, hasMore: true }, 2)).toBe('2+')
  })

  it('keeps showing what was loaded when a later page fails', () => {
    expect(listCount({ data: ['Ivy', 'Leo'], error: new Error('500'), hasMore: true }, 2)).toBe('2+')
  })
})
