import { defineStore } from 'pinia'
import { computed, onScopeDispose, ref } from 'vue'
import { api } from '@/services/api'
import {
  ACTIVE_TEAM_STORAGE_KEY,
  ACTIVE_TENANT_STORAGE_KEY,
  LAST_USER_ID_STORAGE_KEY,
  REFRESH_TOKEN_STORAGE_KEY,
  TOKEN_STORAGE_KEY,
  USER_STORAGE_KEY,
  onAuthSessionRefreshed,
} from '@/services/authSession'
import { isJwtExpiringSoon } from '@/utils/jwt'
import { useToastStore } from '@/stores/toast'
import { DEFAULT_AI_AUDIENCE, type AiAudience, type AuthResponse, type UserDto, type UserTeamMembershipDto } from '@/types/models'

function loadStoredUser(): UserDto | null {
  const raw = sessionStorage.getItem(USER_STORAGE_KEY)
  if (!raw) return null
  try {
    const parsed = JSON.parse(raw) as Partial<UserDto>
    if (!parsed || typeof parsed.id !== 'string') return null
    return {
      ...parsed,
      id: parsed.id,
      email: parsed.email ?? '',
      displayName: parsed.displayName ?? '',
      isSuperAdmin: Boolean(parsed.isSuperAdmin),
      memberships: Array.isArray(parsed.memberships) ? parsed.memberships : [],
      // Sessions stored before the setting existed have no value.
      aiAudience: parsed.aiAudience ?? DEFAULT_AI_AUDIENCE,
    }
  } catch {
    return null
  }
}

