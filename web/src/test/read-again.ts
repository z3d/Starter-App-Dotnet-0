import type { QueryClient } from '@tanstack/react-query'
import { act } from '@testing-library/react'

// Reads what is on the screen again, and waits for the screen to have it: the client tells its screens in a later turn than the read ends in.
export const readAgain = (queryClient: QueryClient) =>
  act(async () => {
    await queryClient.invalidateQueries()
    await new Promise((resolve) => setTimeout(resolve, 0))
  })
