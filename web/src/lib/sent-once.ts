import { ApiError } from './api'
import { whenAt } from './format'
import { unclear } from './refusal'
import { lostElsewhere, tellOthers } from './sent-elsewhere'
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
// The keys are held here and not by the panel, and that of a lost answer for the other tabs and a reload too (sent-elsewhere.ts): somebody who opens another record and comes back to one whose answer was lost asks the same thing.
// A key is for one change and not for every one like it, or next month's payment of the same amount would move nothing. A change that is done
// ends it, and so does a day. A refusal ends it only when no answer was lost before: the API may turn a press away before it looks at the key
// (too many requests, a sign-in that ended, an account closed since), and that says nothing of the press before it.
//
// Pass `standing`, what the change moves (a balance, a count of stock), wherever the page has it, and undefined while it loads. When that has
// moved after a lost answer the change may have been done, and where the API answers that a press was already done (Idempotency-Replayed) it was:
// either way the page asks (SentBefore), and only the answer to that question makes the next press a new change. `what` begins the question: what
// was asked, in the person's words, and how much ("Repaying $400.00").
interface Held {
  key: string
  at: number
  // Null while the page does not know it yet.
  standing: string | null
  lost: boolean
  // The question that was put to the person and not answered yet.
  asking?: SentBefore
  flying: number
  // Whether another tab, or this page before it was loaded again, lost the answer to the same thing.
  asked: Promise<void>
}
const held = new Map<string, Held>()
const aDay = 24 * 60 * 60 * 1000

export function useSentOnce(change: string) {
  return async <A, T>(
    asked: A,
    send: (key: string, asked: A) => Promise<T>,
    standing?: unknown,
    what = 'This',
  ): Promise<T> => {
    const text = `${change} ${JSON.stringify(asked) ?? ''}`
    const stands = standing == null ? null : JSON.stringify(standing)
    let mine = held.get(text)
    if (mine && Date.now() - mine.at >= aDay) mine = undefined
    const release = () => held.delete(text)
    if (mine?.asking) throw mine.asking
    if (mine?.lost && stands !== null && mine.standing !== null && mine.standing !== stands) {
      mine.asking = new SentBefore(
        `${what} was asked for on ${whenAt(new Date(mine.at).toISOString())} and no answer came, so it may have been done. Look for it first. Do it again?`,
        release,
      )
      throw mine.asking
    }
    if (!mine) {
      const fresh: Held = {
        key: crypto.randomUUID(),
        at: Date.now(),
        standing: null,
        lost: false,
        flying: 0,
        asked: lostElsewhere(text).then((lost) => void (lost && Object.assign(fresh, lost, { lost: true }))),
      }
      mine = fresh
    }
    mine.standing ??= stands
    held.set(text, mine)
    const end = async () => {
      if (held.get(text) === mine) held.delete(text)
      if (mine.lost) await tellOthers(text, null)
    }
    mine.flying++
    await mine.asked
    let answer: T
    try {
      answer = await send(mine.key, asked)
    } catch (error) {
      mine.flying--
      if (!(error instanceof ApiError) || unclear(error)) {
        mine.lost = true
        await tellOthers(text, { key: mine.key, at: mine.at })
      } else if (!mine.lost && mine.flying === 0) await end()
      throw error
    }
    mine.flying--
    await end()
    const before = takeDoneBefore(mine.key)
    if (before) {
      mine.asking = new SentBefore(
        `${what} was already done, on ${before}. Nothing was done now. Do it again?`,
        release,
      )
      held.set(text, mine)
      throw mine.asking
    }
    return answer
  }
}
