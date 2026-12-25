import { type ComponentProps, type ReactNode, useEffect, useState } from 'react'
import type { PagedList } from '@/lib/paged'
import { notAllowed } from '@/lib/refusal'
import { Button } from './button'
import { Input } from './field'
import { Callout, EmptyState, ShowMore, TableSkeleton } from './primitives'

export function SearchBox({
  label,
  value,
  onChange,
}: {
  label: string
  value: string
  onChange: (value: string) => void
}) {
  const [text, setText] = useState(value)
  const [asked, setAsked] = useState(value)
  const [seen, setSeen] = useState(value)
  // Changed from outside, by Back or a link, and not by what was typed here.
  if (value !== seen) {
    setSeen(value)
    if (value !== asked) {
      setAsked(value)
      setText(value)
    }
  }
  useEffect(() => {
    const next = text.trim()
    if (next === asked) return
    const wait = setTimeout(() => {
      setAsked(next)
      onChange(next)
    }, 250)
    return () => clearTimeout(wait)
  }, [text, asked, onChange])
  return (
    <Input
      type="search"
      autoComplete="off"
      aria-label={label}
      placeholder={label}
      value={text}
      onChange={(event) => setText(event.target.value)}
      className="max-w-sm"
    />
  )
}

export function RecordList<T>({
  list,
  search,
  none,
  children,
}: {
  list: PagedList<T>
  search?: ComponentProps<typeof SearchBox>
  none: ComponentProps<typeof EmptyState>
  children: (rows: T[]) => ReactNode
}) {
  const rows = list.data
  return (
    <div className="space-y-3">
      {search ? <SearchBox {...search} /> : null}
      {list.error ? (
        <Callout tone={notAllowed(list.error) ? 'info' : 'negative'}>
          {notAllowed(list.error) ? (
            'Your sign-in does not let you see these.'
          ) : (
            <>
              {rows ? 'Some of this list could not be read.' : 'This list could not be read, so it may not be empty.'}{' '}
              <Button size="sm" onClick={list.retry}>
                Try again
              </Button>
            </>
          )}
        </Callout>
      ) : null}
      {rows && rows.length > 0 ? (
        children(rows)
      ) : rows ? (
        search?.value ? (
          <p className="py-2 text-sm text-ink-secondary">Nothing matches “{search.value}”.</p>
        ) : (
          <EmptyState compact {...none} />
        )
      ) : list.error ? null : (
        <TableSkeleton rows={3} cols={4} />
      )}
      {rows && list.hasMore ? (
        <p className="text-center text-xs text-ink-tertiary">The first {rows.length} are shown. There are more.</p>
      ) : null}
      <ShowMore list={list} />
    </div>
  )
}
