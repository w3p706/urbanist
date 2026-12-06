import { test as base, expect, type BrowserContext, type Page } from '@playwright/test'
import { E2eApiClient } from './api-client'
import { loginViaApi, seedTabSession, type AuthSession } from './auth'

export interface OpenSessionPageOptions {
  tenantId?: string | null
  teamId?: string | null
}

export interface E2eFixtures {
  adminApi: E2eApiClient
  aliceSession: AuthSession
  bobSession: AuthSession
  aliceApi: E2eApiClient
  alicePage: Page
  openSessionPage: (session: AuthSession, options?: OpenSessionPageOptions) => Promise<Page>
}

export const test = base.extend<E2eFixtures>({
  adminApi: async ({ request }, use) => {
    const session = await loginViaApi(request, 'admin@example.com', 'Admin1234!')
    await use(new E2eApiClient(request, { token: session.token }))
  },

  aliceSession: async ({ request }, use) => {
    const session = await loginViaApi(request, 'alice@example.com', 'Demo1234!')
    await use(session)
  },

  bobSession: async ({ request }, use) => {
    const session = await loginViaApi(request, 'bob@example.com', 'Demo1234!')
    await use(session)
  },

  aliceApi: async ({ request, aliceSession }, use) => {
    await use(new E2eApiClient(request, { token: aliceSession.token }))
  },

  alicePage: async ({ context, aliceSession }, use) => {
    const page = await context.newPage()
    await seedTabSession(page, aliceSession)
    await use(page)
  },

  openSessionPage: async ({ browser }, use) => {
    const contexts: BrowserContext[] = []
    const open = async (session: AuthSession, options?: OpenSessionPageOptions): Promise<Page> => {
      const ctx = await browser.newContext()
      contexts.push(ctx)
      const page = await ctx.newPage()
      await seedTabSession(page, session, options)
      return page
    }
    await use(open)
    await Promise.all(contexts.map((c) => c.close()))
  },
})

export { expect }
export * from './api-client'
export * from './auth'
export * from './studio-helpers'
