import { reactive, watch } from 'vue'
import { useAuthStore } from '@/stores/auth'
import { useWorkspaceStore } from '@/stores/workspace'
import {
  DEFAULT_PORTFOLIO_PREFERENCES,
  loadPortfolioPreferences,
  portfolioPreferencesKey,
  savePortfolioPreferences,
  type PortfolioPreferences,
} from '@/utils/portfolioPreferences'

/**
 * Personal preferences of the area "Portfolio" per person and workspace (REQ-IA-08 PF-14, PF-30, PF-42). One reactive
 * object per key is shared by all components, so the list, the overview and the detail page stay consistent.
 */
const cache = new Map<string, PortfolioPreferences>()

export function usePortfolioPreferences(): PortfolioPreferences {
  const auth = useAuthStore()
  const workspace = useWorkspaceStore()
  const key = portfolioPreferencesKey(auth.user?.id, workspace.project?.id ?? 'none')

  let prefs = cache.get(key)
  if (!prefs) {
    prefs = reactive<PortfolioPreferences>({ ...DEFAULT_PORTFOLIO_PREFERENCES, ...loadPortfolioPreferences(key) })
    cache.set(key, prefs)
    watch(
      () => ({ ...prefs! }),
      (value) => savePortfolioPreferences(key, { ...value, customColumns: [...value.customColumns] }),
      { deep: true },
    )
  }
  return prefs
}
