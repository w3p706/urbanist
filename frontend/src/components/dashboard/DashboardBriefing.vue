<script setup lang="ts">
import { computed, ref } from 'vue'
import { Loader2, Sparkles } from 'lucide-vue-next'
import AiAudienceMenu from '@/components/chat/AiAudienceMenu.vue'
import DashboardCard from './DashboardCard.vue'
import { api } from '@/services/api'
import type { AiAudience, DashboardBriefingDto, DashboardFilterRequest } from '@/types/models'
import { renderMarkdown } from '@/utils/markdown'
import { formatRelativeTime } from '@/utils/relativeTime'

/** AI briefing: three bullet points about the current scope. The Markdown is rendered through the sanitising renderer. */
const props = defineProps<{ filter: DashboardFilterRequest }>()

const briefing = ref<DashboardBriefingDto | null>(null)
/** One-off audience for the next briefing; '' = personal default. Not persisted. */
const audience = ref<AiAudience | ''>('')
const loading = ref(false)
const error = ref('')

const html = computed(() => (briefing.value ? renderMarkdown(briefing.value.markdown) : ''))

async function generate() {
  loading.value = true
  error.value = ''
  try {
    briefing.value = await api.generateDashboardBriefing(props.filter, audience.value || undefined)
  } catch (err) {
    briefing.value = null
    error.value = err instanceof Error ? err.message : 'Der KI-Lagebericht konnte nicht erstellt werden.'
  } finally {
    loading.value = false
  }
}

/** The briefing belongs to the scope it was written for. */
function reset() {
  briefing.value = null
  error.value = ''
}

defineExpose({ reset })
</script>

<template>
  <DashboardCard title="KI-Lagebericht" :icon="Sparkles">
    <template #actions>
      <AiAudienceMenu v-model="audience" class="no-print" />
      <button type="button" class="btn btn-secondary no-print" :disabled="loading" @click="generate">
        <Loader2 v-if="loading" :size="14" class="spin" />
        <Sparkles v-else :size="14" />
        {{ briefing ? 'Neu erstellen' : 'KI-Lagebericht generieren' }}
      </button>
    </template>
    <p v-if="error" class="dash-error" role="alert">{{ error }}</p>
    <!-- eslint-disable-next-line vue/no-v-html -- sanitised by utils/markdown.ts -->
    <div v-else-if="briefing" class="briefing md" v-html="html" />
    <p v-else class="dash-empty no-print">
      Lass dir die Lage des gewählten Bereichs in drei Stichpunkten zusammenfassen. Die KI sieht nur die Zahlen und Befunde dieser Übersicht.
    </p>
    <p v-if="briefing" class="dash-muted briefing-meta">
      Erstellt mit {{ briefing.model }} · {{ formatRelativeTime(briefing.generatedAt) }}
    </p>
  </DashboardCard>
</template>

<style scoped>
.dash-error {
  margin: 0;
  padding: 0.5rem 0.75rem;
  font-size: 0.8125rem;
  color: var(--text-primary);
  background: var(--danger-soft);
  border-radius: var(--radius-md);
}
.briefing {
  font-size: 0.875rem;
  line-height: 1.5;
  color: var(--text-primary);
}
.briefing :deep(ul) {
  margin: 0;
  padding-left: 1.125rem;
}
.briefing :deep(li) {
  margin-bottom: 0.375rem;
}
.briefing-meta {
  font-size: 0.75rem;
}
.spin {
  animation: spin 1s linear infinite;
}
@keyframes spin {
  to {
    transform: rotate(360deg);
  }
}
</style>
