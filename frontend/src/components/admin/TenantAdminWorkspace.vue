<script setup lang="ts">
import TenantViewpointsTab from './TenantViewpointsTab.vue'
import { computed, ref, watch } from 'vue'
import { RefreshCw } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import SettingsPageLayout, { type SettingsPageTab } from '@/components/shell/SettingsPageLayout.vue'
import TenantTeamsTab from '@/components/admin/TenantTeamsTab.vue'
import TenantMembersTab from '@/components/admin/TenantMembersTab.vue'
import TenantSettingsTab from '@/components/admin/TenantSettingsTab.vue'
import type {
  AdminTeamDto,
  AdminTenantSummaryDto,
  AdminUserDto,
  TenantAdminTab,
  TenantMemberDto,
} from '@/types/models'

const props = defineProps<{
  tenantId: string
  tab?: string
  mode: 'tenant' | 'platform'
}>()

const emit = defineEmits<{
  loaded: [summary: AdminTenantSummaryDto]
  deleted: []
}>()

const auth = useAuthStore()
const toast = useToastStore()

const loading = ref(true)
const summary = ref<AdminTenantSummaryDto | null>(null)
const teams = ref<AdminTeamDto[]>([])
const tenantMembers = ref<TenantMemberDto[]>([])
const platformUsers = ref<AdminUserDto[]>([])
const loadError = ref('')

function resolveTenantTab(raw?: string): TenantAdminTab {
  if (raw === 'members' || raw === 'settings' || raw === 'viewpoints') return raw
  return 'teams'
}

const activeTab = computed<TenantAdminTab>(() => resolveTenantTab(props.tab))

function tabRoute(key: TenantAdminTab) {
  return props.mode === 'platform'
    ? { name: 'platform-admin-tenant-detail', params: { tenantId: props.tenantId, tab: key } }
    : { name: 'tenant-admin', params: { tenantId: props.tenantId, tab: key } }
}

const subtitle = computed(() => {
  if (!summary.value) return null
  const s = summary.value
  return [
    `${s.teamCount} ${s.teamCount === 1 ? 'Team' : 'Teams'}`,
    `${s.memberCount} ${s.memberCount === 1 ? 'Mitglied' : 'Mitglieder'}`,
    `${s.workspaceCount} ${s.workspaceCount === 1 ? 'Workspace' : 'Workspaces'}`,
  ].join(' · ')
})

const tabs = computed<SettingsPageTab[]>(() => [
  { key: 'teams', label: 'Teams & Einladungen', count: teams.value.length, to: tabRoute('teams') },
  { key: 'members', label: 'Mitglieder & Zugriff', count: tenantMembers.value.length, to: tabRoute('members') },
  { key: 'viewpoints', label: 'Viewpoints', to: tabRoute('viewpoints') },
  { key: 'settings', label: 'Allgemein & Daten', to: tabRoute('settings') },
])

async function loadData() {
  if (!props.tenantId) return
  loading.value = true
  loadError.value = ''
  try {
    const [sum, teamList, memberList, usersList] = await Promise.all([
      api.getTenantSummary(props.tenantId),
      api.getTenantTeams(props.tenantId),
      api.tenantMembers(props.tenantId),
      auth.isSuperAdmin ? api.adminGetUsers() : Promise.resolve([]),
    ])
    summary.value = sum
    teams.value = teamList
    tenantMembers.value = memberList
    platformUsers.value = usersList
    emit('loaded', sum)
  } catch (err) {
    loadError.value = err instanceof Error ? err.message : 'Mandantendaten konnten nicht geladen werden.'
    toast.error(loadError.value)
  } finally {
    loading.value = false
  }
}

watch(() => props.tenantId, () => void loadData(), { immediate: true })
</script>

<template>
  <SettingsPageLayout
    :contained="false"
    :title="summary?.name ?? 'Mandant wird geladen …'"
    :subtitle="subtitle"
    nav-label="Mandanten-Einstellungen"
    :tabs="tabs"
    :active-tab="activeTab"
  >
    <template v-if="$slots.leading" #leading>
      <slot name="leading" />
    </template>

    <template v-if="summary" #badge>
      <span class="badge" :class="summary.isActive ? 'badge-archi' : 'badge-warning'">
        {{ summary.isActive ? 'Aktiv' : 'Deaktiviert' }}
      </span>
    </template>

    <template #actions>
      <button class="btn btn-secondary btn-sm" type="button" :disabled="loading" @click="loadData">
        <RefreshCw :size="14" /> Aktualisieren
      </button>
    </template>

    <div v-if="loading && !summary" class="panel-box">Daten werden geladen …</div>
    <div v-else-if="loadError && !summary" class="alert-error">{{ loadError }}</div>
    <template v-else-if="summary">
      <TenantTeamsTab
        v-if="activeTab === 'teams'"
        :tenant-id="tenantId"
        :teams="teams"
        :tenant-members="tenantMembers"
        :platform-users="platformUsers"
        @reload="loadData"
      />
      <TenantMembersTab
        v-else-if="activeTab === 'members'"
        :tenant-id="tenantId"
        :tenant-name="summary.name"
        :tenant-members="tenantMembers"
        :platform-users="platformUsers"
        @reload="loadData"
      />
      <TenantViewpointsTab v-else-if="activeTab === 'viewpoints'" :tenant-id="tenantId" />
      <TenantSettingsTab
        v-else
        :summary="summary"
        :teams="teams"
        @reload="loadData"
        @deleted="emit('deleted')"
      />
    </template>
  </SettingsPageLayout>
</template>
