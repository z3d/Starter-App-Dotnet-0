import { useQuery } from '@tanstack/react-query'
import { call, client } from '@/lib/api'
import type { AssistantArea, AssistantRoute, Proposal } from '@/lib/assistant'
import { type Context, type Step, filled } from '@/lib/journeys'
import { everyPage } from '@/lib/paged'

export function useAssistantRoutes(area: AssistantArea) {
  return useQuery({
    queryKey: ['assistant', 'routes', area],
    queryFn: () => call(client.GET('/api/v1/assistant/routes', { params: { query: { area } } })),
    staleTime: 30 * 60_000,
    select: (data) => data.routes ?? [],
  })
}

export function proposalFor(
  step: Step,
  routes: AssistantRoute[],
  context: Context,
): Extract<Proposal, { kind: 'request' }> | null {
  const route = routes.find((candidate) => candidate.method === step.method && candidate.path === step.path)
  if (!route) return null
  const { pathParams, body } = filled(step, context)
  return {
    kind: 'request',
    title: step.label,
    method: step.method,
    path: step.path,
    summary: route.summary ?? '',
    scope: route.scope ?? '',
    pathParams,
    body,
    fields: route.fields ?? [],
  }
}

// A list read by its path, for a pick-list; the path is one the product names, not one the generated types know.
export async function list(path: string, pathParams: Record<string, string> = {}): Promise<Record<string, unknown>[]> {
  const read = client.GET as unknown as (
    path: string,
    init: object,
  ) => Promise<{ data?: unknown; error?: unknown; response: Response }>
  // Most lists come a page at a time, and a choice is made from all of them; a short one comes whole.
  return everyPage(async (page) => {
    const found = (await call(read(path, { params: { path: pathParams, query: { page, pageSize: 100 } } }))) as
      Record<string, unknown>[] | { data?: Record<string, unknown>[]; hasMore?: boolean } | null
    return Array.isArray(found)
      ? { data: found, hasMore: false }
      : { data: found?.data ?? [], hasMore: found?.hasMore ?? false }
  })
}
