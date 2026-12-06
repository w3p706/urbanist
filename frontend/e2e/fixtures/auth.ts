import { expect, type APIRequestContext, type BrowserContext, type Page } from '@playwright/test'
import type { AuthResponse } from '@/types/models'

const sessionCache = new Map<string, AuthResponse>()

export type AuthSession = AuthResponse

export async function loginViaApi(
  request: APIRequestContext,
  email: string,
  password: string,
  options?: { bypassCache?: boolean },
): Promise<AuthSession> {
  const cacheKey = `${email.toLowerCase()}::${password}`
  if (!options?.bypassCache) {
    const cached = sessionCache.get(cacheKey)
    if (cached) {
      return cached
    }
  }

  const response = await request.post('/api/auth/login', {
    data: { email, password },
  })
  if (!response.ok()) {
    expect(response.ok(), `API login failed for ${email}: ${response.status()} ${await response.text()}`).toBeTruthy()
  }
  const session = (await response.json()) as AuthResponse
  if (!options?.bypassCache) {
    sessionCache.set(cacheKey, session)
  }
  return session
}

export async function seedTabSession(
  target: BrowserContext | Page,
  session: AuthSession,
  options?: {
    tenantId?: string | null
    teamId?: string | null
  },
): Promise<void> {
  await target.addInitScript(
    ({ auth, tenantId, teamId }) => {
      if (window.sessionStorage.getItem('__ea_e2e_seeded') === '1') return
      window.sessionStorage.setItem('__ea_e2e_seeded', '1')
      window.sessionStorage.setItem('ea_auth_token', auth.token)
      if (auth.refreshToken) {
        window.sessionStorage.setItem('ea_refresh_token', auth.refreshToken)
      } else {
        window.sessionStorage.removeItem('ea_refresh_token')
      }
      window.sessionStorage.setItem('ea_auth_user', JSON.stringify(auth.user))
      window.sessionStorage.setItem('ea_last_user_id', auth.user.id)
      if (tenantId) {
        window.sessionStorage.setItem('ea_active_tenant_id', tenantId)
      }
      if (teamId) {
        window.sessionStorage.setItem('ea_active_team_id', teamId)
      } else if (auth.user.memberships && auth.user.memberships.length > 0) {
        window.sessionStorage.setItem('ea_active_team_id', auth.user.memberships[0].teamId)
      }
    },
    {
      auth: session,
      tenantId: options?.tenantId ?? null,
      teamId: options?.teamId ?? null,
    },
  )
}

export async function loginViaUi(
  page: Page,
  email: string,
  password: string,
  expectedUrl: RegExp = /\/projects(?:\?.*)?$/,
): Promise<void> {
  await page.goto('/login')
  await page.getByLabel('E-Mail-Adresse').fill(email)
  await page.getByLabel('Passwort', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Anmelden', exact: true }).click()
  await expect(page).toHaveURL(expectedUrl)
}
