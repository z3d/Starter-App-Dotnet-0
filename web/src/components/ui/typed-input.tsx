import { type ComponentProps, useId, useState } from 'react'
import { amountShown, amountText, digitsText } from '@/lib/typed'
import { Input } from './field'

type BoxProps = Omit<ComponentProps<'input'>, 'value' | 'onChange' | 'type'> & {
  value: string
  onValueChange: (value: string) => void
}

// An amount of money. It takes what a bill or a statement prints, and hands back plain digits ("1250.00"), or '' while it cannot be read.
export function MoneyInput({ value, onValueChange, onBlur, ...props }: BoxProps) {
  const [typed, setTyped] = useState(value === '' ? '' : amountShown(value))
  const [left, setLeft] = useState(false)
  const complaint = useId()
  const read = typed === '' ? '' : amountText(typed)
  // The form was cleared or filled from outside.
  if (amountShown(read ?? '') !== amountShown(value) && typed !== amountShown(value)) {
    setTyped(value === '' ? '' : amountShown(value))
    setLeft(false)
  }
  const unreadable = left && read === undefined

  return (
    <>
      <Input
        {...props}
        value={typed}
        inputMode="decimal"
        autoComplete="off"
        aria-invalid={unreadable || props['aria-invalid']}
        data-unreadable={read === undefined || undefined}
        aria-describedby={unreadable ? complaint : props['aria-describedby']}
        onChange={(event) => {
          setTyped(event.target.value)
          setLeft(false)
          onValueChange(event.target.value === '' ? '' : (amountText(event.target.value) ?? ''))
        }}
        onBlur={(event) => {
          setLeft(true)
          if (read) setTyped(amountShown(read))
          onBlur?.(event)
        }}
      />
      {unreadable ? (
        <span id={complaint} role="alert" className="block text-xs text-negative">
          Type an amount in dollars and cents, such as 1,250.00.
        </span>
      ) : null}
    </>
  )
}

// A BSB, an account number or another number read off a card: a number pad on a phone, spaces and hyphens taken, and nothing for the
// browser to offer to the next person who uses the machine.
export function DigitsInput({ value, onValueChange, ...props }: BoxProps) {
  const [typed, setTyped] = useState(value)
  if (digitsText(typed) !== value && typed !== value) setTyped(value)

  return (
    <Input
      {...props}
      value={typed}
      inputMode="numeric"
      autoComplete="off"
      onChange={(event) => {
        setTyped(event.target.value)
        onValueChange(digitsText(event.target.value))
      }}
    />
  )
}
