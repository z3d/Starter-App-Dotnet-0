import { X } from 'lucide-react'
import { type ReactNode, useId } from 'react'
import { useAppears } from '@/lib/look'
import { beforeLosing } from '@/lib/unsaved'
import { cn } from '@/lib/utils'
import { Button } from './button'

export function Panel({
  title,
  description,
  onClose,
  className,
  children,
  'data-testid': testId,
}: {
  title: ReactNode
  description?: ReactNode
  onClose: () => void
  className?: string
  children: ReactNode
  'data-testid'?: string
}) {
  const box = useAppears<HTMLElement>()
  const titleId = useId()
  const close = () => beforeLosing(onClose, box.current)
  return (
    <section
      ref={box}
      tabIndex={-1}
      aria-labelledby={titleId}
      data-testid={testId}
      className={cn('card scroll-mt-16 scroll-mb-24 rounded-xl bg-surface p-5 outline-none md:scroll-my-6', className)}
      onKeyDown={(event) => {
        if (event.key !== 'Escape') return
        event.stopPropagation()
        close()
      }}
    >
      <div className="mb-4 flex items-start justify-between gap-4">
        <div className="min-w-0">
          <h2 id={titleId} className="font-display text-xl">
            {title}
          </h2>
          {description ? <p className="mt-1 max-w-2xl text-sm text-ink-secondary">{description}</p> : null}
        </div>
        <Button variant="ghost" size="icon" aria-label="Close" onClick={close}>
          <X className="size-4" />
        </Button>
      </div>
      {children}
    </section>
  )
}
