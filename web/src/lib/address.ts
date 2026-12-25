import { useNavigate, useSearch } from '@tanstack/react-router'

// A filter replaces the address; opening a record adds to it, so Back closes the record.
export function useAddress(name: string, { back = false }: { back?: boolean } = {}) {
  const search = useSearch({ strict: false }) as Record<string, unknown>
  const navigate = useNavigate()
  const held = search[name]
  const value = typeof held === 'string' || typeof held === 'number' ? String(held) : ''
  const choose = (next: string) =>
    void navigate({
      to: '.',
      search: ((now: Record<string, unknown>) => ({ ...now, [name]: next || undefined })) as never,
      replace: !back,
      resetScroll: false,
      ignoreBlocker: true,
    })
  return [value, choose] as const
}
