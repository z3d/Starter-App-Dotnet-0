import { createContext, type FormEvent, type ReactNode, useContext, useEffect, useId, useRef, useState } from 'react'
import { ApiError } from '@/lib/api'
import { NetworkError } from '@/lib/connection'
import { boxIn, firstEmptyBox, focusOn, reveal } from '@/lib/look'
import { refusalText } from '@/lib/refusal'
import { SentBefore } from '@/lib/sent-before'
import { useUnsaved } from '@/lib/unsaved'
import { cn } from '@/lib/utils'
import { AskAgain } from './ask-again'
import { Button } from './button'
import { FormErrors } from './form-errors'

interface Refused {
  boxes: Record<string, string>
  rest: string[]
  before?: SentBefore
  asked: Record<string, unknown>
}

// "lines.0.amount" read out of what is on the screen.
const at = (values: Record<string, unknown>, name: string) =>
  name in values
    ? values[name]
    : name.split('.').reduce<unknown>((held, part) => (held as Record<string, unknown> | undefined)?.[part], values)

const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b)

// "Address.Postcode" and "$.Lines[0].Amount" belong to the box named so ("lines.0.amount"), or by the last part of it, or by the first.
function boxFor(key: string, names: string[]): string | undefined {
  const whole = key
    .replace(/^\$\.?/, '')
    .split(/[.[\]]+/)
    .filter(Boolean)
  const parts = whole.filter((part) => !/^\d+$/.test(part))
  const wanted = [whole.join('.'), parts.at(-1), parts[0]].map((part) => part?.toLowerCase())
  for (const want of wanted) {
    const name = names.find((n) => n.toLowerCase() === want)
    if (name) return name
  }
  return undefined
}

// A form tells whatever drew it (Drawn) whether somebody has typed in it, and when it has been saved.
export type FormState = 'untouched' | 'typed' | 'sending'
export const FormWatch = createContext<{
  is: (form: string, state: FormState | null) => void
  saved: (typedSince: boolean) => void
} | null>(null)

