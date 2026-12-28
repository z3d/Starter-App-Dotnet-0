import type { ReactNode } from 'react'
import { isGone } from '@/lib/held'
import { notAllowed } from '@/lib/refusal'
import { Button } from './button'
import { Callout, EmptyState } from './primitives'

export function NotRead({
  retry,
  children = 'This list could not be read, so it may not be empty.',
}: {
  retry: () => void
  children?: ReactNode
}) {
  return (
    <Callout tone="negative">
      {children}{' '}
      <Button size="sm" onClick={retry}>
        Try again
      </Button>
    </Callout>
  )
}

// In place of a page that holds no record (heldIn): "not found" is said only when that is what the API answered.
export function NoRecord({
  read,
  title,
  description,
  children,
}: {
  read: { error: Error | null; refetch: () => unknown }
  title: string
  description?: string
  children: ReactNode
}) {
  if (read.error && !isGone(read.error) && !notAllowed(read.error))
    return <NotRead retry={() => void read.refetch()}>{children}</NotRead>
  return <EmptyState title={title} description={description ?? read.error?.message} />
}
