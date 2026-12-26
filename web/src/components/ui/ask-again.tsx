import { useEffect, useState } from 'react'
import type { SentBefore } from '@/lib/sent-before'
import { Button } from './button'

// Long enough that the second click of a double-click, or a press already on its way, is over.
const unread = 1000

// What was asked was done before, or may have been. Put it below the button that was pressed, never in its place or above it, where it would come
// up under the finger, and give every question a key of its own.
export function AskAgain({ before, onAgain }: { before: SentBefore; onAgain: () => void }) {
  const [ready, setReady] = useState(false)
  useEffect(() => {
    const timer = setTimeout(() => setReady(true), unread)
    return () => clearTimeout(timer)
  }, [])
  return (
    <div data-testid="ask-again" className="space-y-2 border-t border-line pt-3">
      <p role="alert" className="max-w-md text-sm">
        {before.message}
      </p>
      <Button
        type="button"
        variant="secondary"
        aria-disabled={!ready || undefined}
        className="aria-disabled:cursor-not-allowed aria-disabled:opacity-50"
        onClick={() => {
          if (!ready) return
          before.again()
          onAgain()
        }}
      >
        Send another
      </Button>
    </div>
  )
}
