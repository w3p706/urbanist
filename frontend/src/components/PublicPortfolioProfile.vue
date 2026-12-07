<script setup lang="ts">
import {
  CAPABILITY_DIFFERENTIATION_LABELS,
  CAPABILITY_DOMAIN_ROLE_LABELS,
  DATA_CLASSIFICATION_LABELS,
  DATA_GRANULARITY_LABELS,
  publicStandardLabels,
  publicStrategyLabels,
  type PublicPortfolio,
} from '@/types/models'
defineProps<{ profile: PublicPortfolio; purpose: string; kind?: 'application' | 'capability' | 'data' }>()
</script>

<template>
  <dl>
    <dt>{{ kind === 'capability' ? 'Beschreibung' : 'Zweck' }}</dt><dd>{{ purpose || 'Nicht angegeben' }}</dd>
    <dt>Verantwortlich</dt><dd>{{ profile.owner || 'Nicht angegeben' }}</dd>
    <template v-if="kind === 'capability'">
      <dt>Domänengruppe</dt><dd>{{ profile.capabilityDomainRole ? CAPABILITY_DOMAIN_ROLE_LABELS[profile.capabilityDomainRole] : 'Nicht zugewiesen' }}</dd>
      <dt>Differenzierung</dt><dd>{{ profile.capabilityDifferentiation ? CAPABILITY_DIFFERENTIATION_LABELS[profile.capabilityDifferentiation] : 'Nicht klassifiziert' }}</dd>
      <dt>Strategische Wichtigkeit</dt><dd>{{ profile.capabilityStrategicImportance ? `${profile.capabilityStrategicImportance} / 5` : 'Offen' }}</dd>
    </template>
    <template v-else-if="kind === 'data'">
      <dt>Klassifikation</dt><dd>{{ profile.dataClassification ? DATA_CLASSIFICATION_LABELS[profile.dataClassification] : 'Offen' }}</dd>
      <dt>Granularität</dt><dd>{{ profile.dataGranularity ? DATA_GRANULARITY_LABELS[profile.dataGranularity] : 'Offen' }}</dd>
      <dt>Personendaten</dt><dd>{{ profile.dataContainsPersonalData == null ? 'Offen' : profile.dataContainsPersonalData ? 'Ja' : 'Nein' }}</dd>
    </template>
    <template v-else>
      <dt>Standardstatus</dt><dd>{{ profile.standardStatus ? publicStandardLabels[profile.standardStatus] : 'Noch nicht bewertet' }}</dd>
      <dt>Strategische Empfehlung</dt><dd>{{ profile.strategicRecommendation ? publicStrategyLabels[profile.strategicRecommendation] : 'Noch nicht bewertet' }}</dd>
    </template>
  </dl>
</template>
<style scoped>
dt { margin-top: .5rem; color: var(--text-secondary); }
dd { margin: .15rem 0; white-space: pre-wrap; }
</style>
