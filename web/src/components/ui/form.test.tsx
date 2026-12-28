import { Button } from './button'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { describe, expect, it, vi } from 'vitest'
import { ApiError, type ProblemDetails } from '@/lib/api'
import { NetworkError } from '@/lib/connection'
import { SentBefore } from '@/lib/sent-before'
import { hasUnsaved } from '@/lib/unsaved'
import { ConfirmButton } from './confirm'
import { Field, Input } from './field'
import { Form } from './form'
import { type PickedRecord, RecordPicker } from './record-picker'
import { MoneyInput } from './typed-input'

const refusal = (problem: ProblemDetails, status = 400) => new ApiError(status, problem, null)

function Customer({
  save,
  blocked,
  focusFirst,
  clears = false,
}: {
  save: () => Promise<unknown>
  blocked?: string
  focusFirst?: boolean
  clears?: boolean
}) {
  const [name, setName] = useState('')
  const [postcode, setPostcode] = useState('')
  const [owed, setOwed] = useState('')
  return (
    <Form
      values={{ name, postcode, owed }}
      problems={{ name: !name.trim() && 'Give the name.', owed: !owed && 'Give what is owed.' }}
      onSubmit={async () => {
        await save()
        if (clears) {
          setName('')
          setPostcode('')
          setOwed('')
        }
      }}
      action="Save the customer"
      blocked={blocked}
      focusFirst={focusFirst}
    >
      <Field label="Kind">
        <Input value="Person" readOnly />
      </Field>
      <Field label="Name" name="name">
        <Input value={name} onChange={(e) => setName(e.target.value)} />
      </Field>
      <Field label="Postcode" name="postcode">
        <Input autoComplete="off" inputMode="numeric" value={postcode} onChange={(e) => setPostcode(e.target.value)} />
      </Field>
      <Field label="Owed" name="owed">
        <MoneyInput value={owed} onValueChange={setOwed} />
      </Field>
    </Form>
  )
}
const box = (name: string) => screen.getByRole('textbox', { name: new RegExp(`^${name}`) })
const button = () => screen.getByRole('button', { name: 'Save the customer' })
const fill = async () => {
  await userEvent.type(box('Name'), 'Kim')
  await userEvent.type(box('Owed'), '12.50')
}

