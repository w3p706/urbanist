import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'

const localMock = new Map<string, string>()
Object.defineProperty(globalThis, 'localStorage', {
  value: {
    getItem: (key: string) => localMock.get(key) ?? null,
    setItem: (key: string, value: string) => {
      localMock.set(key, value)
    },
    removeItem: (key: string) => {
      localMock.delete(key)
    },
    clear: () => localMock.clear(),
  },
  configurable: true,
})

const sessionMock = new Map<string, string>()
Object.defineProperty(globalThis, 'sessionStorage', {
  value: {
    getItem: (key: string) => sessionMock.get(key) ?? null,
    setItem: (key: string, value: string) => {
      sessionMock.set(key, value)
    },
    removeItem: (key: string) => {
      sessionMock.delete(key)
    },
    clear: () => sessionMock.clear(),
  },
  configurable: true,
})

const mockFetch = vi.fn()
Object.defineProperty(globalThis, 'fetch', {
  value: mockFetch,
  configurable: true,
})

import { ApiError, api } from '@/services/api'
import { REFRESH_TOKEN_STORAGE_KEY, TOKEN_STORAGE_KEY } from '@/services/authSession'
import { installSessionLifecycle } from '@/services/sessionLifecycle'
import { useAuthStore } from '@/stores/auth'
import { isJwtExpired, isJwtExpiringSoon, parseJwtExpMs } from '@/utils/jwt'
import type { AuthResponse, UserDto } from '@/types/models'

function makeJwt(expSeconds: number): string {
  const header = btoa(JSON.stringify({ alg: 'HS256', typ: 'JWT' }))
  const payload = btoa(JSON.stringify({ sub: 'user-1', exp: expSeconds }))
  return `${header}.${payload}.sig`
}

const sampleUser: UserDto = {
  id: 'user-1',
  email: 'alice@example.com',
  displayName: 'Alice Weber',
  isSuperAdmin: false,
  memberships: [{ teamId: 'team-1', teamName: 'EA', role: 'Editor' }],
  aiAudience: 'EnterpriseArchitect',
}

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
}

