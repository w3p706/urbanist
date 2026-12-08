<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ArrowLeft, RefreshCw } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import GlobalBar from '@/components/shell/GlobalBar.vue'
import SettingsPageLayout, { type SettingsPageTab } from '@/components/shell/SettingsPageLayout.vue'
import AdminAiProvidersTab from '@/components/AdminAiProvidersTab.vue'
import TenantAdminWorkspace from '@/components/admin/TenantAdminWorkspace.vue'
import PlatformTenantsTab from '@/components/admin/PlatformTenantsTab.vue'
import PlatformUsersTab from '@/components/admin/PlatformUsersTab.vue'
import PlatformMcpTokensTab from '@/components/admin/PlatformMcpTokensTab.vue'
import '@/components/admin/admin.css'
import type {
  AdminPersonalAccessTokenDto,
  AdminTenantSummaryDto,
  AdminUserDto,
  PlatformAdminSection,
} from '@/types/models'

const props = defineProps<{
  tenantId?: string
  tab?: string
}>()

const route = useRoute()
const router = useRouter()
const toast = useToastStore()

const loading = ref(true)
const tenants = ref<AdminTenantSummaryDto[]>([])
const users = ref<AdminUserDto[]>([])
const mcpTokens = ref<AdminPersonalAccessTokenDto[]>([])
const detailTenantName = ref('')
const aiTabRef = ref<InstanceType<typeof AdminAiProvidersTab> | null>(null)

const isTenantDetail = computed(() => route.name === 'platform-admin-tenant-detail' && Boolean(props.tenantId))

const activeSection = computed<PlatformAdminSection>(() => {
  switch (route.name) {
    case 'platform-admin-users':
      return 'users'
    case 'platform-admin-ai':
      return 'ai'
    case 'platform-admin-mcp':
      return 'mcp'
    default:
      return 'tenants'
  }
})

const activeMcpTokenCount = computed(
  () => mcpTokens.value.filter((t) => t.status === 'Active' && t.userIsActive).length,
)

const sections = computed<SettingsPageTab[]>(() => [
  { key: 'tenants', label: 'Mandanten', count: tenants.value.length, to: { name: 'platform-admin-tenants' } },
  { key: 'users', label: 'Benutzer', count: users.value.length, to: { name: 'platform-admin-users' } },
  { key: 'ai', label: 'KI-Anbieter & Modelle', to: { name: 'platform-admin-ai' } },
  { key: 'mcp', label: 'MCP-Tokens', count: activeMcpTokenCount.value, to: { name: 'platform-admin-mcp' } },
])

async function loadPlatformData() {
  loading.value = true
  try {
    const [tenantList, userList, tokenList] = await Promise.all([
      api.listAllTenants(),
      api.adminGetUsers(),
      api.adminGetMcpTokens(),
    ])
    tenants.value = tenantList
    users.value = userList
    mcpTokens.value = tokenList
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Systemdaten konnten nicht geladen werden.')
  } finally {
    loading.value = false
  }
}

function handleRefresh() {
  if (activeSection.value === 'ai' && !isTenantDetail.value) {
    void aiTabRef.value?.loadProviders()
  } else {
    void loadPlatformData()
  }
}

function handleTokenRevoked(tokenId: string) {
  mcpTokens.value = mcpTokens.value.map((t) =>
    t.id === tokenId ? { ...t, status: 'Revoked', revokedAt: new Date().toISOString() } : t,
  )
}

async function handleDetailTenantDeleted() {
  await loadPlatformData()
  await router.push({ name: 'platform-admin-tenants' })
}

watch(
  () => props.tenantId,
  (id) => {
    detailTenantName.value = id ? (tenants.value.find((t) => t.id === id)?.name ?? '') : ''
  },
)

watch(isTenantDetail, (detail, wasDetail) => {
  if (wasDetail && !detail) {
    void loadPlatformData()
  }
})

onMounted(() => void loadPlatformData())
</script>

<template>
  <div class="admin-shell">
    <GlobalBar :admin-tenant-name="detailTenantName" />

    <main class="admin-main">
      <TenantAdminWorkspace
        v-if="isTenantDetail && tenantId"
        :tenant-id="tenantId"
        :tab="tab"
        mode="platform"
        @loaded="(s) => (detailTenantName = s.name)"
        @deleted="handleDetailTenantDeleted"
      >
        <template #leading>
          <div class="detail-back-row">
            <router-link :to="{ name: 'platform-admin-tenants' }" class="btn btn-ghost btn-sm">
              <ArrowLeft :size="14" /> Zurück zu Mandanten
            </router-link>
          </div>
        </template>
      </TenantAdminWorkspace>

      <SettingsPageLayout
        v-else
        :contained="false"
        title="System-Einstellungen"
        subtitle="Mandanten, Benutzerkonten, KI-Anbieter und MCP-Zugänge der gesamten Instanz"
        nav-label="System-Einstellungen"
        :tabs="sections"
        :active-tab="activeSection"
      >
        <template #actions>
          <button class="btn btn-secondary btn-sm" type="button" @click="handleRefresh">
            <RefreshCw :size="14" /> Aktualisieren
          </button>
        </template>

        <PlatformTenantsTab
          v-if="activeSection === 'tenants'"
          :tenants="tenants"
          :users="users"
          :loading="loading"
          @reload="loadPlatformData"
        />
        <PlatformUsersTab
          v-else-if="activeSection === 'users'"
          :users="users"
          :tenants="tenants"
          :loading="loading"
          @reload="loadPlatformData"
        />
        <AdminAiProvidersTab v-else-if="activeSection === 'ai'" ref="aiTabRef" />
        <PlatformMcpTokensTab
          v-else
          :tokens="mcpTokens"
          :tenants="tenants"
          :loading="loading"
          @revoked="handleTokenRevoked"
        />
      </SettingsPageLayout>
    </main>
  </div>
</template>

<style scoped>
.detail-back-row {
  display: flex;
  align-items: center;
}
</style>
