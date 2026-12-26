import { whenAt } from './format'

// What was asked is not done now, because it was done before or may have been. The message says so and asks; the page shows it with AskAgain
// (components/ui/ask-again.tsx). Until `again` is called, every press of the same thing is answered with it: a second click is no answer to a
// question nobody has read.
export class SentBefore extends Error {
  readonly again: () => void

  constructor(message: string, again: () => void = () => undefined) {
    super(message)
    this.again = again
  }
}

// The API answers a key it has already acted on with the time it did, in a header the generated client does not hand on.
export const doneBeforeHeader = 'Idempotency-Replayed'
const done = new Map<string, string>()

export function noteDoneBefore(key: string | null, at: string | null) {
  if (key && at) done.set(key, at)
}

export function takeDoneBefore(key: string): string | null {
  const at = done.get(key)
  done.delete(key)
  return at ? whenAt(at) : null
}
