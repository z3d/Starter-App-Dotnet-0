import { whenAt } from './format'

// What was asked is not done now, because it was done before or may have been. The words are for the page to show as they are, beside a button
// that sends another.
export class SentBefore extends Error {}

// The API answers a key it has already acted on with the time it did, in a header the generated client does not hand on.
export const doneBeforeHeader = 'Idempotency-Replayed'
const done = new Map<string, string>()

export function noteDoneBefore(key: string | null, at: string | null) {
  if (key && at) done.set(key, at)
}

export function takeDoneBefore(key: string): SentBefore | null {
  const at = done.get(key)
  done.delete(key)
  return at ? new SentBefore(`This was already done, on ${whenAt(at)}. Nothing was done now.`) : null
}
