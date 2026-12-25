import { type ComponentProps, type ReactNode, useState } from 'react'
import { Button } from './button'
import { Dialog } from './dialog'
import { Field, Input } from './field'
import { Form } from './form'

export function ConfirmButton({
  who,
  amount,
  consequence,
  action,
  keep = 'Keep it',
  reason: reasonLabel,
  also,
  onConfirm,
  children,
  ...button
}: Omit<ComponentProps<typeof Button>, 'onClick' | 'type'> & {
  who: string
  // Null when no money is in it, so that leaving it out is a decision.
  amount: string | null
  consequence: ReactNode
  // What the last button says it does: "Withdraw the report", never "OK".
  action: string
  keep?: string
  reason?: string
  // Whatever else it needs, such as the day it takes effect: the boxes, and what the Form is told about them.
  also?: { boxes: ReactNode; values: Record<string, unknown>; problems?: ComponentProps<typeof Form>['problems'] }
  onConfirm: (reason: string) => Promise<unknown>
}) {
  const [open, setOpen] = useState(false)
  const [reason, setReason] = useState('')
  const start = () => {
    setReason('')
    setOpen(true)
  }
  return (
    <>
      <Button variant="danger" {...button} type="button" onClick={start}>
        {children}
      </Button>
      <Dialog open={open} onOpenChange={setOpen} title={`${action}?`}>
        <Form
          data-testid="confirm"
          values={{ reason, ...also?.values }}
          problems={{
            reason: reasonLabel && !reason.trim() && 'Say why. It is kept with the record.',
            ...also?.problems,
          }}
          focusFirst={!!reasonLabel}
          onSubmit={async () => {
            await onConfirm(reason.trim())
            setOpen(false)
          }}
          onCancel={() => setOpen(false)}
          cancel={keep}
          action={action}
          tone="danger"
        >
          <p className="font-medium text-ink">
            {who}
            {amount === null ? null : <span className="ml-2 tnum">{amount}</span>}
          </p>
          <div className="text-sm text-ink-secondary">{consequence}</div>
          {reasonLabel ? (
            <Field label={reasonLabel} name="reason">
              <Input value={reason} maxLength={200} onChange={(event) => setReason(event.target.value)} />
            </Field>
          ) : null}
          {also?.boxes}
        </Form>
      </Dialog>
    </>
  )
}
