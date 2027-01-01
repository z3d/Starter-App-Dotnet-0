import { type ReactNode, useState } from 'react'
import { ApiError } from '@/lib/api'
import { whenAt } from '@/lib/format'
import { unclear } from '@/lib/refusal'
import { Button } from './button'
import { Callout } from './primitives'

// What a record that a form corrects says of itself, whatever else is in it.
export interface Versioned {
  version: string | null
  // When it was last changed, and whether by whoever is reading it. A name for somebody else, where the project knows one.
  changedAt?: string | null
  changedByMe?: boolean
  changedBy?: string | null
}

export interface Drawing<T, V> {
  // The record the boxes were filled in from.
  record: T
  values: V
  set: (part: Partial<V>) => void
  // The version that is sent with them, and the only one that may be.
  version: string | null
  // Every save of the form goes through this. The answer says which version it made, and that is the form's from then on.
  save: <R extends { version?: string | null }>(send: () => Promise<R>) => Promise<R>
}

const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b)
const isMany = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value)

// Each box that is not on file as it was takes what is there now, unless it holds something typed and that is to be kept.
function merged<V>(typed: V, was: V, now: V, keepTyped: boolean): V {
  if (isMany(typed) && isMany(was) && isMany(now)) {
    const names = Object.keys({ ...now, ...typed }).filter((name) => name in now || !(name in was))
    return Object.fromEntries(names.map((name) => [name, merged(typed[name], was[name], now[name], keepTyped)])) as V
  }
  return same(was, now) || (keepTyped && !same(typed, was)) ? typed : now
}

/**
 * A form whose boxes are filled in from a record that others may change. Its version comes from two places only: the record its boxes were drawn from, and the answer
 * to its own save. Nothing else on the page moves it. When the page reads a newer record, a form nobody has typed in is filled in again, and beside one that somebody
 * has it says who changed what and leaves the boxes alone until it is told which to keep.
 */
export function Drawn<T extends Versioned, V extends object>({
  record: latest,
  fill,
  words,
  readAgain,
  children,
}: {
  record: T
  // What the boxes hold, by the names the form gives them. A map inside it is a box for each of its keys.
  fill: (record: T) => V
  // Everything the save writes, under the names on the boxes and in the words they show: what is written and has no box as well.
  words: (values: V, record: T) => Record<string, string>
  // Reads the record again (a query's refetch), when the API has refused an older version.
  readAgain: () => Promise<unknown>
  children: (drawn: Drawing<T, V>) => ReactNode
}) {
  const [form, setForm] = useState(() => ({
    record: latest,
    values: fill(latest),
    // What was last known to be on file: from the record, or by the form's own save.
    onFile: fill(latest),
    version: latest.version,
    // The versions the form's own saves replaced, which the page may still show until it has read what they made.
    behind: [] as (string | null)[],
    sending: false,
    // An answer was lost, so nobody can tell whether what changed is the form's own doing.
    unsure: false,
    round: 0,
  }))
  const now = fill(latest)
  const adopt = (values: V, remount = 0) =>
    setForm((form) => ({
      ...form,
      record: latest,
      values,
      onFile: now,
      version: latest.version,
      behind: [],
      unsure: false,
      round: form.round + remount,
    }))

  const newer = latest.version !== form.version && !form.behind.includes(latest.version) && !form.sending
  if (form.behind.length > 0 && latest.version === form.version) {
    setForm({ ...form, record: latest, behind: [] })
  } else if (newer && (same(form.values, form.onFile) || same(form.values, now))) {
    adopt(now, 1)
  }

  const drawn: Drawing<T, V> = {
    record: form.record,
    values: form.values,
    version: form.version,
    set: (part) => setForm((form) => ({ ...form, values: { ...form.values, ...part } })),
    save: async (send) => {
      const { values, version } = form
      setForm((form) => ({ ...form, sending: true }))
      try {
        const made = await send()
        setForm((form) => ({
          ...form,
          onFile: values,
          version: made.version ?? null,
          behind: [...form.behind, version],
        }))
        return made
      } catch (error) {
        if (unclear(error)) setForm((form) => ({ ...form, unsure: true }))
        if (error instanceof ApiError && error.status === 409) await readAgain().catch(() => undefined)
        throw error
      } finally {
        setForm((form) => ({ ...form, sending: false }))
      }
    },
  }

  const [was, is, typed] = [words(form.onFile, form.record), words(now, latest), words(form.values, form.record)]
  const changed = Object.keys({ ...was, ...is }).filter((name) => was[name] !== is[name])
  const kept = merged(form.values, form.onFile, now, true)
  const taken = merged(form.values, form.onFile, now, false)
  const who = form.unsure
    ? ''
    : latest.changedByMe
      ? 'You made the last change, outside this form'
      : latest.changedBy
        ? `${latest.changedBy} made the last change`
        : ''
  return (
    <div className="min-w-0">
      {newer && !same(form.values, form.onFile) ? (
        <div className="mb-3" data-testid="changed-by-another">
          <Callout tone="caution">
            <p>
              This has changed since you opened it, and cannot be saved over.
              {who ? ` ${who}${latest.changedAt ? `, on ${whenAt(latest.changedAt)}` : ''}.` : ''}
            </p>
            {changed.length > 0 ? (
              <ul className="mt-2" data-testid="what-changed">
                {changed.map((name) => (
                  <li key={name}>
                    {name}: now {is[name] || 'nothing'}. You have {typed[name] || 'nothing'}.
                  </li>
                ))}
              </ul>
            ) : (
              <p className="mt-2" data-testid="what-changed">
                Nothing that is saved from here.
              </p>
            )}
            <div className="mt-2 flex flex-wrap gap-2">
              <Button size="sm" onClick={() => adopt(taken)}>
                {changed.length > 0 ? 'Take what is new, and keep the rest I typed' : 'Go on'}
              </Button>
              {same(kept, taken) ? null : (
                <Button size="sm" variant="ghost" onClick={() => adopt(kept)}>
                  Keep all that I typed
                </Button>
              )}
            </div>
          </Callout>
        </div>
      ) : null}
      <div key={form.round}>{children(drawn)}</div>
    </div>
  )
}
