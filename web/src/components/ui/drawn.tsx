import { type ReactNode, useCallback, useMemo, useState } from 'react'
import { whenAt } from '@/lib/format'
import { movesNoted, ownVersions, useMovesNoted } from '@/lib/record-versions'
import { Button } from './button'
import { FormWatch, type FormState } from './form'
import { Callout } from './primitives'

export interface Drawing<T> {
  // The record as it was when the boxes were filled in. They are filled in from this and from nothing newer.
  record: T
  // The version that is sent with them, and the only one that may be.
  version: string | null
  // For a save that is not the Form's own button: what is in the boxes is on file now.
  saved: () => void
}

/**
 * A form whose boxes are filled in from a record that others may change. Its version belongs to its typing: it is the one the boxes were drawn from, and it moves
 * only when they are drawn again, or when the API says that this page's own save was the only change. When the page reads something newer, a form nobody has typed
 * in is drawn again, and beside one that somebody has it says so and leaves the boxes alone. Give it a key of the record's own.
 */
export function Drawn<T>({
  id,
  record,
  version,
  readAt,
  boxes,
  nextAfterSaving = false,
  children,
}: {
  // The record's id as the API names it, or null while there is none yet.
  id: string | null | undefined
  record: T
  version: string | null | undefined
  // When the page read it (a query's dataUpdatedAt).
  readAt: number
  // Everything its save writes, by the names on the boxes, in the words they show: what is written and has no box as well.
  boxes: (record: T) => Record<string, string>
  // Drawn again once it has saved, for the next one.
  nextAfterSaving?: boolean
  children: (drawn: Drawing<T>) => ReactNode
}) {
  useMovesNoted()
  const latest = version ?? null
  const [drawn, setDrawn] = useState(() => ({ record, version: latest, round: 0, after: movesNoted() }))
  const [saving, setSaving] = useState<{ reached: string | null; typedSince: boolean } | null>(null)
  const [forms, setForms] = useState<Record<string, FormState>>({})
  const [looking, setLooking] = useState(false)

  const drawAgain = () => {
    setLooking(false)
    setDrawn((now) => ({ record, version: latest, round: now.round + 1, after: movesNoted() }))
  }

  const ours = ownVersions(id, drawn.version)
  const onlyOurs = ours.includes(latest ?? '')
  const [was, now] = [boxes(drawn.record), boxes(record)]
  const changed = Object.keys({ ...was, ...now }).filter((name) => was[name] !== now[name])
  // Boxes filled in from a record that one of our own saves had already moved do not show what that save did, so it does not count for them until it is read.
  const reached = ours.indexOf(ownVersions(id, drawn.version, drawn.after).at(-1)!)
  const standsOn = ours[Math.max(reached, ours.indexOf(latest ?? ''))] || null
  const states = Object.values(forms)
  let newer = latest !== drawn.version && (!onlyOurs || changed.length > 0)

  // What this form has put on file, by its own save. The record may have been read again before the save says that it is done, or after.
  const filed = saving ? ours.indexOf(saving.reached ?? '') : -1
  if (saving && drawn.version === saving.reached) {
    // It saved nothing that the record had not.
    setSaving(null)
  } else if (filed >= 0 && ours.indexOf(latest ?? '') >= filed) {
    setSaving(null)
    const next = nextAfterSaving && !saving!.typedSince
    setDrawn((now) => ({ record, version: latest, round: now.round + (next ? 1 : 0), after: movesNoted() }))
    newer = false
  } else if (newer && states.every((state) => state === 'untouched')) {
    drawAgain()
  }

  const { version: from, after } = drawn
  const saved = useCallback(
    (typedSince = true) => setSaving({ reached: ownVersions(id, from, after).at(-1) || null, typedSince }),
    [id, from, after],
  )
  const watch = useMemo(
    () => ({
      is: (form: string, state: FormState | null) =>
        setForms(({ [form]: _, ...others }) => (state ? { ...others, [form]: state } : others)),
      saved,
    }),
    [saved],
  )
  const told = newer && states.includes('typed')
  return (
    <div className="min-w-0">
      {told ? (
        <div className="mb-3" data-testid="changed-by-another">
          <Callout tone="caution">
            <p>
              Somebody has changed this since you opened it. It was read here on{' '}
              {whenAt(new Date(readAt).toISOString())}. What you typed is still in the boxes, and cannot be saved over
              theirs.
            </p>
            {looking ? (
              changed.length > 0 ? (
                <ul className="mt-2" data-testid="what-changed">
                  {changed.map((name) => (
                    <li key={name}>
                      {name}: {was[name] || 'nothing'}, now {now[name] || 'nothing'}
                    </li>
                  ))}
                </ul>
              ) : (
                <p className="mt-2" data-testid="what-changed">
                  Nothing that is saved from here.
                </p>
              )
            ) : null}
            <div className="mt-2 flex flex-wrap gap-2">
              {looking ? null : (
                <Button size="sm" onClick={() => setLooking(true)}>
                  See what changed
                </Button>
              )}
              {looking && changed.length === 0 ? (
                <Button
                  size="sm"
                  onClick={() => {
                    setLooking(false)
                    setDrawn((now) => ({ ...now, record, version: latest, after: movesNoted() }))
                  }}
                >
                  Go on with what I typed
                </Button>
              ) : null}
              <Button size="sm" variant="ghost" onClick={drawAgain}>
                Fill the boxes in again
              </Button>
            </div>
          </Callout>
        </div>
      ) : null}
      <FormWatch.Provider key={drawn.round} value={watch}>
        {children({
          record: drawn.record,
          version: newer ? drawn.version : standsOn,
          saved,
        })}
      </FormWatch.Provider>
    </div>
  )
}
