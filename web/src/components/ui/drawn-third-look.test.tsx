import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, it } from 'vitest'
import { ApiError } from '@/lib/api'
import { Drawn, type Drawing } from './drawn'
import { Field, Input } from './field'
import { Form } from './form'

interface Customer {
  name: string
  email: string
}
let onFile: { version: string } & Customer
let version = 9000

function Details({ drawn }: { drawn: Drawing<typeof onFile, Customer> }) {
  const { name, email } = drawn.values
  return (
    <Form
      values={{ name, email }}
      action="Save the details"
      onSubmit={() =>
        drawn.save(() => {
          if (drawn.version !== onFile.version)
            return Promise.reject(new ApiError(409, { detail: 'Changed since.' }, null))
          onFile = { ...onFile, name, email }
          return Promise.resolve({ version: String(++version) })
        })
      }
    >
      <Field label="Email" name="email">
        <Input value={email} onChange={(event) => drawn.set({ email: event.target.value })} />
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
    <Drawn
      record={read}
      fill={(of) => ({ name: of.name, email: of.email })}
      words={(of) => ({ Name: of.name, Email: of.email })}
      readAgain={() => Promise.resolve()}
    >
      {(drawn) => <Details drawn={drawn} />}
    </Drawn>
  )
  const { rerender } = render(page(onFile))
  const user = userEvent.setup()
  await user.type(screen.getByLabelText('Email'), 'x')

  onFile = { ...onFile, version: second, name: 'Riverbend Holdings' }
  if (isReadAgain) rerender(page(onFile))
  await user.click(screen.getByRole('button', { name: 'Save the details' }))

  expect(onFile.name).toBe('Riverbend Holdings')
})
