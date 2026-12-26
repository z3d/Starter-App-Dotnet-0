import { ApiError } from './api'
import { whenAt } from './format'
import { unclear } from './refusal'
import { SentBefore, takeDoneBefore } from './sent-before'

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
// A key is for one change and not for every one like it, or next month's payment of the same amount would move nothing. A change that is done
// ends it, and so does a day. A refusal ends it only when no answer was lost before: the API may turn a press away before it looks at the key
// (too many requests, a sign-in that ended, an account closed since), and that says nothing of the press before it.
//
// Pass `standing`, what the change moves (a balance, a count of stock), wherever the page has it, and undefined while it loads. When that has
// moved after a lost answer, the page says first that the change may have been done, and the next press is a new one. Where the API answers
// that a press was already done (Idempotency-Replayed), the page says when, and the next press is a new one too.
interface Held {
  key: string
  at: number
  // Null while the page does not know it yet.
  standing: string | null
  lost: boolean
  flying: number
}
const held = new Map<string, Held>()
const aDay = 24 * 60 * 60 * 1000

export function useSentOnce(change: string) {
  return async <A, T>(asked: A, send: (key: string, asked: A) => Promise<T>, standing?: unknown): Promise<T> => {
    const text = `${change} ${JSON.stringify(asked) ?? ''}`
    const stands = standing == null ? null : JSON.stringify(standing)
    let mine = held.get(text)
    if (mine && Date.now() - mine.at >= aDay) mine = undefined
    if (mine?.lost && stands !== null && mine.standing !== null && mine.standing !== stands) {
      held.delete(text)
      throw new SentBefore(
        `You asked for this on ${whenAt(new Date(mine.at).toISOString())} and no answer came. It may have been done since: look for it first. Send another only if you want it done twice.`,
      )
    }
    mine ??= { key: crypto.randomUUID(), at: Date.now(), standing: null, lost: false, flying: 0 }
    mine.standing ??= stands
    held.set(text, mine)
    const end = () => {
      if (held.get(text) === mine) held.delete(text)
    }
    mine.flying++
    let answer: T
    try {
      answer = await send(mine.key, asked)
    } catch (error) {
      mine.flying--
      if (!(error instanceof ApiError) || unclear(error)) mine.lost = true
      else if (!mine.lost && mine.flying === 0) end()
      throw error
    }
    mine.flying--
    end()
    const before = takeDoneBefore(mine.key)
    if (before) throw before
    return answer
  }
}
