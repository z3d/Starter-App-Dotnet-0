import { ApiError } from '@/lib/api'

type Read<T> = { data: T | undefined; error: Error | null }

export const isGone = (error: unknown) => error instanceof ApiError && error.status === 404

// A record is read again after every save, and a read that fails then must not take the page away: only a 404 says it is gone.
export const heldIn = <T>(read: Read<T>): T | undefined => (isGone(read.error) ? undefined : read.data)