export function Form({
  values,
  problems = {},
  onSubmit,
  action,
  blocked,
  onCancel,
  cancel = 'Cancel',
  tone = 'primary',
  focusFirst = true,
  aside,
  className,
  children,
  'data-testid': testId,
}: {
  // Everything on the screen that is sent, by the names its Fields and RecordPickers carry.
  values: Record<string, unknown>
  // What this page can see is wrong, by the same names, in words that say what to do. Shown once the person has tried to send.
  problems?: Record<string, string | false | null | undefined>
  // Resolves when it is saved and rejects with the ApiError when it is not (a mutation's mutateAsync).
  onSubmit: () => Promise<unknown>
  action: string
  // Why it cannot be sent at all, whatever is typed.
  blocked?: ReactNode
  onCancel?: () => void
  cancel?: string
  tone?: 'primary' | 'accent' | 'secondary' | 'danger'
  // Off for a form that is there when the page opens, beside other things.
  focusFirst?: boolean
  aside?: ReactNode
  className?: string
  children?: ReactNode
  'data-testid'?: string
}) {
  const form = useRef<HTMLFormElement>(null)
  const note = useRef<HTMLParagraphElement>(null)
  const noteId = useId()
  const busy = useRef(false)
  const [sending, setSending] = useState(false)
  const [typed, setTyped] = useState(false)
  const [tried, setTried] = useState(false)
  const [refused, setRefused] = useState<Refused | null>(null)
  const [sent, setSent] = useState<Record<string, unknown> | null>(null)
  const [pressedAgain, setPressedAgain] = useState(false)
  const [look, setLook] = useState(0)
  const [unreadable, setUnreadable] = useState(false)
  useUnsaved(form, typed && !sending)
  const watch = useContext(FormWatch)
  const formId = useId()
  const state: FormState = sending ? 'sending' : typed ? 'typed' : 'untouched'
  useEffect(() => watch?.is(formId, state), [watch, formId, state])
  useEffect(() => () => watch?.is(formId, null), [watch, formId])
  // What is in the boxes now, for a save that comes back after somebody has typed on.
  const inBoxes = useRef(values)
  useEffect(() => {
    inBoxes.current = values
  })

  const errorOf = (name: string) =>
    (tried && problems[name]) ||
    (refused?.boxes[name] && same(at(refused.asked, name), at(values, name)) ? refused.boxes[name] : undefined)

  useEffect(() => {
    if (focusFirst && form.current) focusOn(firstEmptyBox(form.current))
  }, [focusFirst])

  useEffect(() => {
    if (look === 0 || !form.current) return
    const wrong = form.current.querySelector<HTMLElement>('[data-field]:has([aria-invalid=true])')
    if (wrong) focusOn(boxIn(wrong))
    else reveal(note.current ?? form.current.querySelector<HTMLElement>('[data-testid=ask-again] p'))
  }, [look])

  const doneBefore = refused && same(refused.asked, values) ? refused.before : undefined

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    // A form opened from inside this one, in a dialog, is not this one being sent.
    event.stopPropagation()
    // While it asks whether to do it again, this button is no answer.
    if (busy.current || blocked || doneBefore) return
    // An amount that cannot be read is nothing to the page, and nothing can mean something: no cover, or the price already there.
    const box = form.current!.querySelector<HTMLElement>('[data-unreadable]')
    setUnreadable(!!box)
    if (box) {
      box.focus()
      box.blur()
      focusOn(box)
      return
    }
    if (Object.values(problems).some(Boolean)) {
      setTried(true)
      setLook((n) => n + 1)
      return
    }
    if (sent && !typed && same(sent, values)) {
      setPressedAgain(true)
      return
    }
    await send()
  }

  const send = async () => {
    busy.current = true
    setSending(true)
    setRefused(null)
    const asked = values
    try {
      await onSubmit()
      setTried(false)
      const typedSince = !same(asked, inBoxes.current)
      setTyped(typedSince)
      setSent(asked)
      watch?.saved(typedSince)
    } catch (error) {
      const names = [...form.current!.querySelectorAll<HTMLElement>('[data-field]')].map(
        (field) => field.dataset.field!,
      )
      const boxes: Refused['boxes'] = {}
      const rest: string[] = []
      const errors = error instanceof ApiError ? Object.entries(error.problem?.errors ?? {}) : []
      for (const [key, [message]] of errors) {
        if (!message) continue
        const name = boxFor(key, names)
        if (name) boxes[name] ??= message
        else rest.push(message)
      }
      const before = error instanceof SentBefore ? error : undefined
      if (errors.length === 0 && !before) rest.push(refusalText(error))
      setRefused({ boxes, rest, asked, before })
      setLook((n) => n + 1)
      if (!(error instanceof ApiError || error instanceof NetworkError || error instanceof SentBefore)) throw error
    } finally {
      busy.current = false
      setSending(false)
    }
  }

  const wrong = [...new Set([...Object.keys(problems), ...Object.keys(refused?.boxes ?? {})])].filter(errorOf).length
  const standing = refused && same(refused.asked, values) ? refused.rest : []
  const already = pressedAgain && sent && !typed && same(sent, values)
  const said = blocked
    ? blocked
    : unreadable
      ? 'Not sent. An amount above cannot be read.'
      : standing.length > 0
        ? standing.join(' ')
        : wrong > 0
          ? `Not sent. ${wrong === 1 ? 'One thing needs' : `${wrong} things need`} an answer above.`
          : already
            ? 'That was saved already. Change something to send another.'
            : null

  return (
    <form
      ref={form}
      noValidate
      // What staff type is about somebody else: the browser neither keeps it nor offers the last person's. A box on a person's own form says
      // its own token.
      autoComplete="off"
      data-testid={testId}
      className={cn('space-y-4', className)}
      onSubmit={(event) => void submit(event)}
      onChange={(event) => {
        // React also sends what is typed in a dialog opened from inside this form.
        if (!event.currentTarget.contains(event.target as Node)) return
        setTyped(true)
        setPressedAgain(false)
        setUnreadable(false)
      }}
    >
      <FormErrors value={(name) => errorOf(name) || undefined}>{children}</FormErrors>
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="min-w-0">{aside}</div>
        <div className="flex flex-wrap items-center justify-end gap-3">
          {said ? (
            <p
              ref={note}
              id={noteId}
              role={blocked ? undefined : 'alert'}
              data-testid="form-note"
              className={cn('max-w-md text-sm', blocked || already ? 'text-ink-secondary' : 'text-negative')}
            >
              {said}
            </p>
          ) : null}
          {onCancel ? (
            <Button type="button" variant="ghost" onClick={onCancel}>
              {cancel}
            </Button>
          ) : null}
          <Button
            type="submit"
            variant={tone}
            aria-disabled={sending || !!blocked || !!doneBefore || undefined}
            aria-describedby={said ? noteId : undefined}
            // Leaving a box can put words under it, which moves this button from under the mouse before the press is finished.
            onMouseDown={(event) => event.preventDefault()}
            className="aria-disabled:cursor-not-allowed aria-disabled:opacity-50"
          >
            {action}
          </Button>
        </div>
      </div>
      {doneBefore ? <AskAgain key={look} before={doneBefore} onAgain={() => void send()} /> : null}
    </form>
  )
}
