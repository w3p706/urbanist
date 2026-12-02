<script setup lang="ts">
import type { Component } from 'vue'

defineProps<{
  title: string
  icon?: Component
  subtitle?: string
}>()
</script>

<template>
  <section class="dash-card" :aria-label="title">
    <header class="dash-card-head">
      <component :is="icon" v-if="icon" :size="16" class="dash-card-icon" aria-hidden="true" />
      <h2>{{ title }}</h2>
      <span v-if="subtitle" class="dash-card-sub">{{ subtitle }}</span>
      <div class="dash-card-actions"><slot name="actions" /></div>
    </header>
    <div class="dash-card-body"><slot /></div>
  </section>
</template>

<style>
/* Shared look of the cards of the tenant overview (classes are prefixed `dash-` on purpose). */
.dash-card {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  box-shadow: var(--shadow-xs);
  display: flex;
  flex-direction: column;
  min-width: 0;
}
.dash-card-head {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  padding: 0.75rem 1rem;
  border-bottom: 1px solid var(--border);
}
.dash-card-head h2 {
  margin: 0;
  font-size: 0.9375rem;
  font-weight: 650;
  color: var(--text-primary);
}
.dash-card-icon {
  color: var(--accent);
  flex-shrink: 0;
}
.dash-card-sub {
  font-size: 0.75rem;
  color: var(--text-muted);
}
.dash-card-actions {
  margin-left: auto;
  display: flex;
  gap: 0.375rem;
}
.dash-card-body {
  padding: 0.875rem 1rem 1rem;
  display: flex;
  flex-direction: column;
  gap: 0.875rem;
  min-width: 0;
}
.dash-kpi-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(8.5rem, 1fr));
  gap: 0.5rem;
}
.dash-sub-title {
  margin: 0;
  font-size: 0.6875rem;
  font-weight: 650;
  letter-spacing: 0.04em;
  text-transform: uppercase;
  color: var(--text-muted);
}
.dash-muted {
  font-size: 0.8125rem;
  color: var(--text-secondary);
  margin: 0;
}
.dash-empty {
  font-size: 0.8125rem;
  color: var(--text-muted);
  margin: 0;
}
</style>
