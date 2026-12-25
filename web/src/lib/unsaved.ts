import { useEffect, type RefObject, useSyncExternalStore } from 'react'

// The forms somebody has typed in and not sent. Whatever would take one away asks first: see beforeLosing and UnsavedQuestion.
const typedIn = new Set<HTMLElement>()
let asking: (() => void) | null = null
const listeners = new Set<() => void>()

const ask = (then: (() => void) | null) => {
  asking = then
  for (const listener of listeners) listener()
}

export const hasUnsaved = (within?: Element | null) => [...typedIn].some((form) => !within || within.contains(form))

// What the last person typed is not asked about: the next one is at the screen.
export const forgetUnsaved = () => typedIn.clear()

export function beforeLosing(then: () => void, within?: Element | null) {
  if (hasUnsaved(within)) ask(then)
  else then()
}

export function useUnsaved(form: RefObject<HTMLElement | null>, typed: boolean) {
  useEffect(() => {
    const element = form.current
    if (!typed || !element) return
    typedIn.add(element)
    return () => void typedIn.delete(element)
  }, [form, typed])
}

export function useAsking() {
  const then = useSyncExternalStore(
    (listener) => {
      listeners.add(listener)
      return () => void listeners.delete(listener)
    },
    () => asking,
  )
  return { then, answer: () => ask(null) }
}
