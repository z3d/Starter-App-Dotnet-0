import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '@/lib/api'
import { NetworkError } from '@/lib/connection'
import { Drawn, type Versioned } from './drawn'
import { Field, Input } from './field'
import { Form } from './form'

interface Customer extends Versioned {
  name: string
  email: string
}
const opened: Customer = { version: '1', name: 'Riverbend', email: 'old@example.test' }
const at = '2026-12-27T02:41:00Z'

function show(send: (seen: string | null) => Promise<{ version: string }> = () => Promise.resolve({ version: '2' })) {
  const readAgain = vi.fn(() => Promise.resolve())
  const page = (record: Customer) => (
    <Drawn
      record={record}
      fill={(of) => ({ name: of.name, email: of.email })}
      words={(of) => ({ Name: of.name, Email: of.email })}
      readAgain={readAgain}
    >
      {(drawn) => (
        <Form values={drawn.values} action="Save" onSubmit={() => drawn.save(() => send(drawn.version))}>
          <Field label="Name" name="name">
            <Input value={drawn.values.name} onChange={(e) => drawn.set({ name: e.target.value })} />
          </Field>
          <Field label="Email" name="email">
            <Input value={drawn.values.email} onChange={(e) => drawn.set({ email: e.target.value })} />
          </Field>
        </Form>
      )}
    </Drawn>
  )
  const { rerender } = render(page(opened))
  return {
    user: userEvent.setup(),
    readAgain,
    reads: (record: Partial<Customer>) => rerender(page({ ...opened, ...record })),
  }
}
const name = () => screen.getByLabelText('Name')
const email = () => screen.getByLabelText('Email')
const told = () => screen.getByTestId('changed-by-another')
const press = (label: string | RegExp) => screen.getByRole('button', { name: label })

describe('a record that changes under what is typed', () => {
  it.each([
    ['you', { changedByMe: true, changedAt: at }, /You made the last change, outside this form, on \d+ Dec 2026/],
    ['somebody else', { changedBy: 'Grace Ito', changedAt: at }, /Grace Ito made the last change, on \d+ Dec 2026/],
    ['nobody can say', {}, /cannot be saved over\.$/],
  ])('says who changed it: %s', async (_, by, words) => {
    const { user, reads } = show()
    await user.type(name(), ' Pty')
    reads({ version: '9', email: 'new@example.test', ...by })
    expect(told().querySelector('p')).toHaveTextContent(words)
    expect(screen.getByTestId('what-changed')).toHaveTextContent(
      'Email: now new@example.test. You have old@example.test.',
    )
    expect(name()).toHaveValue('Riverbend Pty')
  })

  it('does not say who, when an answer to this form was lost and the change may be its own', async () => {
    const { user, reads } = show(() => Promise.reject(new NetworkError('unreachable')))
    await user.type(name(), ' Pty')
    await user.click(press('Save'))
    await user.type(name(), ' Ltd')
    reads({ version: '2', name: 'Riverbend Pty', changedByMe: true, changedAt: at })
    expect(told()).not.toHaveTextContent('last change')
  })

  it('is not told of when what is on file is what is in the boxes', async () => {
    const { user, reads } = show(() => Promise.reject(new NetworkError('unreachable')))
    await user.type(name(), ' Pty')
    await user.click(press('Save'))
    reads({ version: '2', name: 'Riverbend Pty', changedByMe: true })
    expect(screen.queryByTestId('changed-by-another')).toBeNull()
  })

  it('gives the choice only where both changed one box, and keeps nobody’s old value either way', async () => {
    for (const [label, kept] of [
      [/^Take what is new/, 'Theirs'],
      ['Keep all that I typed', 'Riverbend Pty'],
    ] as const) {
      const { user, reads } = show()
      await user.type(name(), ' Pty')
      reads({ version: '9', name: 'Theirs', email: 'new@example.test' })
      await user.click(press(label))
      expect(name()).toHaveValue(kept)
      expect(email()).toHaveValue('new@example.test')
      document.body.innerHTML = ''
    }
    const { user, reads } = show()
    await user.type(name(), ' Pty')
    reads({ version: '9', email: 'new@example.test' })
    expect(screen.queryByRole('button', { name: 'Keep all that I typed' })).toBeNull()
  })

  it('is read again when the API refuses an older version', async () => {
    const { user, readAgain } = show(() => Promise.reject(new ApiError(409, { detail: 'Changed since.' }, null)))
    await user.type(name(), ' Pty')
    await user.click(press('Save'))
    expect(readAgain).toHaveBeenCalledTimes(1)
  })
})

it('stands on the version its own save made, and on what that put on file', async () => {
  const sent: (string | null)[] = []
  const { user, reads } = show((seen) => {
    sent.push(seen)
    return Promise.resolve({ version: String(sent.length + 1) })
  })
  await user.type(name(), ' Pty')
  await user.click(press('Save'))
  await user.type(name(), ' Ltd')
  await user.click(press('Save'))
  expect(sent).toEqual(['1', '2'])

  // Somebody else's, straight after it: the name is this form's own and is no longer news.
  await user.type(name(), '.')
  reads({ version: '9', name: 'Riverbend Pty Ltd', email: 'new@example.test', changedBy: 'Grace Ito' })
  expect(screen.getByTestId('what-changed')).toHaveTextContent(/^Email: now/)
  await user.click(press(/^Take what is new/))
  expect(name()).toHaveValue('Riverbend Pty Ltd.')
})

it('says nothing of what its own save put on file, though that is read before the save has answered', async () => {
  let answer = (_: { version: string }) => {}
  const { user, reads } = show(() => new Promise((done) => (answer = done)))
  await user.type(name(), ' Pty')
  await user.click(press('Save'))
  await user.type(name(), ' Ltd')
  reads({ version: '2', name: 'Riverbend Pty', changedByMe: true })
  expect(screen.queryByTestId('changed-by-another')).toBeNull()
  answer({ version: '2' })
  await waitFor(() => expect(press('Save')).not.toHaveAttribute('aria-disabled'))
  expect(screen.queryByTestId('changed-by-another')).toBeNull()
  expect(name()).toHaveValue('Riverbend Pty Ltd')
})
