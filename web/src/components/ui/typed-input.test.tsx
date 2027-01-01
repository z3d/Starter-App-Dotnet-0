import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { describe, expect, it, vi } from 'vitest'
import { Field } from './field'
import { DigitsInput, MoneyInput } from './typed-input'

function Form({ onValue }: { onValue: (value: string) => void }) {
  const [amount, setAmount] = useState('')
  return (
    <>
      <Field label="Amount">
        <MoneyInput
          value={amount}
          onValueChange={(value) => {
            setAmount(value)
            onValue(value)
          }}
        />
      </Field>
      <button type="button" onClick={() => setAmount('')}>
        Clear
      </button>
    </>
  )
}

describe('MoneyInput', () => {
  it('takes what a bill prints, shows it tidily and can be cleared from outside', async () => {
    const onValue = vi.fn()
    render(<Form onValue={onValue} />)
    const box = screen.getByLabelText('Amount')

    await userEvent.type(box, '$1,250')
    expect(onValue).toHaveBeenLastCalledWith('1250')
    await userEvent.tab()
    expect(box).toHaveValue('1,250.00')
    await userEvent.click(screen.getByText('Clear'))
    expect(box).toHaveValue('')
  })

  it('says so beside the box when it cannot be read, keeps what was typed and gives no amount', async () => {
    const onValue = vi.fn()
    render(<Form onValue={onValue} />)
    const box = screen.getByLabelText('Amount')

    await userEvent.type(box, '12,50')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    await userEvent.tab()
    expect(screen.getByRole('alert')).toHaveTextContent('such as 1,250.00')
    expect(box).toHaveValue('12,50')
    expect(onValue).toHaveBeenLastCalledWith('')
  })
})

describe('DigitsInput', () => {
  it('takes spaces and hyphens, and leaves nothing for the browser to offer the next person', async () => {
    const onValue = vi.fn()
    function Box() {
      const [bsb, setBsb] = useState('')
      return (
        <DigitsInput
          aria-label="BSB"
          value={bsb}
          onValueChange={(value) => {
            setBsb(value)
            onValue(value)
          }}
        />
      )
    }
    render(<Box />)
    const box = screen.getByLabelText('BSB')

    await userEvent.type(box, '999-001')
    expect(box).toHaveValue('999-001')
    expect(onValue).toHaveBeenLastCalledWith('999001')
    expect(box).toHaveAttribute('autocomplete', 'off')
    expect(box).toHaveAttribute('inputmode', 'numeric')
  })
})

it('shows a held value it cannot read back, and says it cannot be read', () => {
  const { container, unmount } = render(<MoneyInput value="12.345" onValueChange={() => undefined} />)
  expect(container.querySelector('input')).toHaveValue('12.345')
  expect(container.querySelector('[data-unreadable]')).not.toBeNull()
  unmount()

  render(<DigitsInput value="999 001" onValueChange={() => undefined} />)
  expect(screen.getByRole('textbox')).toHaveValue('999 001')
})