describe('Form', () => {
  it('starts in the first empty box, or leaves the focus alone when it was there all along', () => {
    const { unmount } = render(<Customer save={vi.fn()} />)
    expect(box('Name')).toHaveFocus()
    unmount()
    render(<Customer save={vi.fn()} focusFirst={false} />)
    expect(document.body).toHaveFocus()
  })

  it('answers a press too early at each box, goes to the first, and sends nothing', async () => {
    const save = vi.fn()
    render(<Customer save={save} />)
    expect(screen.queryByText('Give the name.')).not.toBeInTheDocument()
    await userEvent.click(button())

    expect(screen.getByText('Give the name.')).toBeInTheDocument()
    expect(screen.getByText('Give what is owed.')).toBeInTheDocument()
    expect(box('Name')).toHaveFocus()
    expect(box('Name')).toBeInvalid()
    expect(box('Owed')).toBeInvalid()
    expect(button()).toHaveAccessibleDescription('Not sent. 2 things need an answer above.')
    expect(save).not.toHaveBeenCalled()

    await userEvent.type(box('Name'), 'Kim')
    expect(screen.queryByText('Give the name.')).not.toBeInTheDocument()
  })

  it('is sent by Enter, and once however often it is pressed', async () => {
    let answer = () => {}
    const save = vi.fn(() => new Promise<void>((resolve) => (answer = resolve)))
    render(<Customer save={save} />)
    await fill()
    await userEvent.keyboard('{Enter}{Enter}')
    await userEvent.dblClick(button())
    expect(save).toHaveBeenCalledOnce()

    answer()
    await waitFor(() => expect(button()).not.toHaveAttribute('aria-disabled'))
    await userEvent.click(button())
    expect(save).toHaveBeenCalledOnce()
    expect(screen.getByRole('alert')).toHaveTextContent('That was saved already.')

    await userEvent.type(box('Name'), 'berley')
    await userEvent.click(button())
    expect(save).toHaveBeenCalledTimes(2)
    answer()
  })

  it('can send the same words again when the form was emptied in between', async () => {
    const save = vi.fn(() => Promise.resolve())
    render(<Customer save={save} clears />)
    for (const time of [1, 2]) {
      await fill()
      await userEvent.keyboard('{Enter}')
      await waitFor(() => expect(save).toHaveBeenCalledTimes(time))
      await waitFor(() => expect(box('Name')).toHaveValue(''))
    }
  })

  it("puts the server's refusal beside its box and clears nothing", async () => {
    const save = vi.fn(() =>
      Promise.reject(
        refusal({ errors: { 'Address.Postcode': ['Postcode must be four digits.'], Tier: ['No such tier.'] } }),
      ),
    )
    render(<Customer save={save} />)
    await fill()
    await userEvent.type(box('Postcode'), '40512{Enter}')

    expect(await screen.findByText('Postcode must be four digits.')).toBeInTheDocument()
    await waitFor(() => expect(box('Postcode')).toHaveFocus())
    expect(box('Postcode')).toBeInvalid()
    expect(button()).toHaveAccessibleDescription('No such tier.')
    expect(box('Name')).toHaveValue('Kim')
    expect(box('Owed')).toHaveValue('12.50')

    await userEvent.type(box('Postcode'), '{Backspace}')
    expect(screen.queryByText('Postcode must be four digits.')).not.toBeInTheDocument()
  })

  it.each([
    [refusal({ title: 'Conflict' }, 409), /clashes with something already recorded/],
    [refusal({ title: 'Conflict', detail: 'INV-1 is paid already.' }, 409), /^INV-1 is paid already\.$/],
    [new NetworkError('timeout'), /may or may not have been saved/],
  ])('says beside the button what a refusal of the whole form means', async (error, words) => {
    render(<Customer save={() => Promise.reject(error)} />)
    await fill()
    await userEvent.keyboard('{Enter}')
    await waitFor(() => expect(screen.getByTestId('form-note')).toHaveTextContent(words))
  })

  it('says why it cannot be sent at all, and does not send', async () => {
    const save = vi.fn()
    render(<Customer save={save} blocked="Only the owner changes a customer." />)
    await fill()
    await userEvent.keyboard('{Enter}')
    await userEvent.click(button())
    expect(button()).toHaveAccessibleDescription('Only the owner changes a customer.')
    expect(save).not.toHaveBeenCalled()
  })

  it('counts as unsaved from the first letter until it is saved or gone', async () => {
    const { unmount } = render(<Customer save={() => Promise.resolve()} />)
    expect(hasUnsaved()).toBe(false)
    await fill()
    expect(hasUnsaved()).toBe(true)
    await userEvent.keyboard('{Enter}')
    await waitFor(() => expect(hasUnsaved()).toBe(false))
    await userEvent.type(box('Name'), 'x')
    expect(hasUnsaved()).toBe(true)
    unmount()
    expect(hasUnsaved()).toBe(false)
  })
})

function Order({ place, add }: { place: () => Promise<unknown>; add: (name: string) => Promise<PickedRecord> }) {
  const [who, setWho] = useState<PickedRecord | null>(null)
  const [quantity, setQuantity] = useState('')
  return (
    <QueryClientProvider client={new QueryClient()}>
      <Form
        values={{ customerId: who?.id, quantity }}
        problems={{ customerId: !who && 'Choose the customer.' }}
        onSubmit={place}
        action="Place the order"
      >
        <Field label="Quantity" name="quantity">
          <Input value={quantity} onChange={(e) => setQuantity(e.target.value)} />
        </Field>
        <RecordPicker
          label="Customer"
          name="customerId"
          value={who}
          onChange={setWho}
          records={{ data: [{ id: '1', label: 'Sam Banksia', detail: 'Cairns' }], error: null }}
          add={{
            label: 'Add a customer',
            form: (typed, made, cancel) => <NewCustomer typed={typed} add={add} made={made} cancel={cancel} />,
          }}
        />
      </Form>
    </QueryClientProvider>
  )
}
function NewCustomer({
  typed,
  add,
  made,
  cancel,
}: {
  typed: string
  add: (name: string) => Promise<PickedRecord>
  made: (record: PickedRecord) => void
  cancel: () => void
}) {
  const [name, setName] = useState(typed)
  return (
    <Form values={{ name }} onSubmit={async () => made(await add(name))} action="Add them" onCancel={cancel}>
      <Field label="Name" name="name">
        <Input value={name} onChange={(e) => setName(e.target.value)} />
      </Field>
    </Form>
  )
}

