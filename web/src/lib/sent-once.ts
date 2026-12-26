import { ApiError } from './api'
import { whenAt } from './format'
import { unclear } from './refusal'
import { SentBefore } from './sent-before'

// A change that must happen once, however often it is pressed. The API does it once for one Idempotency-Key. After an answer that was lost
// nobody knows whether it was done, so the same thing asked again carries the same key; something else on the form is something else asked.
//
//   const once = useSentOnce('place-order')
//   mutationFn: () =>
//     once({ id: order.id, body: { quantity } }, (key, { id, body }) =>
//       call(client.POST(route, { params: { path: { id }, header: { 'Idempotency-Key': key } }, body })), product.stock)
//
// What is asked is the change's name and everything the request says, what it is about included, and nothing that changes by itself, such as
// the time. It is handed back, and the request is made of it alone, so nothing sent can differ under one key.
//
// The keys are held here and not by the panel: somebody who opens another record and comes back to one whose answer was lost asks the same thing.
// A key is for one change and not for every one like it, or next month's payment of the same amount would move nothing. It ends when the
// change is answered, done or refused, and after a day. With `standing`, what the change moves (a balance, a count of stock), it ends when that
// has moved too: the lost one may have been done, so the page says that first, and the next press is a new change.
interface Held {
  key: string
  at: number
  standing: string
}
const held = new Map<string, Held>()
const aDay = 24 * 60 * 60 * 1000

export function useSentOnce(change: string) {
  return async <A, T>(asked: A, send: (key: string, asked: A) => Promise<T>, standing?: unknown): Promise<T> => {
    const text = `${change} ${JSON.stringify(asked) ?? ''}`
    const stands = JSON.stringify(standing) ?? ''
    let mine = held.get(text)
    if (mine && Date.now() - mine.at >= aDay) mine = undefined
    if (mine && mine.standing !== stands) {
      held.delete(text)
      throw new SentBefore(
        `You asked for this on ${whenAt(new Date(mine.at).toISOString())} and no answer came. Things have moved since, so it may have been done. Look for it first. Press again only to do another.`,
      )
    }
    mine ??= { key: crypto.randomUUID(), at: Date.now(), standing: stands }
    held.set(text, mine)
    const end = () => {
      if (held.get(text) === mine) held.delete(text)
    }
    let answer: T
    try {
      answer = await send(mine.key, asked)
    } catch (error) {
      if (error instanceof ApiError && !unclear(error)) end()
      throw error
    }
    end()
    return answer
  }
}
