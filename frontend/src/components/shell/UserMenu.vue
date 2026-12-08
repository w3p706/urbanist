<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { LogOut, Plug, Presentation, Settings, UserCheck } from 'lucide-vue-next'
import AiAudienceSettingsModal from '@/components/modals/AiAudienceSettingsModal.vue'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import { useAuthStore } from '@/stores/auth'

const props = defineProps<{
  activeTenantId?: string | null
  activeTenantName?: string | null
  /** Whether the person administers the active tenant (tenant admin); platform admins always see the entry. */
  isActiveTenantAdmin: boolean
}>()

const emit = defineEmits<{ 'open-mcp': []; logout: [] }>()

const router = useRouter()
const showAudienceSettings = ref(false)
const auth = useAuthStore()

const initials = computed(() => (auth.user?.displayName || 'U').trim().slice(0, 2).toUpperCase())
const canOpenTenantSettings = computed(() =>
  Boolean(props.activeTenantId && (auth.isSuperAdmin || props.isActiveTenantAdmin)),
)
const canOpenSystemSettings = computed(() => auth.isSuperAdmin)

function go(close: () => void, to: Parameters<typeof router.push>[0]) {
  close()
  void router.push(to)
}
</script>

<template>
  <ShellMenu label="Benutzermenü" align="right" trigger-class="user-trigger">
    <template #trigger>
      <span class="user-avatar" aria-hidden="true">{{ initials }}</span>
    </template>
    <template #default="{ close }">
      <div class="user-menu-head">
        <strong>{{ auth.user?.displayName }}</strong>
        <span>{{ auth.user?.email }}</span>
      </div>
      <div class="shell-menu-sep" role="separator" />
      <button type="button" role="menuitem" class="shell-menu-item" @click="go(close, { name: 'projects', query: { tab: 'owned' } })">
        <UserCheck :size="15" /> Meine Entitäten
      </button>
      <button type="button" role="menuitem" class="shell-menu-item" @click="close(false); emit('open-mcp')">
        <Plug :size="15" /> Zugänge für KI-Clients (MCP)
      </button>
      <button type="button" role="menuitem" class="shell-menu-item" @click="close(false); showAudienceSettings = true">
        <Presentation :size="15" /> KI-Zielgruppe
      </button>
      <template v-if="canOpenTenantSettings || canOpenSystemSettings">
        <div class="shell-menu-sep" role="separator" />
        <button
          v-if="canOpenTenantSettings && activeTenantId"
          type="button"
          role="menuitem"
          class="shell-menu-item"
          @click="go(close, { name: 'tenant-admin', params: { tenantId: activeTenantId, tab: 'teams' } })"
        >
          <Settings :size="15" />
          <span>
            Mandanten-Einstellungen<span v-if="activeTenantName" class="user-menu-tenant"> · {{ activeTenantName }}</span>
          </span>
        </button>
        <button
          v-if="canOpenSystemSettings"
          type="button"
          role="menuitem"
          class="shell-menu-item"
          @click="go(close, { name: 'platform-admin-tenants' })"
        >
          <Settings :size="15" /> System-Einstellungen
        </button>
      </template>
      <div class="shell-menu-sep" role="separator" />
      <button type="button" role="menuitem" class="shell-menu-item" @click="close(false); emit('logout')">
        <LogOut :size="15" /> Abmelden
      </button>
    </template>
  </ShellMenu>
  <Teleport to="body">
    <AiAudienceSettingsModal v-if="showAudienceSettings" @close="showAudienceSettings = false" />
  </Teleport>
</template>

<style>
.user-trigger {
  padding: 2px !important;
  border-radius: 50% !important;
}

.user-avatar {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: none;
  box-sizing: border-box;
  width: 30px;
  height: 30px;
  /* 1px at the top compensates the cap height sitting about half a pixel above the middle of the line box */
  padding: 1px 0 0;
  border-radius: 50%;
  background: var(--accent);
  color: #fff;
  font-size: 11.5px;
  font-weight: 700;
  letter-spacing: 0;
  text-align: center;
  text-indent: 0;
  user-select: none;
}

.user-menu-head {
  display: flex;
  flex-direction: column;
  gap: 1px;
  padding: 6px 9px;
  font-size: 13px;
}

.user-menu-head span {
  overflow: hidden;
  color: var(--text-muted);
  font-size: 12px;
  text-overflow: ellipsis;
}

.user-menu-tenant {
  color: var(--text-muted);
  font-weight: 400;
}
</style>
