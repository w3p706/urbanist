import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'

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

const mockUpdatePreferences = vi.fn()
const mockLogout = vi.fn()

vi.mock('@/services/api', () => ({
  api: {
    updateMyPreferences: (...args: unknown[]) => mockUpdatePreferences(...args),
    logout: (...args: unknown[]) => mockLogout(...args),
  },
}))

import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import type { UserDto } from '@/types/models'

const baseUser: UserDto = {
  id: 'user-1',
  email: 'alice@example.com',
  displayName: 'Alice',
  isSuperAdmin: false,
  memberships: [],
  aiAudience: 'EnterpriseArchitect',
}

describe('auth store: AI audience', () => {
  beforeEach(() => {
    sessionStorage.clear()
    mockUpdatePreferences.mockReset()
    mockLogout.mockReset()
    setActivePinia(createPinia())
  })

  it('saves the audience and persists it in the session', async () => {
    const auth = useAuthStore()
    auth.user = { ...baseUser }
    mockUpdatePreferences.mockResolvedValue({ ...baseUser, aiAudience: 'Executive' })

    await auth.setAiAudience('Executive')

    expect(mockUpdatePreferences).toHaveBeenCalledWith({ aiAudience: 'Executive' })
    expect(auth.user?.aiAudience).toBe('Executive')
    expect(JSON.parse(sessionStorage.getItem('ea_auth_user') ?? '{}').aiAudience).toBe('Executive')
  })

  it('rolls back and shows a toast when saving fails', async () => {
    const auth = useAuthStore()
    auth.user = { ...baseUser }
    mockUpdatePreferences.mockRejectedValue(new Error('Boom'))

    await auth.setAiAudience('ProjectManager')

    expect(auth.user?.aiAudience).toBe('EnterpriseArchitect')
    expect(useToastStore().toasts.some((t) => t.type === 'error')).toBe(true)
  })

  it('does not call the API when the audience is unchanged', async () => {
    const auth = useAuthStore()
    auth.user = { ...baseUser }

    await auth.setAiAudience('EnterpriseArchitect')

    expect(mockUpdatePreferences).not.toHaveBeenCalled()
  })

  it('clears local session immediately and revokes session server-side on logout', async () => {
    const auth = useAuthStore()
    auth.applyAuthResponse({
      token: 'access-jwt-1',
      refreshToken: 'refresh-jwt-1',
      user: baseUser,
    })
    mockLogout.mockResolvedValue(undefined)

    const promise = auth.logout()
    expect(auth.isAuthenticated).toBe(false)
    expect(auth.token).toBe('')
    expect(auth.refreshToken).toBe('')
    expect(sessionStorage.getItem('ea_auth_token')).toBeNull()
    expect(sessionStorage.getItem('ea_refresh_token')).toBeNull()

    await promise
    expect(mockLogout).toHaveBeenCalledWith('access-jwt-1', 'refresh-jwt-1')
  })

  it('keeps local session cleared even when server logout request fails', async () => {
    const auth = useAuthStore()
    auth.applyAuthResponse({
      token: 'access-jwt-2',
      refreshToken: 'refresh-jwt-2',
      user: baseUser,
    })
    mockLogout.mockRejectedValue(new Error('Network down'))

    await expect(auth.logout()).resolves.toBeUndefined()
    expect(auth.isAuthenticated).toBe(false)
    expect(mockLogout).toHaveBeenCalledWith('access-jwt-2', 'refresh-jwt-2')
  })
})
