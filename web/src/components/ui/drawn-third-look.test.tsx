import { act, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { expect, it } from 'vitest'
import { ApiError } from '@/lib/api'
import { noteVersions } from '@/lib/record-versions'
import { Drawn, type Drawing } from './drawn'
import { Field, Input } from './field'
import { Form } from './form'

interface Customer {
  name: string
  email: string
}
let onFile: { version: string } & Customer
let version = 9000

function Details({ drawn }: { drawn: Drawing<Customer> }) {
  const [email, setEmail] = useState(drawn.record.email)
  const { name } = drawn.record
  return (
    <Form
      values={{ name, email }}
      action="Save the details"
      onSubmit={() => {
        if (drawn.version !== onFile.version)
          return Promise.reject(new ApiError(409, { detail: 'Changed since.' }, null))
        onFile = { ...onFile, name, email }
        return Promise.resolve()
      }}
    >
      <Field label="Email" name="email">
        <Input value={email} onChange={(event) => setEmail(event.target.value)} />
      </Field>
    </Form>
  )
}

// Another act on the page renames the customer. Its answer names the new version before the customer is read again, or the reading fails.
// The details hold the old name, so sent under the new version they put it back, and nobody is told.
it.each([
  ['before the record is read again', false],
  ['once it has been', true],
])('does not put back an old name over this page’s own renaming, %s', async (_, isReadAgain) => {
  const [first, second] = [String(++version), String(++version)]
  onFile = { version: first, name: 'Riverbend', email: 'old@example.test' }
  const page = (read: typeof onFile) => (
    <Drawn id="7" record={read} version={read.version} readAt={1} boxes={(of) => ({ Name: of.name, Email: of.email })}>
      {(drawn) => <Details drawn={drawn} />}
    </Drawn>
  )
  const { rerender } = render(page(onFile))
  const user = userEvent.setup()
  await user.type(screen.getByLabelText('Email'), 'x')

  onFile = { ...onFile, version: second, name: 'Riverbend Holdings' }
  act(() => noteVersions(`7:${first}:${second}`))
  if (isReadAgain) rerender(page(onFile))
  await user.click(screen.getByRole('button', { name: 'Save the details' }))

  expect(onFile.name).toBe('Riverbend Holdings')
})
