import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, it } from 'vitest'
import { NetworkError } from '@/lib/connection'
import { useSentOnce } from '@/lib/sent-once'
import { Field, Input } from './field'
import { Form } from './form'

// The first press was done and its answer lost, and the balance has moved since. A double-click then must not be the warning and the
// second payment in one: nobody has read the words between the two clicks.
it('does not pay twice on a double-click when the first payment was done and its answer lost', async () => {
  const paid = new Set<string>()
  let lose = true
  const Repay = ({ balance }: { balance: number }) => {
    const once = useSentOnce('second-look-repay')
    const pay = () =>
      once(
        { loan: '1', amount: 400 },
        async (key) => {
          paid.add(key)
          if (lose) throw new NetworkError('timeout')
          return 'paid'
        },
        balance,
      )
    return (
      <Form values={{ amount: '400' }} onSubmit={pay} action="Pay it">
        <Field label="Amount" name="amount">
          <Input value="400" readOnly />
        </Field>
      </Form>
    )
  }
  const { rerender } = render(<Repay balance={15000} />)
  await userEvent.click(screen.getByRole('button', { name: 'Pay it' }))
  await waitFor(() => expect(screen.getByRole('alert')).toBeVisible())
  lose = false
  rerender(<Repay balance={14600} />)

  await userEvent.setup({ delay: 100 }).dblClick(screen.getByRole('button', { name: 'Pay it' }))

  expect(paid.size).toBe(1)
})
