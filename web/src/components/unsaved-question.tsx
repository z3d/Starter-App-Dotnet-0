import { useBlocker } from '@tanstack/react-router'
import { Button } from '@/components/ui/button'
import { Dialog } from '@/components/ui/dialog'
import { hasUnsaved, useAsking } from '@/lib/unsaved'

export function UnsavedQuestion() {
  const { then, answer } = useAsking()
  const leaving = useBlocker({
    shouldBlockFn: () => hasUnsaved(),
    enableBeforeUnload: () => hasUnsaved(),
    withResolver: true,
  })
  const blocked = leaving.status === 'blocked'
  const stay = () => {
    answer()
    leaving.reset?.()
  }
  const lose = () => {
    answer()
    if (blocked) leaving.proceed()
    else then?.()
  }
  return (
    <Dialog
      open={blocked || then !== null}
      onOpenChange={(open) => (open ? undefined : stay())}
      title="Leave without saving?"
      description="What you typed has not been sent, and it will be gone."
    >
      <div className="flex justify-end gap-2">
        <Button variant="primary" onClick={stay}>
          Go back to it
        </Button>
        <Button variant="danger" onClick={lose}>
          Leave and lose it
        </Button>
      </div>
    </Dialog>
  )
}
