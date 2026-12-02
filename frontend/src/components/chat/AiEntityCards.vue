<script setup lang="ts">
import { ref, watch } from 'vue'
import { Lock } from 'lucide-vue-next'
import EntityQualityCard from '@/components/governance/EntityQualityCard.vue'
import type { AiChatEntityCardDto, OwnedEntityKind } from '@/types/models'

const props = defineProps<{
  cards: AiChatEntityCardDto[]
  /** 'studio': open the entity on the canvas; 'home': open the workspace route. */
  context: 'studio' | 'home'
}>()

const emit = defineEmits<{
  open: [kind: OwnedEntityKind, entityId: string, projectId: string]
  /** An action changed an entity; the chat should silently reload the live card data. */
  changed: []
}>()

// Local copy so an action can update a card immediately (spread-first merge, no field whitelist).
const local = ref<AiChatEntityCardDto[]>([...props.cards])
watch(
  () => props.cards,
  (next) => {
    local.value = [...next]
  },
)

function applyPatch(index: number, patch: Partial<NonNullable<AiChatEntityCardDto['entity']>>) {
  const card = local.value[index]
  if (!card?.entity) return
  local.value[index] = { ...card, entity: { ...card.entity, ...patch } }
  emit('changed')
}
</script>

<template>
  <div class="ai-cards" aria-label="Entitäten zur Antwort">
    <template v-for="(card, idx) in local" :key="`${card.projectId}-${card.entityKind}-${card.entityId}`">
      <div v-if="card.unavailable || !card.entity" class="unavailable-card">
        <Lock :size="14" />
        <span>Diese Entität ist für dich nicht mehr verfügbar.</span>
      </div>
      <EntityQualityCard
        v-else
        :item="{ ...card.entity, projectName: card.projectName || card.entity.projectName }"
        :minimal="card.minimal"
        :reason="card.reason"
        :open-label="context === 'studio' ? 'Im Studio öffnen' : 'Im Workspace öffnen'"
        @changed="(patch) => applyPatch(idx, patch)"
        @open="emit('open', card.entityKind, card.entityId, card.projectId)"
      />
    </template>
  </div>
</template>

<style scoped>
.ai-cards {
  display: flex;
  flex-direction: column;
  gap: 8px;
  margin-top: 10px;
}

.unavailable-card {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 10px 12px;
  border: 1px dashed var(--border-strong);
  border-radius: var(--radius-md);
  color: var(--text-muted);
  font-size: 12.5px;
  background: var(--bg-subtle);
}
</style>