describe('a record made from inside a form', () => {
  it('is chosen when it is made, with the form behind it kept and not sent', async () => {
    const place = vi.fn(() => Promise.resolve())
    const add = vi.fn((name: string) => Promise.resolve({ id: '9', label: name }))
    render(<Order place={place} add={add} />)
    await userEvent.type(box('Quantity'), '3')
    await userEvent.type(screen.getByRole('combobox'), 'Riverbend')
    await userEvent.keyboard('{Enter}')

    expect(await screen.findByRole('dialog', { name: 'Add a customer' })).toBeInTheDocument()
    expect(box('Name')).toHaveValue('Riverbend')
    await userEvent.type(box('Name'), ' Scouts{Enter}')

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(add).toHaveBeenCalledExactlyOnceWith('Riverbend Scouts')
    expect(place).not.toHaveBeenCalled()
    expect(screen.getByRole('combobox')).toHaveValue('Riverbend Scouts')
    await waitFor(() => expect(screen.getByRole('combobox')).toHaveFocus())
    expect(box('Quantity')).toHaveValue('3')

    await userEvent.keyboard('{Enter}')
    await waitFor(() => expect(place).toHaveBeenCalledOnce())
  })

  it('is offered after the ones that match, and backing out keeps the form', async () => {
    render(<Order place={vi.fn()} add={vi.fn()} />)
    await userEvent.type(screen.getByRole('combobox'), 'cairns')
    expect(screen.getAllByRole('option').map((o) => o.textContent)).toEqual([
      'Sam BanksiaCairns',
      'Add a customer: “cairns”',
    ])
    await userEvent.keyboard('{ArrowUp}{Enter}')
    await userEvent.click(await screen.findByRole('button', { name: 'Cancel' }))
    await waitFor(() => expect(screen.getByRole('combobox')).toHaveFocus())
    expect(screen.getByRole('combobox')).toHaveValue('cairns')
  })

  it("the form says at the picker's box what is missing there", async () => {
    render(<Order place={vi.fn()} add={vi.fn()} />)
    await userEvent.click(screen.getByRole('button', { name: 'Place the order' }))
    expect(screen.getByText('Choose the customer.')).toBeInTheDocument()
    expect(screen.getByRole('combobox')).toHaveFocus()
  })
})

it('a dialog opened from inside a form neither sends the form nor counts as typing in it', async () => {
  const place = vi.fn(() => Promise.resolve())
  const drop = vi.fn(() => Promise.resolve())
  render(
    <Form values={{}} onSubmit={place} action="Place the order">
      <ConfirmButton
        who="Kim"
        amount={null}
        consequence="It goes."
        action="Drop the line"
        reason="Why"
        onConfirm={drop}
      >
        Drop
      </ConfirmButton>
    </Form>,
  )
  await userEvent.click(screen.getByRole('button', { name: 'Drop' }))
  await userEvent.type(screen.getByRole('textbox', { name: /^Why/ }), 'Not wanted{Enter}')
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  expect(drop).toHaveBeenCalledExactlyOnceWith('Not wanted')
  expect(place).not.toHaveBeenCalled()
  expect(hasUnsaved()).toBe(false)
})

it('puts a refusal of one line of several beside that line, until that line changes', async () => {
  const save = () => Promise.reject(refusal({ errors: { 'Lines[1].Amount': ['More than is owed.'] } }))
  function Lines() {
    const [lines, setLines] = useState([{ amount: '1' }, { amount: '2' }])
    return (
      <Form values={{ lines }} onSubmit={save} action="Save">
        {lines.map((line, i) => (
          <Field key={i} label={`Line ${i + 1}`} name={`lines.${i}.amount`}>
            <Input
              value={line.amount}
              onChange={(e) => setLines(lines.map((l, n) => (n === i ? { amount: e.target.value } : l)))}
            />
          </Field>
        ))}
      </Form>
    )
  }
  render(<Lines />)
  await userEvent.click(screen.getByRole('button', { name: 'Save' }))
  await waitFor(() => expect(box('Line 2')).toHaveFocus())
  expect(box('Line 2')).toBeInvalid()
  expect(box('Line 1')).toBeValid()
  await userEvent.type(box('Line 1'), '5')
  expect(screen.getByText('More than is owed.')).toBeInTheDocument()
  await userEvent.type(box('Line 2'), '5')
  expect(screen.queryByText('More than is owed.')).not.toBeInTheDocument()
})

it('asks the browser to keep nothing typed in a staff form', () => {
  render(<Customer save={vi.fn()} />)
  expect(screen.getByLabelText('Name').closest('form')).toHaveAttribute('autocomplete', 'off')
})

