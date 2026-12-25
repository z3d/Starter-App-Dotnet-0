import { useQuery } from '@tanstack/react-query'
import { type KeyboardEvent, type ReactNode, useEffect, useId, useRef, useState } from 'react'
import { cn } from '@/lib/utils'
import { Input } from './field'

export interface PickedRecord {
  id: string
  label: string
  // What tells two people of one name apart: a date of birth, a suburb, an account number.
  detail?: string
}

export interface RecordMatches {
  data: PickedRecord[]
  hasMore?: boolean
}

// Finding a record by typing part of its name or number, and choosing it. Nothing is chosen until the person chooses it, and changing the
// text undoes the choice: a form can never act on the first match nobody saw, or on the one that was there before.
export function RecordPicker({
  label,
  value,
  onChange,
  search,
  queryKey,
  hint,
  error,
  chooseOnly = false,
  emptyText = 'Nobody and nothing by that name',
  ...input
}: {
  label: ReactNode
  value: PickedRecord | null
  onChange: (record: PickedRecord | null) => void
  search: (text: string) => Promise<RecordMatches>
  queryKey: readonly unknown[]
  hint?: string
  error?: string
  // When there is only one to choose from, it is chosen.
  chooseOnly?: boolean
  emptyText?: string
  name?: string
  placeholder?: string
  autoFocus?: boolean
  disabled?: boolean
  'data-testid'?: string
}) {
  const id = useId()
  const box = useRef<HTMLInputElement>(null)
  const [text, setText] = useState('')
  const [asked, setAsked] = useState('')
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(0)

  useEffect(() => {
    const wait = setTimeout(() => setAsked(text.trim()), 200)
    return () => clearTimeout(wait)
  }, [text])

  const found = useQuery({
    queryKey: [...queryKey, 'picker', asked],
    enabled: open || chooseOnly,
    queryFn: () => search(asked),
  })
  // Only the answer to the text now in the box can be chosen from.
  const matches = asked === text.trim() ? found.data : undefined
  const options = matches?.data ?? []
  const only = chooseOnly && asked === '' && !matches?.hasMore && options.length === 1 ? options[0] : undefined

  useEffect(() => {
    if (only && !value && text === '') onChange(only)
  }, [only, value, text, onChange])

  const choose = (record: PickedRecord) => {
    onChange(record)
    setText('')
    setOpen(false)
  }

  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      if (!open) setOpen(true)
      else if (options.length > 0)
        setActive((active + (event.key === 'ArrowDown' ? 1 : options.length - 1)) % options.length)
    } else if (event.key === 'Enter' && open) {
      // Enter with the list open is an answer to the list, never to the form behind it.
      event.preventDefault()
      const record = options[active]
      if (record) choose(record)
    } else if (event.key === 'Escape' && open) {
      event.stopPropagation()
      setOpen(false)
    }
  }

  const unfinished = !open && !value && text.trim() !== ''
  const problem = error ?? (unfinished ? 'Choose one from the list.' : undefined)
  const listId = `${id}-list`
  const status = !open
    ? ''
    : found.error
      ? 'The list could not be read.'
      : !matches
        ? 'Looking…'
        : options.length === 0
          ? emptyText
          : matches.hasMore
            ? `The first ${options.length}. Type more to narrow it.`
            : `${options.length} to choose from`

  return (
    <div className="relative space-y-1.5 text-sm">
      <label htmlFor={id} className="block font-medium text-ink">
        {label}
      </label>
      <Input
        {...input}
        ref={box}
        id={id}
        role="combobox"
        type="text"
        autoComplete="off"
        spellCheck={false}
        aria-expanded={open}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={open && options[active] ? `${listId}-${active}` : undefined}
        aria-invalid={problem ? true : undefined}
        aria-describedby={`${id}-note`}
        value={value ? value.label : text}
        onChange={(event) => {
          setText(event.target.value)
          setActive(0)
          setOpen(true)
          if (value) onChange(null)
        }}
        onFocus={(event) => event.target.select()}
        onClick={() => setOpen(true)}
        onBlur={() => setOpen(false)}
        onKeyDown={onKeyDown}
      />
      {open ? (
        <div className="absolute inset-x-0 z-30 rounded-md border border-line bg-surface-raised shadow-lg">
          <ul id={listId} role="listbox" aria-label="Matches" className="max-h-72 overflow-y-auto p-1">
            {options.map((record, i) => (
              <li
                key={record.id}
                id={`${listId}-${i}`}
                role="option"
                aria-selected={i === active}
                className={cn('cursor-pointer rounded-md px-2 py-2', i === active && 'bg-surface-sunken')}
                // Keeps the focus in the box, so choosing by mouse is not a blur first.
                onMouseDown={(event) => event.preventDefault()}
                onMouseEnter={() => setActive(i)}
                onClick={() => choose(record)}
              >
                <span className="block text-ink">{record.label}</span>
                {record.detail ? <span className="block text-xs text-ink-tertiary tnum">{record.detail}</span> : null}
              </li>
            ))}
          </ul>
          <p className="border-t border-line px-3 py-2 text-xs text-ink-tertiary">{status}</p>
        </div>
      ) : null}
      <span id={`${id}-note`} className={cn('block text-xs', problem ? 'text-negative' : 'text-ink-tertiary tnum')}>
        {problem ?? (value && !open ? value.detail : hint)}
      </span>
      <span role="status" className="sr-only">
        {status}
      </span>
    </div>
  )
}
