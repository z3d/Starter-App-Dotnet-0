import { useRef } from 'react'

// A change that must happen once, however often it is pressed. The API does it once for one Idempotency-Key. After an answer that was lost
// nobody knows whether it was done, so the same thing asked again carries the same key; something else on the form is something else asked.
// An answer that it was done ends it: the next one, though alike, is another.
//
//   const once = useSentOnce()
//   mutationFn: () =>
//     once({ id: order.id, body: { quantity } }, (key, { id, body }) =>
//       call(client.POST(route, { params: { path: { id }, header: { 'Idempotency-Key': key } }, body })))
//
// What is asked is everything the request says, what it is about included, and nothing that changes by itself, such as the time. It is
// handed back, and the request is made of it alone, so nothing sent can differ under one key.
export function useSentOnce() {
  const last = useRef<{ asked: string; key: string } | null>(null)
  return async <A, T>(asked: A, send: (key: string, asked: A) => Promise<T>): Promise<T> => {
    const text = JSON.stringify(asked) ?? ''
    if (last.current?.asked !== text) last.current = { asked: text, key: crypto.randomUUID() }
    const { key } = last.current
    const answer = await send(key, asked)
    if (last.current?.key === key) last.current = null
    return answer
  }
}
