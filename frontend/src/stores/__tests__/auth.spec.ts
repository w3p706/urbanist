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

vi.mock('@/services/api', () => ({
  api: {
    updateMyPreferences: (...args: unknown[]) => mockUpdatePreferences(...args),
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
})
