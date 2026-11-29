import '@testing-library/jest-dom/vitest'
import { configure } from '@testing-library/react'

// findBy and waitFor give up after 1 s by default, which a busy build machine overruns.
configure({ asyncUtilTimeout: 10_000 })