it('sends nothing while an amount cannot be read, for a box that may be left empty too', async () => {
  const save = vi.fn(() => Promise.resolve())
  function Optional() {
    const [set, setSet] = useState('')
    return (
      <Form values={{ set }} onSubmit={save} action="Accept">
        <Field label="A premium of your own" name="set">
          <MoneyInput value={set} onValueChange={setSet} />
        </Field>
      </Form>
    )
  }
  render(<Optional />)
  const premium = screen.getByRole('textbox')
  await userEvent.type(premium, 'about four thousand{Enter}')
  expect(save).not.toHaveBeenCalled()
  expect(screen.getByTestId('form-note')).toHaveTextContent('An amount above cannot be read')
  expect(screen.getByText(/Type an amount in dollars and cents/)).toBeInTheDocument()
  expect(premium).toHaveFocus()

  await userEvent.clear(premium)
  await userEvent.keyboard('{Enter}')
  await waitFor(() => expect(save).toHaveBeenCalledOnce())
})

it('does not take the focus from a box as the button goes down, so words appearing under the box cannot lose the press', async () => {
  render(<Customer save={vi.fn()} />)
  const owed = screen.getByLabelText('Owed')
  await userEvent.type(owed, 'lots')
  await userEvent.pointer({ keys: '[MouseLeft>]', target: screen.getByRole('button', { name: 'Save the customer' }) })
  expect(owed).toHaveFocus()
  expect(screen.queryByText(/Type an amount in dollars and cents/)).not.toBeInTheDocument()
})

it('is sent by Enter, which presses no other button in it', async () => {
  const save = vi.fn(() => Promise.resolve())
  const other = vi.fn()
  render(
    <Form values={{}} onSubmit={save} action="Save">
      <Button onClick={other}>Something else</Button>
      <input aria-label="Name" />
    </Form>,
  )
  await userEvent.type(screen.getByLabelText('Name'), 'Sam{Enter}')
  await waitFor(() => expect(save).toHaveBeenCalledOnce())
  expect(other).not.toHaveBeenCalled()
})

it('asks before it does again what was done, in a place of its own, and is deaf for a second', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true })
  const user = userEvent.setup({ advanceTimers: (ms) => vi.advanceTimersByTime(ms) })
  const again = vi.fn()
  const save = vi
    .fn()
    .mockRejectedValueOnce(new SentBefore('This was already done, on 26 Dec 2026, 3:14 pm. Do it again?', again))
    .mockResolvedValue(undefined)
  const Repeat = () => {
    const [amount, setAmount] = useState('10')
    return (
      <Form values={{ amount }} onSubmit={save} action="Pay it">
        <Field label="Amount" name="amount">
          <Input value={amount} onChange={(event) => setAmount(event.target.value)} />
        </Field>
      </Form>
    )
  }
  render(<Repeat />)
  const pay = screen.getByRole('button', { name: 'Pay it' })
  await user.click(pay)
  expect(await screen.findByRole('alert')).toHaveTextContent('already done, on 26 Dec 2026, 3:14 pm')

  const another = screen.getByRole('button', { name: 'Send another' })
  // Below it, so it neither takes its place nor moves it.
  expect(pay.compareDocumentPosition(another) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  await user.click(pay)
  await user.click(another)
  expect(save).toHaveBeenCalledTimes(1)

  await user.type(screen.getByLabelText('Amount'), '0')
  expect(screen.queryByRole('button', { name: 'Send another' })).not.toBeInTheDocument()
  await user.type(screen.getByLabelText('Amount'), '{Backspace}')
  act(() => vi.advanceTimersByTime(1000))
  await user.click(screen.getByRole('button', { name: 'Send another' }))
  await waitFor(() => expect(save).toHaveBeenCalledTimes(2))
  expect(again).toHaveBeenCalledTimes(1)
  vi.useRealTimers()
})

it('says in words what is wrong with a box that is not on the screen', async () => {
  render(
    <Form values={{}} problems={{ gone: 'Give the days.' }} onSubmit={vi.fn()} action="Save">
      <Field name="here" label="Here">
        <Input />
      </Field>
    </Form>,
  )
  await userEvent.click(screen.getByRole('button', { name: 'Save' }))
  expect(screen.getByTestId('form-note')).toHaveTextContent('Give the days.')
})

it('opens the folded part an amount that cannot be read is in', async () => {
  const { container } = render(
    <Form values={{}} onSubmit={vi.fn()} action="Save">
      <details>
        <Field name="price" label="Price">
          <MoneyInput value="" onValueChange={() => undefined} />
        </Field>
      </details>
    </Form>,
  )
  await userEvent.type(container.querySelector('input')!, 'ten')
  await userEvent.click(screen.getByRole('button', { name: 'Save' }))
  expect(container.querySelector('details')).toHaveAttribute('open')
})
