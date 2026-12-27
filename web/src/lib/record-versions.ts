import { useSyncExternalStore } from 'react'

// What this page's own saves did to the versions of the records it shows, as the API told it: "id:from:to", once for each record a save touched. A save is refused
// unless "from" still stood, so a chain of these holds nobody else's change.
const moves = new Map<string, { to: string; nth: number }>()
let count = 0
const listeners = new Set<() => void>()

export function noteVersions(header: string | null) {
  if (!header) return
  for (const move of header.split(',')) {
    const [id, from, to] = move.split(':')
    if (id && to) moves.set(`${id}:${from}`, { to, nth: ++count })
  }
  for (const listener of listeners) listener()
}

export const movesNoted = () => count

// The version itself, and each one our own saves took it to, by those told of after the given one. "" is a record that was not there yet.
export function ownVersions(id: string | null | undefined, version: string | null, after = 0): string[] {
  const chain = [version ?? '']
  for (;;) {
    const next = moves.get(`${id}:${chain.at(-1)}`)
    if (!next || next.nth <= after || chain.includes(next.to)) return chain
    chain.push(next.to)
  }
}

export const useMovesNoted = () =>
  useSyncExternalStore((listener) => {
    listeners.add(listener)
    return () => void listeners.delete(listener)
  }, movesNoted)
