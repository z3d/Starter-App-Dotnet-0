import { describe, expect, it } from 'vitest'
import { answerFor } from './answer'
import { amountShown, amountSent, amountText, digitsText } from './typed'

describe('an amount as it is typed', () => {
  it.each([
    ['1250', '1250'],
    ['1,250.00', '1250.00'],
    ['$1,250.5', '1250.5'],
    [' $ 266,217.00 ', '266217.00'],
    ['1 250', '1250'],
    ['0.05', '0.05'],
  ])('%s is %s', (typed, amount) => expect(amountText(typed)).toBe(amount))

  it.each(['', 'ten', '1.234', '12,50', '1,25', '-5', '1..2', '5%', '1,2500'])('%s is not an amount', (typed) =>
    expect(amountText(typed)).toBeUndefined(),
  )

  it('reads back what it shows, for every amount to the cent', () => {
    for (let cents = 0; cents < 100_000_000; cents += 9_973) {
      const amount = (cents / 100).toFixed(2)
      expect(amountText(amountShown(amount))).toBe(amount)
    }
  })

  it('takes a number as it is printed on a card', () => {
    expect([digitsText('999-001'), digitsText('100 000 003')]).toEqual(['999001', '100000003'])
  })
})

describe('an answer', () => {
  it('is given only for what is on the screen now', () => {
    const check = { data: { id: 'c1' }, variables: { name: 'Sam', account: '100000002' } }
    expect(answerFor(check, { name: 'Sam', account: '100000002' })).toEqual({ id: 'c1' })
    expect(answerFor(check, { name: 'Sam', account: '100000001' })).toBeUndefined()
    expect(
      answerFor<{ id: string }, { name: string }>({ data: undefined, variables: undefined }, { name: '' }),
    ).toBeUndefined()
  })
})

it('sends an amount that is empty as no answer, never as zero', () => {
  expect(JSON.stringify([amountSent('1250.00'), amountSent('0'), amountSent('')])).toBe('[1250,0,null]')
})
