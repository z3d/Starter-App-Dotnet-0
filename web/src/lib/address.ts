import { useNavigate, useSearch } from '@tanstack/react-router'

// For a filter, a tab or an internal id. Never for what was typed to find a person: the address is kept in the browser's history and in
// logs, where the next person at the computer reads it.
// A filter replaces the address; opening a record adds to it (back), so Back closes the record.
export function useSetAddress() {
  const navigate = useNavigate()
  return (changes: Record<string, string>, { back = false }: { back?: boolean } = {}) =>
    void navigate({
      to: '.',
      search: ((now: Record<string, unknown>) => {
        const next = { ...now }
        for (const [name, value] of Object.entries(changes)) next[name] = value || undefined
        return next
      }) as never,
      replace: !back,
      resetScroll: false,
      ignoreBlocker: true,
    })
}

export function useAddress(name: string, options?: { back?: boolean }) {
  const search = useSearch({ strict: false }) as Record<string, unknown>
  const set = useSetAddress()
  const held = search[name]
  const value = typeof held === 'string' || typeof held === 'number' ? String(held) : ''
  return [value, (next: string) => set({ [name]: next }, options)] as const
}