describe('JWT expiry helpers and silent session refresh', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    sessionMock.clear()
    mockFetch.mockReset()
  })

  it('parses JWT exp timestamps and leaves non-JWT test tokens unaffected', () => {
    const nowMs = 1_700_000_000_000
    const token = makeJwt(1_700_000_060) // expires in 60s
    expect(parseJwtExpMs(token)).toBe(1_700_000_060_000)
    expect(isJwtExpiringSoon(token, 120_000, nowMs)).toBe(true)
    expect(isJwtExpired(token, 0, nowMs)).toBe(false)
    expect(isJwtExpired(token, 0, nowMs + 61_000)).toBe(true)

    expect(parseJwtExpMs('plain-test-token')).toBeNull()
    expect(isJwtExpiringSoon('plain-test-token', 120_000, nowMs)).toBe(false)
  })

  it('silently refreshes an expired JWT once across concurrent requests and updates auth store', async () => {
    const auth = useAuthStore()
    const expiredJwt = makeJwt(Math.floor(Date.now() / 1000) - 3600)
    const freshJwt = makeJwt(Math.floor(Date.now() / 1000) + 43200)

    auth.applyAuthResponse({
      token: expiredJwt,
      refreshToken: 'refresh-1',
      user: sampleUser,
    })

    const refreshedPayload: AuthResponse = {
      token: freshJwt,
      refreshToken: 'refresh-2',
      user: sampleUser,
    }

    mockFetch.mockImplementation(async (url: string, init?: RequestInit) => {
      if (url === '/api/auth/refresh') {
        return jsonResponse(refreshedPayload, 200)
      }
      const authHeader = new Headers(init?.headers).get('Authorization')
      expect(authHeader).toBe(`Bearer ${freshJwt}`)
      return jsonResponse(sampleUser, 200)
    })

    const [me1, me2] = await Promise.all([api.getMe(), api.getMe()])
    expect(me1.id).toBe('user-1')
    expect(me2.id).toBe('user-1')

    const refreshCalls = mockFetch.mock.calls.filter(([url]) => url === '/api/auth/refresh')
    expect(refreshCalls).toHaveLength(1)
    expect(auth.token).toBe(freshJwt)
    expect(auth.refreshToken).toBe('refresh-2')
  })

  it('preserves refresh token on transient offline errors so the next reconnect succeeds', async () => {
    const auth = useAuthStore()
    const expiredJwt = makeJwt(Math.floor(Date.now() / 1000) - 3600)
    const freshJwt = makeJwt(Math.floor(Date.now() / 1000) + 43200)

    auth.applyAuthResponse({
      token: expiredJwt,
      refreshToken: 'refresh-keep',
      user: sampleUser,
    })

    // First attempt while Wi-Fi is still reconnecting after sleep: network error
    mockFetch.mockRejectedValueOnce(new TypeError('Failed to fetch'))
    mockFetch.mockRejectedValueOnce(new TypeError('Failed to fetch'))

    await expect(api.getMe()).rejects.toThrow()
    expect(sessionStorage.getItem(REFRESH_TOKEN_STORAGE_KEY)).toBe('refresh-keep')
    expect(auth.refreshToken).toBe('refresh-keep')

    // Second attempt once online: refresh succeeds and API call completes
    mockFetch.mockImplementationOnce(async () =>
      jsonResponse({ token: freshJwt, refreshToken: 'refresh-next', user: sampleUser }, 200),
    )
    mockFetch.mockImplementationOnce(async () => jsonResponse(sampleUser, 200))

    const me = await api.getMe()
    expect(me.email).toBe('alice@example.com')
    expect(sessionStorage.getItem(TOKEN_STORAGE_KEY)).toBe(freshJwt)
  })

  it('clears session and redirects to login with redirect query when refresh token is rejected with 401', async () => {
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: '/login', name: 'login', component: { render: () => null }, meta: { public: true } },
        { path: '/projects/:projectId', name: 'workspace', component: { render: () => null } },
      ],
    })
    await router.push('/projects/proj-42')
    const cleanup = installSessionLifecycle(router)

    try {
      const auth = useAuthStore()
      auth.setActiveTenantId('tenant-a')
      const expiredJwt = makeJwt(Math.floor(Date.now() / 1000) - 3600)
      auth.applyAuthResponse({
        token: expiredJwt,
        refreshToken: 'expired-refresh',
        user: sampleUser,
      })

      mockFetch.mockImplementationOnce(async () =>
        jsonResponse({ message: 'Deine Sitzung ist abgelaufen.' }, 401),
      )

      await expect(api.getMe()).rejects.toBeInstanceOf(ApiError)

      // Wait for async navigation inside onAuthSessionExpired
      await new Promise((r) => setTimeout(r, 20))

      expect(auth.isAuthenticated).toBe(false)
      expect(auth.token).toBe('')
      expect(auth.refreshToken).toBe('')
      // Tenant context stays preserved for seamless re-login of the same user
      expect(auth.activeTenantId).toBe('tenant-a')
      expect(router.currentRoute.value.name).toBe('login')
      expect(router.currentRoute.value.query.redirect).toBe('/projects/proj-42')
    } finally {
      cleanup()
    }
  })

  it('calls POST /api/auth/logout directly with Bearer and refreshToken without triggering refresh', async () => {
    mockFetch.mockResolvedValueOnce(new Response(null, { status: 204 }))

    await api.logout('access-token-abc', 'refresh-token-xyz')

    expect(mockFetch).toHaveBeenCalledTimes(1)
    const [url, init] = mockFetch.mock.calls[0] as [string, RequestInit]
    expect(url).toBe('/api/auth/logout')
    expect(init.method).toBe('POST')
    expect(new Headers(init.headers).get('Authorization')).toBe('Bearer access-token-abc')
    expect(JSON.parse(String(init.body))).toEqual({ refreshToken: 'refresh-token-xyz' })
  })
})
