<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { LogOut, Plug, Presentation, ShieldCheck, UserCheck } from 'lucide-vue-next'
import AiAudienceSettingsModal from '@/components/modals/AiAudienceSettingsModal.vue'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import { useAuthStore } from '@/stores/auth'

const props = defineProps<{
  /** Whether the person administers the active tenant (tenant admin); platform admins always see the entry. */
  isActiveTenantAdmin: boolean
}>()

const emit = defineEmits<{ 'open-mcp': []; logout: [] }>()

const router = useRouter()
const showAudienceSettings = ref(false)
const auth = useAuthStore()

const initials = computed(() => (auth.user?.displayName || 'U').trim().slice(0, 2).toUpperCase())
/** Same rule as before on the workspace overview: platform admins and admins of the active tenant. */
const canAdminister = computed(() => auth.isSuperAdmin || props.isActiveTenantAdmin)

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
      <button
        v-if="canAdminister"
        type="button"
        role="menuitem"
        class="shell-menu-item"
        @click="go(close, { name: 'admin' })"
      >
        <ShieldCheck :size="15" /> Administration
      </button>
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
</style>
