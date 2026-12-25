import { useQuery } from '@tanstack/react-query'
import { type KeyboardEvent, type ReactNode, useEffect, useId, useRef, useState } from 'react'
import { cn } from '@/lib/utils'
import { Dialog } from './dialog'
import { Input } from './field'
import { useFormError } from './form-errors'

export interface PickedRecord {
  id: string
  label: string
  // What tells two of one name apart, and no more than that: a suburb, a birth year, an internal number.
  detail?: string
}

// Fewer letters than this find half the customers.
const fewest = 2

export interface RecordMatches {
  data: PickedRecord[]
  hasMore?: boolean
}

const reads = (record: PickedRecord) => `${record.label}\n${record.detail ?? ''}`.trim().toLowerCase()

function matching(records: PickedRecord[], text: string): PickedRecord[] {
  const words = text.toLowerCase().split(/\s+/).filter(Boolean)
  return records.filter((record) => {
    const said = `${record.label} ${record.detail ?? ''}`.toLowerCase()
    return words.every((word) => said.includes(word))
  })
}

// Finding a record by typing part of its name or number, and choosing it. Nothing is chosen until the person chooses it, and changing the
// text undoes the choice: a form can never act on the first match nobody saw, or on the one that was there before.
// The records are searched for (`search` and `queryKey`), or are a list the page holds whole (`records`).
export function RecordPicker({
  label,
  value,
  onChange,
  search,
  queryKey = [],
  records,
  add,
  hint,
  error: given,
  chooseOnly = false,
  listAtOnce = chooseOnly,
  emptyText = 'Nobody and nothing by that name',
  toRecords,
  ...input
}: {
  label: ReactNode
  value: PickedRecord | null
  onChange: (record: PickedRecord | null) => void
  search?: (text: string) => Promise<RecordMatches>
  queryKey?: readonly unknown[]
  records?: { data: PickedRecord[] | undefined; error: unknown }
  // Making the one that is not there yet, without leaving the form: the last choice in the list, opening `form` over it. What is made is
  // handed to `made`, and is chosen.
  add?: { label: string; form: (typed: string, made: (record: PickedRecord) => void, cancel: () => void) => ReactNode }
  hint?: string
  error?: string
  // When there is only one to choose from, it is chosen. For a list that is the person's own.
  chooseOnly?: boolean
  // Lists before anything is typed: for things, or what is the person's own. Never for other people, whose names would show on a
  // screen a customer can see.
  listAtOnce?: boolean
  emptyText?: string
  // Links to the records of those that read the same, shown under the box, where the keyboard can reach them.
  toRecords?: (alike: PickedRecord[]) => ReactNode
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
  const [adding, setAdding] = useState<string | null>(null)
  const told = useFormError(input.name)
  const error = given ?? told

  useEffect(() => {
    const wait = setTimeout(() => setAsked(text.trim()), 200)
    return () => clearTimeout(wait)
  }, [text])

  const tooShort = !!search && !listAtOnce && asked.length < fewest
  const found = useQuery({
    queryKey: [...queryKey, 'picker', asked],
    enabled: !!search && (open || chooseOnly) && !tooShort,
    queryFn: () => search!(asked),
  })
  const failed = records ? !records.data && !!records.error : !!found.error
  // Only the answer to the text now in the box can be chosen from.
  const matches: RecordMatches | undefined = records
    ? records.data && { data: matching(records.data, text) }
    : asked === text.trim() && !tooShort
      ? found.data
      : undefined
  const options = matches?.data ?? []
  // Two that read the same cannot be told apart here, and choosing either is a guess: the wrong parent, payee or patient. The page has to
  // say more about them (`detail`), or send the person to the records.
  const alike = (record: PickedRecord) =>
    options.some((other) => other.id !== record.id && reads(other) === reads(record))
  const unclear = value ? [] : options.filter(alike)
  const links = toRecords && unclear.length > 0 ? toRecords(unclear) : null
  // Offered once the list has answered, so nobody adds the one that was about to appear.
  const addAt = add && matches ? options.length : -1
  const choices = options.length + (addAt >= 0 ? 1 : 0)
  const only =
    chooseOnly && (records || asked === '') && !matches?.hasMore && options.length === 1 ? options[0] : undefined

  useEffect(() => {
    if (only && !value && text === '') onChange(only)
  }, [only, value, text, onChange])

  const choose = (record: PickedRecord) => {
    if (!alike(record)) take(record)
  }
  // What was made here a moment ago is the one meant, whoever else reads the same.
  const take = (record: PickedRecord) => {
    onChange(record)
    setText('')
    setOpen(false)
  }

  const startAdding = () => {
    setOpen(false)
    setAdding(text.trim())
  }

  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      if (!open) setOpen(true)
      else if (choices > 0) setActive((active + (event.key === 'ArrowDown' ? 1 : choices - 1)) % choices)
    } else if (event.key === 'Enter' && open) {
      // Enter with the list open is an answer to the list, never to the form behind it.
      event.preventDefault()
      const record = options[active]
      if (record) choose(record)
      else if (active === addAt) startAdding()
    } else if (event.key === 'Escape' && open) {
      event.stopPropagation()
      setOpen(false)
    }
  }

  const unfinished = !open && adding === null && !value && text.trim() !== ''
  const problem = error ?? (unfinished ? 'Choose one from the list.' : undefined)
  const listId = `${id}-list`
  const status = !open
    ? ''
    : failed
      ? 'The list could not be read.'
      : tooShort && text.trim().length < fewest
        ? `Type ${fewest} letters or more.`
        : !matches
          ? 'Looking…'
          : options.length === 0
            ? emptyText
            : matches.hasMore
              ? // One left out may read the same as one that is here, and nothing here can tell.
                `The first ${options.length}. Others are left out, and one may read the same as one of these: type more to narrow it.`
              : `${options.length} to choose from`

  return (
    <div className="relative space-y-1.5 text-sm" data-field={input.name}>
      <label htmlFor={id} className="font-medium text-ink">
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
        aria-activedescendant={open && active < choices ? `${listId}-${active}` : undefined}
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
        // Over the page, but for links under it, which it would hide.
        <div
          className={cn(
            'z-30 rounded-md border border-line bg-surface-raised shadow-lg',
            !links && 'absolute inset-x-0',
          )}
        >
          <ul id={listId} role="listbox" aria-label="Matches" className="max-h-72 overflow-y-auto p-1">
            {options.map((record, i) => (
              <li
                key={record.id}
                id={`${listId}-${i}`}
                role="option"
                aria-selected={i === active}
                aria-disabled={alike(record) || undefined}
                className={cn('cursor-pointer rounded-md px-2 py-2', i === active && 'bg-surface-sunken')}
                // Keeps the focus in the box, so choosing by mouse is not a blur first.
                onMouseDown={(event) => event.preventDefault()}
                onMouseEnter={() => setActive(i)}
                onClick={() => choose(record)}
              >
                <span className="block text-ink">{record.label}</span>
                {record.detail ? <span className="block text-xs text-ink-tertiary tnum">{record.detail}</span> : null}
                {alike(record) ? (
                  <span className="block text-xs text-negative">
                    Another reads the same. Open their records to see which is meant.
                  </span>
                ) : null}
              </li>
            ))}
            {add && addAt >= 0 ? (
              <li
                id={`${listId}-${addAt}`}
                role="option"
                aria-selected={active === addAt}
                className={cn(
                  'cursor-pointer rounded-md px-2 py-2 font-medium text-accent-strong',
                  active === addAt && 'bg-surface-sunken',
                )}
                onMouseDown={(event) => event.preventDefault()}
                onMouseEnter={() => setActive(addAt)}
                onClick={startAdding}
              >
                {text.trim() ? `${add.label}: “${text.trim()}”` : add.label}
              </li>
            ) : null}
          </ul>
          <p className="border-t border-line px-3 py-2 text-xs text-ink-tertiary">{status}</p>
        </div>
      ) : null}
      <span id={`${id}-note`} className={cn('block text-xs', problem ? 'text-negative' : 'text-ink-tertiary tnum')}>
        {problem ?? (value && !open ? value.detail : hint)}
      </span>
      {/* Keeps the box focused as a link is pressed, or the list closes and the link moves away before the press is done. */}
      {links ? <div onMouseDown={(event) => event.preventDefault()}>{links}</div> : null}
      <span role="status" className="sr-only">
        {status}
      </span>
      {add ? (
        <Dialog open={adding !== null} onOpenChange={() => setAdding(null)} title={add.label}>
          {adding === null
            ? null
            : add.form(
                adding,
                (record) => {
                  take(record)
                  setAdding(null)
                },
                () => setAdding(null),
              )}
        </Dialog>
      ) : null}
    </div>
  )
}
