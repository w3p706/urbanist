import type { AuthResponse } from '@/types/models'

export const TOKEN_STORAGE_KEY = 'ea_auth_token'
export const REFRESH_TOKEN_STORAGE_KEY = 'ea_refresh_token'
export const USER_STORAGE_KEY = 'ea_auth_user'
export const ACTIVE_TEAM_STORAGE_KEY = 'ea_active_team_id'
export const ACTIVE_TENANT_STORAGE_KEY = 'ea_active_tenant_id'
export const LAST_USER_ID_STORAGE_KEY = 'ea_last_user_id'

type SessionRefreshedListener = (res: AuthResponse) => void
type SessionExpiredListener = () => void

const refreshedListeners = new Set<SessionRefreshedListener>()
const expiredListeners = new Set<SessionExpiredListener>()

export function onAuthSessionRefreshed(listener: SessionRefreshedListener): () => void {
  refreshedListeners.add(listener)
  return () => refreshedListeners.delete(listener)
}

export function onAuthSessionExpired(listener: SessionExpiredListener): () => void {
  expiredListeners.add(listener)
  return () => expiredListeners.delete(listener)
}

export function emitAuthSessionRefreshed(res: AuthResponse): void {
  for (const listener of refreshedListeners) {
    listener(res)
  }
}

export function emitAuthSessionExpired(): void {
  for (const listener of expiredListeners) {
    listener()
  }
}
