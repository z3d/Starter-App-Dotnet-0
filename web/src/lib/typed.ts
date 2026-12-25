// What people type or paste into a box, read the way they meant it.

// "$1,250.00", "1 250" and "1250.5" are amounts; "12,50", "1.234" and "ten" are not. Undefined means it cannot be read, never zero.
export function amountText(typed: string): string | undefined {
  const bare = typed.trim().replace(/^\$\s*/, '')
  if (!/^(\d+|\d{1,3}([, ]\d{3})+)(\.\d{1,2})?$/.test(bare)) return undefined
  return bare.replace(/[, ]/g, '')
}

// An amount to send. Number('') is 0, so an empty box would be saved as nothing owed or earned; this is sent as null, and the API asks for it.
export const amountSent = (text: string): number => (text === '' ? Number.NaN : Number(text))

export function amountShown(amount: string): string {
  if (amount === '' || Number.isNaN(Number(amount))) return amount
  const [whole = '0', cents = ''] = amount.split('.')
  return `${whole.replace(/\B(?=(\d{3})+$)/g, ',')}.${cents.padEnd(2, '0')}`
}

// A BSB or an account number as printed on a card or a bill: "999-001", "100 000 003".
export function digitsText(typed: string): string {
  return typed.replace(/[\s-]/g, '')
}
