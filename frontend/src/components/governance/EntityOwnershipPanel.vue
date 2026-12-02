<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { CheckCircle2, ShieldCheck, UserCog } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import OwnerSelect from '@/components/governance/OwnerSelect.vue'
import QualityScoreBar from '@/components/governance/QualityScoreBar.vue'
import type { OwnedEntityKind } from '@/types/models'

/**
 * Compact ownership & quality block for the inspector (elements and views).
 */
const props = defineProps<{
  entityKind: OwnedEntityKind
  entityId: string
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const saving = ref(false)
const reviewing = ref(false)

const element = computed(() =>
  props.entityKind === 'Element' ? (workspace.elementById.get(props.entityId) ?? null) : null,
)
const view = computed(() =>
  props.entityKind === 'View' ? (workspace.viewById.get(props.entityId) ?? null) : null,
)

const ownerUserId = computed(() => element.value?.ownerUserId ?? view.value?.ownerUserId ?? null)
const ownerDisplayName = computed(
  () => element.value?.ownerDisplayName ?? view.value?.ownerDisplayName ?? null,
)
const packageId = computed(() => element.value?.packageId ?? view.value?.packageId ?? null)
const canAssign = computed(() => workspace.canAssignOwner(packageId.value))
const isMine = computed(() => workspace.isEntityOwnedByMe(ownerUserId.value))
const ownerPrivilegeOnly = computed(
  () => isMine.value && workspace.canEdit && !workspace.canEditPackage(packageId.value),
)

const quality = computed(() => workspace.getQualityItem(props.entityId))
const canReview = computed(
  () => props.entityKind === 'Element' && workspace.canEditElement(props.entityId),
)

onMounted(() => {
  void workspace.loadOwnershipOverview()
})

watch(
  () => workspace.project?.id,
  () => {
    void workspace.loadOwnershipOverview()
  },
)

async function changeOwner(next: string | null) {
  if (saving.value) return
  saving.value = true
  try {
    if (props.entityKind === 'Element') {
      await workspace.updateElement(props.entityId, { ownerUserId: next })
    } else {
      await workspace.updateView(props.entityId, { ownerUserId: next })
    }
    toast.success(next ? 'Owner zugewiesen.' : 'Owner entfernt.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Owner konnte nicht gespeichert werden.')
  } finally {
    saving.value = false
  }
}

async function markReviewed() {
  if (reviewing.value) return
  reviewing.value = true
  try {
    await workspace.confirmElementReview(props.entityId)
    toast.success('Als geprüft markiert.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Review konnte nicht gespeichert werden.')
  } finally {
    reviewing.value = false
  }
}
</script>

<template>
  <div class="ownership-panel">
    <div class="op-row">
      <label class="form-label op-label" :for="`owner-${entityId}`">
        <UserCog :size="12" /> Verantwortlicher Owner
      </label>
      <OwnerSelect
        :input-id="`owner-${entityId}`"
        :owner-user-id="ownerUserId"
        :owner-display-name="ownerDisplayName"
        :can-assign="canAssign && !workspace.hasStagedAiDraft"
        :disabled="saving"
        @change="changeOwner"
      />
    </div>

    <p v-if="ownerPrivilegeOnly" class="op-hint">
      <ShieldCheck :size="12" />
      Du bist Owner und darfst die Inhalte pflegen. Verschieben, Löschen und Owner-Wechsel bleiben der zuständigen Abteilung vorbehalten.
    </p>

    <div v-if="quality" class="op-quality">
      <QualityScoreBar :score="quality.qualityScore" :level="quality.qualityLevel" show-label />
      <ul v-if="quality.issues.length > 0" class="op-issues">
        <li v-for="issue in quality.issues" :key="issue.code" :class="`sev-${issue.severity}`">
          {{ issue.message }}
        </li>
      </ul>
      <p v-else class="op-ok">Keine offenen Qualitätsmängel.</p>
    </div>

    <button
      v-if="canReview"
      class="btn btn-secondary btn-sm full-width"
      type="button"
      :disabled="reviewing"
      @click="markReviewed"
    >
      <CheckCircle2 :size="13" />
      {{ reviewing ? 'Speichert …' : 'Als geprüft markieren' }}
    </button>
  </div>
</template>

<style scoped>
.ownership-panel {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 10px;
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-subtle);
  margin-bottom: 10px;
}

.op-row {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.op-label {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  margin: 0;
}

.op-hint {
  display: flex;
  gap: 6px;
  align-items: flex-start;
  margin: 0;
  font-size: 11px;
  color: var(--accent);
  line-height: 1.4;
}

.op-quality {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.op-issues {
  margin: 0;
  padding-left: 16px;
  font-size: 11.5px;
  color: var(--text-secondary);
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.op-issues .sev-Error {
  color: var(--danger);
}

.op-issues .sev-Warning {
  color: var(--warning);
}

.op-ok {
  margin: 0;
  font-size: 11.5px;
  color: var(--success);
}
</style>
