import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Field, Input } from '@/components/ui/field'
import { Form } from '@/components/ui/form'
import type { PickedRecord } from '@/components/ui/record-picker'
import { call, client } from '@/lib/api'
import type { Full, Schemas } from '@/lib/types'

export type Customer = Full<Schemas['CustomerDto']>

export const asPicked = (customer: Customer): PickedRecord => ({
  id: String(customer.id),
  label: customer.name,
  detail: customer.email,
})

export const readCustomers = (page: number, search: string, pageSize = 10) =>
  call(client.GET('/api/v1/customers', { params: { query: { page, pageSize, search: search || undefined } } }))

export async function findCustomers(search: string) {
  const { data, hasMore } = await readCustomers(1, search)
  return { data: data.map(asPicked), hasMore }
}

export function NewCustomer({
  name: startName,
  email: startEmail = '',
  made,
  send = (run) => run(),
  onCancel,
  focusFirst,
  className,
}: {
  name: string
  email?: string
  made: (customer: Customer) => void
  send?: (run: () => Promise<Customer>) => Promise<Customer>
  onCancel?: () => void
  focusFirst?: boolean
  className?: string
}) {
  const queryClient = useQueryClient()
  const [name, setName] = useState(startName)
  const [email, setEmail] = useState(startEmail)
  return (
    <Form
      className={className}
      focusFirst={focusFirst}
      tone="accent"
      values={{ name, email }}
      problems={{ name: !name.trim() && 'Give the name.', email: !email.trim() && 'Give the email address.' }}
      onSubmit={async () => {
        made(await send(() => call(client.POST('/api/v1/customers', { body: { name, email } }))))
        void queryClient.invalidateQueries({ queryKey: ['customers'] })
      }}
      onCancel={onCancel}
      action="Create the customer"
    >
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Name" name="name">
          <Input autoComplete="off" value={name} onChange={(e) => setName(e.target.value)} />
        </Field>
        <Field label="Email" name="email">
          <Input autoComplete="off" inputMode="email" value={email} onChange={(e) => setEmail(e.target.value)} />
        </Field>
      </div>
    </Form>
  )
}
