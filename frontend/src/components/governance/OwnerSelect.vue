<script setup lang="ts">
import { computed } from 'vue'
import { UserRound, UserX } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'

const props = withDefaults(
  defineProps<{
    ownerUserId: string | null | undefined
    ownerDisplayName?: string | null
    canAssign: boolean
    disabled?: boolean
    compact?: boolean
    inputId?: string
  }>(),
  { ownerDisplayName: null, disabled: false, compact: false, inputId: undefined },
)

const emit = defineEmits<{
  change: [ownerUserId: string | null]
}>()

const workspace = useWorkspaceStore()

const displayName = computed(() =>
  workspace.resolveOwnerDisplayName(props.ownerUserId, props.ownerDisplayName),
)

const isMe = computed(() => workspace.isEntityOwnedByMe(props.ownerUserId))

/** Keep a currently assigned (possibly inactive) owner selectable so the value never silently disappears. */
const options = computed(() => {
  const list = workspace.assignableOwners.map((o) => ({
    id: o.userId,
    label: o.userId === workspace.currentUserId ? `${o.displayName} (ich)` : o.displayName,
    hint: o.email,
  }))
  if (props.ownerUserId && !list.some((o) => o.id === props.ownerUserId)) {
    list.unshift({
      id: props.ownerUserId,
      label: `${displayName.value ?? 'Unbekannt'} (kein aktiver Zugriff)`,
      hint: '',
    })
  }
  return list
})

function onChange(event: Event) {
  const value = (event.target as HTMLSelectElement).value
  emit('change', value || null)
}
</script>

<template>
  <select
    v-if="canAssign && workspace.assignableOwners.length > 0"
    :id="inputId"
    class="form-select owner-select"
    :class="{ compact }"
    :value="ownerUserId ?? ''"
    :disabled="disabled"
    @change="onChange"
  >
    <option value="">– Kein Owner –</option>
    <option v-for="opt in options" :key="opt.id" :value="opt.id" :title="opt.hint">
      {{ opt.label }}
    </option>
  </select>
  <span
    v-else
    class="owner-badge"
    :class="{ compact, mine: isMe, empty: !ownerUserId }"
    :title="ownerUserId ? 'Verantwortlicher Owner' : 'Noch kein Owner zugewiesen'"
  >
    <UserRound v-if="ownerUserId" :size="12" />
    <UserX v-else :size="12" />
    <span>{{ ownerUserId ? (displayName ?? 'Unbekannt') + (isMe ? ' (ich)' : '') : 'Kein Owner' }}</span>
  </span>
</template>

<style scoped>
.owner-select.compact {
  padding: 3px 6px;
  font-size: 12px;
  min-width: 140px;
}

.owner-badge {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 3px 8px;
  border-radius: 999px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  color: var(--text-secondary);
  font-size: 12px;
  font-weight: 500;
  max-width: 100%;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.owner-badge.compact {
  font-size: 11px;
  padding: 2px 7px;
}

.owner-badge.mine {
  background: var(--accent-soft);
  border-color: var(--accent);
  color: var(--accent);
}

.owner-badge.empty {
  color: var(--text-muted);
  border-style: dashed;
}
</style>
