<script setup lang="ts">
import type { RouteLocationRaw } from 'vue-router'

export interface SettingsPageTab {
  key: string
  label: string
  to: RouteLocationRaw
  count?: number
}

withDefaults(
  defineProps<{
    title: string
    subtitle?: string | null
    navLabel: string
    tabs: readonly SettingsPageTab[]
    activeTab: string
    /**
     * When `true` (default), renders its own scrollable host and centered 1220px container.
     * Set to `false` when already embedded inside `<main class="admin-main">` to avoid double padding.
     */
    contained?: boolean
  }>(),
  {
    subtitle: null,
    contained: true,
  },
)
</script>

<template>
  <div :class="contained ? 'settings-scroll' : 'settings-bare'">
    <div :class="contained ? 'settings-container' : 'settings-bare-inner'">
      <slot name="leading" />

      <header class="settings-head">
        <div class="settings-head-main">
          <div class="settings-title-row">
            <h1>{{ title }}</h1>
            <slot name="badge" />
          </div>
          <p v-if="subtitle" class="settings-subtitle">{{ subtitle }}</p>
        </div>
        <div v-if="$slots.actions" class="settings-head-actions">
          <slot name="actions" />
        </div>
      </header>

      <nav v-if="tabs.length > 0" class="sub-tabs" :aria-label="navLabel">
        <router-link
          v-for="t in tabs"
          :key="t.key"
          :to="t.to"
          class="sub-tab"
          :class="{ active: activeTab === t.key }"
          :aria-current="activeTab === t.key ? 'page' : undefined"
        >
          {{ t.label }}<template v-if="typeof t.count === 'number'"> ({{ t.count }})</template>
        </router-link>
      </nav>

      <slot />
    </div>
  </div>
</template>

<style scoped>
.settings-scroll {
  flex: 1;
  min-width: 0;
  min-height: 0;
  overflow-y: auto;
  background: var(--bg-app);
}

.settings-container {
  width: 100%;
  max-width: 1220px;
  margin: 0 auto;
  padding: 24px 24px 48px;
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.settings-bare {
  min-width: 0;
}

.settings-bare-inner {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.settings-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.settings-head-main {
  min-width: 0;
}

.settings-title-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.settings-title-row h1 {
  margin: 0;
  font-size: 20px;
  font-weight: 800;
}

.settings-subtitle {
  margin: 4px 0 0;
  font-size: 12.5px;
  color: var(--text-secondary);
}

.settings-head-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.sub-tabs {
  display: flex;
  gap: 4px;
  flex-wrap: wrap;
  border-bottom: 1px solid var(--border);
  background: var(--bg-surface);
  border-radius: var(--radius-lg) var(--radius-lg) 0 0;
  padding: 6px 14px 0;
}

.sub-tab {
  padding: 8px 14px;
  font-size: 13px;
  font-weight: 600;
  color: var(--text-secondary);
  text-decoration: none;
  border-bottom: 2px solid transparent;
  margin-bottom: -1px;
}

.sub-tab:hover {
  color: var(--text-primary);
}

.sub-tab:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
  border-radius: 4px;
}

.sub-tab.active {
  color: var(--accent);
  border-bottom-color: var(--accent);
}
</style>
