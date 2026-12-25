import { type ReactNode, type RefObject, useRef } from 'react'
import { Dialog as RadixDialog } from 'radix-ui'
import { useOpener } from '@/lib/look'
import { beforeLosing } from '@/lib/unsaved'

interface DialogProps {
  open: boolean
  onOpenChange: (open: boolean) => void
  title: ReactNode
  description?: ReactNode
  children: ReactNode
}

export function Dialog({ open, onOpenChange, ...box }: DialogProps) {
  const content = useRef<HTMLDivElement>(null)
  return (
    <RadixDialog.Root
      open={open}
      onOpenChange={(next) => (next ? onOpenChange(true) : beforeLosing(() => onOpenChange(false), content.current))}
    >
      <RadixDialog.Portal>
        <RadixDialog.Overlay className="fixed inset-0 z-50 bg-ink/30 backdrop-blur-[2px]" />
        <DialogBox {...box} content={content} />
      </RadixDialog.Portal>
    </RadixDialog.Root>
  )
}

// Its own component because it is mounted as the dialog opens, which is when it can see where the focus was.
function DialogBox({
  title,
  description,
  children,
  content,
}: Omit<DialogProps, 'open' | 'onOpenChange'> & { content: RefObject<HTMLDivElement | null> }) {
  const giveBack = useOpener()
  return (
    <RadixDialog.Content
      ref={content}
      // These dialogs have no trigger of their own, so the focus would be left on the page.
      onCloseAutoFocus={(event) => {
        event.preventDefault()
        giveBack()
      }}
      // React sends a key pressed here to whatever the dialog was opened from; a panel behind would close as well.
      onKeyDown={(event) => event.stopPropagation()}
      className="fixed top-[10%] left-1/2 z-50 max-h-[80vh] w-[min(36rem,calc(100vw-2rem))] -translate-x-1/2 overflow-y-auto rounded-xl bg-surface-raised p-5 text-ink shadow-pop outline-none"
    >
      <RadixDialog.Title className="font-display text-2xl leading-tight">{title}</RadixDialog.Title>
      {description ? (
        <RadixDialog.Description className="mt-1 text-sm text-ink-secondary">{description}</RadixDialog.Description>
      ) : (
        <RadixDialog.Description className="sr-only">{title}</RadixDialog.Description>
      )}
      <div className="mt-4">{children}</div>
    </RadixDialog.Content>
  )
}