export const useAuthStore = defineStore('auth', () => {
  const token = ref<string>(sessionStorage.getItem(TOKEN_STORAGE_KEY) || '')
  const refreshToken = ref<string>(sessionStorage.getItem(REFRESH_TOKEN_STORAGE_KEY) || '')
  const user = ref<UserDto | null>(loadStoredUser())
  const activeTeamId = ref<string | null>(sessionStorage.getItem(ACTIVE_TEAM_STORAGE_KEY))
  const initialized = ref<boolean>(false)
  /** Reactive mirror of the per-tab active tenant (sessionStorage is the source the API client reads). */
  const activeTenantId = ref<string | null>(sessionStorage.getItem(ACTIVE_TENANT_STORAGE_KEY))

  const isAuthenticated = computed(() => Boolean(token.value && user.value))
  const isSuperAdmin = computed(() => Boolean(user.value?.isSuperAdmin))
  const memberships = computed<UserTeamMembershipDto[]>(() => user.value?.memberships ?? [])

  const activeMembership = computed<UserTeamMembershipDto | null>(() => {
    if (memberships.value.length === 0) return null
    if (activeTeamId.value) {
      const found = memberships.value.find((m) => m.teamId === activeTeamId.value)
      if (found) return found
    }
    return memberships.value[0] ?? null
  })

  const canCreateProjectInActiveTeam = computed(
    () => activeMembership.value?.role === 'Editor',
  )

  function reconcileActiveTeam(u: UserDto | null) {
    if (!u || !u.memberships || u.memberships.length === 0) {
      activeTeamId.value = null
      sessionStorage.removeItem(ACTIVE_TEAM_STORAGE_KEY)
      return
    }
    const stillValid = activeTeamId.value && u.memberships.some((m) => m.teamId === activeTeamId.value)
    if (!stillValid) {
      activeTeamId.value = u.memberships[0].teamId
      sessionStorage.setItem(ACTIVE_TEAM_STORAGE_KEY, activeTeamId.value)
    }
  }

  function setActiveTeamId(teamId: string | null) {
    activeTeamId.value = teamId
    if (teamId) {
      sessionStorage.setItem(ACTIVE_TEAM_STORAGE_KEY, teamId)
    } else {
      sessionStorage.removeItem(ACTIVE_TEAM_STORAGE_KEY)
    }
  }

  function setActiveTenantId(tenantId: string | null) {
    activeTenantId.value = tenantId
    if (tenantId) sessionStorage.setItem(ACTIVE_TENANT_STORAGE_KEY, tenantId)
    else sessionStorage.removeItem(ACTIVE_TENANT_STORAGE_KEY)
  }

  function persistSession(newToken: string, newUser: UserDto, newRefreshToken?: string | null) {
    const previousUserId = sessionStorage.getItem(LAST_USER_ID_STORAGE_KEY)
    if (previousUserId && previousUserId !== newUser.id) {
      activeTenantId.value = null
      sessionStorage.removeItem(ACTIVE_TENANT_STORAGE_KEY)
      sessionStorage.removeItem('ea_management_tenant_id')
    }
    sessionStorage.setItem(LAST_USER_ID_STORAGE_KEY, newUser.id)

    token.value = newToken
    user.value = newUser
    sessionStorage.setItem(TOKEN_STORAGE_KEY, newToken)
    sessionStorage.setItem(USER_STORAGE_KEY, JSON.stringify(newUser))

    if (newRefreshToken !== undefined) {
      refreshToken.value = newRefreshToken ?? ''
      if (newRefreshToken) {
        sessionStorage.setItem(REFRESH_TOKEN_STORAGE_KEY, newRefreshToken)
      } else {
        sessionStorage.removeItem(REFRESH_TOKEN_STORAGE_KEY)
      }
    }

    reconcileActiveTeam(newUser)
  }

  function clearSession() {
    activeTenantId.value = null
    sessionStorage.removeItem(ACTIVE_TENANT_STORAGE_KEY)
    sessionStorage.removeItem('ea_management_tenant_id')
    sessionStorage.removeItem(LAST_USER_ID_STORAGE_KEY)
    token.value = ''
    refreshToken.value = ''
    user.value = null
    activeTeamId.value = null
    sessionStorage.removeItem(TOKEN_STORAGE_KEY)
    sessionStorage.removeItem(REFRESH_TOKEN_STORAGE_KEY)
    sessionStorage.removeItem(USER_STORAGE_KEY)
    sessionStorage.removeItem(ACTIVE_TEAM_STORAGE_KEY)
  }

  /** Clears expired credentials while keeping active tenant/team context if the same user signs back in. */
  function expireSession() {
    token.value = ''
    refreshToken.value = ''
    user.value = null
    initialized.value = true
    sessionStorage.removeItem(TOKEN_STORAGE_KEY)
    sessionStorage.removeItem(REFRESH_TOKEN_STORAGE_KEY)
    sessionStorage.removeItem(USER_STORAGE_KEY)
  }

  const unsubscribeRefreshed = onAuthSessionRefreshed((res) => {
    persistSession(res.token, res.user, res.refreshToken)
    initialized.value = true
  })
  onScopeDispose(unsubscribeRefreshed)

  function applyAuthResponse(res: AuthResponse) {
    persistSession(res.token, res.user, res.refreshToken)
    initialized.value = true
  }

  async function login(email: string, password: string): Promise<void> {
    const res = await api.login(email.trim(), password)
    persistSession(res.token, res.user, res.refreshToken)
    initialized.value = true
  }

  /**
   * Returns a valid access token for SignalR connections, silently refreshing when expiring soon.
   */
  async function getValidAccessToken(): Promise<string> {
    if (token.value && !isJwtExpiringSoon(token.value)) {
      return token.value
    }
    if (typeof api.refreshSessionIfNeeded === 'function') {
      const outcome = await api.refreshSessionIfNeeded()
      if (outcome === 'unauthorized') {
        throw new Error('Deine Sitzung ist abgelaufen.')
      }
    }
    return token.value
  }

  /**
   * Exchanges the active access JWT (sent via Authorization header) for a short-lived,
   * single-use opaque SignalR hub ticket so session JWTs never appear in WebSocket URLs.
   */
  async function getValidHubTicket(): Promise<string> {
    const accessToken = await getValidAccessToken()
    if (typeof api.createHubTicket !== 'function') {
      return accessToken
    }
    const response = await api.createHubTicket()
    return response.ticket
  }

  async function refreshMe(): Promise<UserDto | null> {
    if (!token.value && !refreshToken.value) return null
    const me = await api.getMe()
    user.value = me
    sessionStorage.setItem(USER_STORAGE_KEY, JSON.stringify(me))
    reconcileActiveTeam(me)
    return me
  }

  /** Saves the AI audience of the person. The menu updates optimistically and rolls back on failure. */
  async function setAiAudience(aiAudience: AiAudience): Promise<void> {
    const current = user.value
    if (!current || current.aiAudience === aiAudience) return
    const previous = current
    user.value = { ...current, aiAudience }
    try {
      const saved = await api.updateMyPreferences({ aiAudience })
      user.value = { ...(user.value ?? saved), aiAudience: saved.aiAudience }
      sessionStorage.setItem(USER_STORAGE_KEY, JSON.stringify(user.value))
    } catch (err) {
      user.value = previous
      useToastStore().error(err instanceof Error ? err.message : 'Die KI-Zielgruppe konnte nicht gespeichert werden.')
    }
  }

  async function ensureSession(): Promise<boolean> {
    if (!token.value && !refreshToken.value) {
      initialized.value = true
      return false
    }
    if (initialized.value && user.value && token.value && !isJwtExpiringSoon(token.value)) {
      return true
    }
    try {
      await refreshMe()
      initialized.value = true
      return true
    } catch {
      clearSession()
      initialized.value = true
      return false
    }
  }

  async function logout(): Promise<void> {
    const currentToken = token.value || sessionStorage.getItem(TOKEN_STORAGE_KEY) || ''
    const currentRefreshToken = refreshToken.value || sessionStorage.getItem(REFRESH_TOKEN_STORAGE_KEY) || ''
    clearSession()
    if (!currentToken && !currentRefreshToken) {
      return
    }
    if (typeof api.logout === 'function') {
      try {
        await api.logout(currentToken, currentRefreshToken)
      } catch {
        // Local session is already cleared; ignore network or HTTP errors on logout.
      }
    }
  }

  return {
    token,
    refreshToken,
    user,
    activeTeamId,
    activeTenantId,
    initialized,
    isAuthenticated,
    isSuperAdmin,
    memberships,
    activeMembership,
    canCreateProjectInActiveTeam,
    setActiveTeamId,
    setActiveTenantId,
    applyAuthResponse,
    login,
    getValidAccessToken,
    getValidHubTicket,
    refreshMe,
    setAiAudience,
    ensureSession,
    expireSession,
    logout,
  }
})
