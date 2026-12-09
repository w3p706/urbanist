<script setup lang="ts">
import { computed, toRef } from 'vue'
import { RefreshCw } from 'lucide-vue-next'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import type { ConnectionStatus } from '@/services/signalr'
import { useDisconnectedNotice } from '@/composables/useDisconnectedNotice'
import type { PresenceUserDto } from '@/types/models'
import { avatarColorFor, avatarInitials } from '@/utils/userAvatar'

const MAX_AVATARS = 4

const props = defineProps<{
  users: PresenceUserDto[]
  activeViewId: string | null
  status: ConnectionStatus
  /** A newer version is available and its notice was closed: show the compact "Aktualisieren" button (REQ-SYS-01). */
  updateAvailable?: boolean
}>()

const emit = defineEmits<{ reconnect: []; update: [] }>()

function inThisView(user: PresenceUserDto): boolean {
  return Boolean(user.viewId && user.viewId === props.activeViewId)
}

/** Tooltip shows name and place only – never the e-mail address (GL-30). */
function placeLabel(user: PresenceUserDto): string {
  return `${user.displayName} – ${inThisView(user) ? 'in dieser View' : 'im Workspace'}`
}

const sorted = computed(() =>
  [...props.users].sort((a, b) => Number(inThisView(b)) - Number(inThisView(a))),
)
const visible = computed(() => sorted.value.slice(0, MAX_AVATARS))
const hidden = computed(() => sorted.value.slice(MAX_AVATARS))

const { showNotice: showStatusText } = useDisconnectedNotice(toRef(props, 'status'))

const isDisconnected = computed(() => props.status === 'disconnected')
const statusText = computed(() => {
  if (props.status === 'connected' || !showStatusText.value) return ''
  return isDisconnected.value ? 'Getrennt – Änderungen werden nicht synchronisiert' : 'Wird verbunden …'
})
</script>

<template>
  <div class="presence" aria-label="Präsenz und Verbindung">
    <div v-if="users.length > 0" class="presence-avatars" :title="`${users.length} aktive Personen im Workspace`">
      <div
        v-for="user in visible"
        :key="user.userId"
        class="presence-chip"
        :class="{ 'same-view': inThisView(user) }"
        :title="placeLabel(user)"
      >
        <span class="presence-avatar" :style="{ background: avatarColorFor(user.userId) }">{{ avatarInitials(user.displayName) }}</span>
        <span class="presence-name">{{ user.displayName }}</span>
      </div>

      <ShellMenu
        v-if="hidden.length > 0"
        :label="`${hidden.length} weitere aktive Personen anzeigen`"
        align="right"
        trigger-class="presence-more"
      >
        <template #trigger>+{{ hidden.length }}</template>
        <template #default>
          <div class="shell-menu-heading">Weitere Personen</div>
          <div v-for="user in hidden" :key="user.userId" class="presence-more-row" :title="placeLabel(user)">
            <span class="presence-avatar" :style="{ background: avatarColorFor(user.userId) }">{{ avatarInitials(user.displayName) }}</span>
            <span class="presence-more-name">{{ user.displayName }}</span>
            <span class="presence-more-place">{{ inThisView(user) ? 'in dieser View' : 'im Workspace' }}</span>
          </div>
        </template>
      </ShellMenu>
    </div>

    <span
      v-if="status === 'connected'"
      class="conn-dot"
      role="img"
      aria-label="Echtzeit-Synchronisation aktiv"
      title="Echtzeit-Synchronisation aktiv"
    />

    <span class="conn-live" aria-live="polite" role="status">
      <!-- Disconnected: the red button carries the message visually, the text stays for screen readers -->
      <span
        v-if="statusText"
        class="conn-text"
        :class="isDisconnected ? 'sr-only' : 'is-warning'"
      >
        {{ statusText }}
      </span>
    </span>
    <button
      v-if="isDisconnected && showStatusText"
      type="button"
      class="btn btn-danger btn-xs"
      title="Getrennt – Änderungen werden nicht synchronisiert"
      @click="emit('reconnect')"
    >
      Neu verbinden
    </button>
    <button
      v-if="updateAvailable"
      type="button"
      class="btn btn-xs update-btn"
      title="Neue Version verfügbar – Seite neu laden"
      aria-label="Neue Version verfügbar – Seite neu laden"
      @click="emit('update')"
    >
      <RefreshCw :size="12" />
      Aktualisieren
    </button>
  </div>
</template>

<style scoped>
.presence {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.presence-avatars {
  display: flex;
  align-items: center;
  gap: 4px;
}

.presence-chip {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 2px 8px 2px 3px;
  border: 1px solid var(--border);
  border-radius: 999px;
  background: var(--bg-subtle);
  font-size: 12px;
  color: var(--text-secondary);
}

.presence-chip.same-view {
  border-color: var(--accent);
  background: var(--accent-soft);
  color: var(--accent);
}

.presence-avatar {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 20px;
  height: 20px;
  border-radius: 50%;
  color: #fff;
  font-size: 9.5px;
  font-weight: 700;
  flex-shrink: 0;
}

.presence-name {
  max-width: 110px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

:deep(.presence-more) {
  padding: 3px 8px;
  border: 1px solid var(--border);
  border-radius: 999px;
  background: var(--bg-subtle);
  font-size: 12px;
  font-weight: 600;
  color: var(--text-secondary);
}

.presence-more-row {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 5px 9px;
  font-size: 13px;
}

.presence-more-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.presence-more-place {
  margin-left: auto;
  color: var(--text-muted);
  font-size: 11.5px;
  white-space: nowrap;
}

.conn-dot {
  width: 9px;
  height: 9px;
  border-radius: 50%;
  background: var(--success);
  box-shadow: 0 0 0 3px var(--success-soft);
  flex-shrink: 0;
}

.update-btn {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  white-space: nowrap;
}

.conn-live {
  display: inline-flex;
  align-items: center;
  min-width: 0;
}

.conn-text {
  font-size: 12px;
  font-weight: 600;
  white-space: nowrap;
}

.conn-text.is-warning {
  color: var(--warning);
}

.sr-only {
  position: absolute;
  width: 1px;
  height: 1px;
  margin: -1px;
  padding: 0;
  overflow: hidden;
  clip: rect(0, 0, 0, 0);
  white-space: nowrap;
  border: 0;
}

/* NF-03: below 1100 px only avatars remain */
@media (max-width: 1100px) {
  .presence-name {
    display: none;
  }

  .presence-chip {
    padding: 2px;
  }
}
</style>
