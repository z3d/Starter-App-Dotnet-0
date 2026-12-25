import { useInfiniteQuery } from '@tanstack/react-query'
import { useMemo } from 'react'

export interface PagedResponse<T> {
  data: T[]
  hasMore: boolean
}

export interface PagedList<T> {
  data: T[] | undefined
  isPending: boolean
  isFetched: boolean
  error: Error | null
  hasMore: boolean
  loadingMore: boolean
  loadMore: () => void
  retry: () => void
}

export function usePaged<T>(options: {
  queryKey: readonly unknown[]
  queryFn: (page: number) => Promise<PagedResponse<T>>
  enabled?: boolean
}): PagedList<T> {
  const query = useInfiniteQuery({
    queryKey: options.queryKey,
    queryFn: ({ pageParam }) => options.queryFn(pageParam),
    initialPageParam: 1,
    getNextPageParam: (last, all) => (last.hasMore ? all.length + 1 : undefined),
    enabled: options.enabled,
  })
  const pages = query.data?.pages
  const data = useMemo(() => pages?.flatMap((page) => page.data), [pages])
  return {
    data,
    isPending: query.isPending,
    isFetched: query.isFetched,
    error: query.error,
    hasMore: query.hasNextPage,
    loadingMore: query.isFetchingNextPage,
    loadMore: () => void query.fetchNextPage(),
    retry: () => void (query.isFetchNextPageError ? query.fetchNextPage() : query.refetch()),
  }
}

// For what is chosen from or added up, where the first page would be a silent cut: every page of the list.
export async function everyPage<T>(read: (page: number) => Promise<PagedResponse<T>>): Promise<T[]> {
  const all: T[] = []
  for (let page = 1; ; page++) {
    const { data, hasMore } = await read(page)
    all.push(...data)
    if (!hasMore) return all
  }
}

export function countLoaded(count: number, more: boolean) {
  return more ? `${count}+` : String(count)
}

export function listCount(list: Pick<PagedList<unknown>, 'data' | 'error' | 'hasMore'>, count: number) {
  if (list.data === undefined) return list.error ? 'Could not be read' : '…'
  return countLoaded(count, list.hasMore)
}
