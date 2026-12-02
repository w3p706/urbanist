<script setup lang="ts">
import { publicStandardLabels, publicStrategyLabels, type PublicPortfolio } from '@/types/models'
defineProps<{ profile: PublicPortfolio; purpose: string }>()
</script>

<template>
  <dl>
    <dt>Zweck</dt><dd>{{ purpose || 'Nicht angegeben' }}</dd>
    <dt>Verantwortlich</dt><dd>{{ profile.owner || 'Nicht angegeben' }}</dd>
    <dt>Standardstatus</dt><dd>{{ profile.standardStatus ? publicStandardLabels[profile.standardStatus] : 'Noch nicht bewertet' }}</dd>
    <dt>Strategische Empfehlung</dt><dd>{{ profile.strategicRecommendation ? publicStrategyLabels[profile.strategicRecommendation] : 'Noch nicht bewertet' }}</dd>
  </dl>
</template>
<style scoped>
dt { margin-top: .5rem; color: var(--text-secondary); }
dd { margin: .15rem 0; white-space: pre-wrap; }
</style>
