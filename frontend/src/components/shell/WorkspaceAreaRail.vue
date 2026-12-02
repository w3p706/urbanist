<script setup lang="ts">
import { computed, ref, type Component } from 'vue'
import { Flag, MessageSquare, PieChart, Settings, ShieldCheck, Workflow } from 'lucide-vue-next'
import {
  areaRoute,
  isMacPlatform,
  shortcutLabel,
  type WorkspaceArea,
  type WorkspaceAreaDefinition,
} from '@/utils/workspaceAreas'

/**
 * Fixed area navigation at the left edge of every studio page (REQ-IA-03). Icons only, no counters (BN-20); the name and
 * shortcut appear as a tooltip after 300 ms on hover and keyboard focus and are the accessible name.
 */
const props = defineProps<{
  /** Visible areas in rail order (R-01: no gaps for hidden ones). */
  areas: readonly WorkspaceAreaDefinition[]
  active: WorkspaceArea
  projectId: string
  /** Short code of the last active view: the model link reopens it (BN-12). */
  modelShortCode?: string | null
  /** Last selected tab per area (quality, settings): the link reopens it (BN-13). */
  tabs?: Partial<Record<WorkspaceArea, string>>
}>()

const icons: Record<WorkspaceArea, Component> = {
  model: Workflow,
  portfolio: PieChart,
  transformation: Flag,
  quality: ShieldCheck,
  comments: MessageSquare,
  settings: Settings,
}

const isMac = isMacPlatform()
const navRef = ref<HTMLElement | null>(null)

const mainAreas = computed(() => props.areas.filter((a) => !a.bottom))
const bottomAreas = computed(() => props.areas.filter((a) => a.bottom))

function tooltip(area: WorkspaceAreaDefinition): string {
  return `${area.label} · ${shortcutLabel(area.shortcutNumber, isMac)}`
}

function to(area: WorkspaceAreaDefinition) {
  return areaRoute(area.key, props.projectId, {
    shortCode: area.key === 'model' ? props.modelShortCode : null,
    tab: props.tabs?.[area.key] ?? null,
  })
}

/** Roving tabindex (NF-02): one tab stop, arrow keys move between entries. */
const focusableKey = computed<WorkspaceArea | null>(() => {
  if (props.areas.some((a) => a.key === props.active)) return props.active
  return props.areas[0]?.key ?? null
})

function onKeydown(event: KeyboardEvent) {
  if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp' && event.key !== 'Home' && event.key !== 'End') return
  const links = Array.from(navRef.value?.querySelectorAll<HTMLElement>('a[data-area]') ?? [])
  if (links.length === 0) return
  const current = links.findIndex((l) => l === document.activeElement)
  let next = current
  if (event.key === 'ArrowDown') next = current < 0 ? 0 : (current + 1) % links.length
  else if (event.key === 'ArrowUp') next = current < 0 ? links.length - 1 : (current - 1 + links.length) % links.length
  else if (event.key === 'Home') next = 0
  else next = links.length - 1
  event.preventDefault()
  links[next]?.focus()
}
</script>

<template>
  <nav ref="navRef" class="area-rail" aria-label="Workspace-Bereiche" @keydown="onKeydown">
    <ul class="rail-list rail-main">
      <li v-for="area in mainAreas" :key="area.key">
        <router-link
          :to="to(area)"
          class="rail-item"
          :class="{ active: area.key === active }"
          :data-area="area.key"
          :aria-label="area.label"
          :aria-current="area.key === active ? 'page' : undefined"
          :tabindex="area.key === focusableKey ? 0 : -1"
        >
          <component :is="icons[area.key]" :size="20" aria-hidden="true" />
          <span class="rail-tip" role="presentation">{{ tooltip(area) }}</span>
        </router-link>
      </li>
    </ul>
    <ul v-if="bottomAreas.length > 0" class="rail-list rail-bottom">
      <li v-for="area in bottomAreas" :key="area.key">
        <router-link
          :to="to(area)"
          class="rail-item"
          :class="{ active: area.key === active }"
          :data-area="area.key"
          :aria-label="area.label"
          :aria-current="area.key === active ? 'page' : undefined"
          :tabindex="area.key === focusableKey ? 0 : -1"
        >
          <component :is="icons[area.key]" :size="20" aria-hidden="true" />
          <span class="rail-tip" role="presentation">{{ tooltip(area) }}</span>
        </router-link>
      </li>
    </ul>
  </nav>
</template>

<style scoped>
.area-rail {
  width: 52px;
  flex: 0 0 52px;
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  padding: 8px 0;
  background: var(--bg-surface);
  border-right: 1px solid var(--border);
  /* The tooltip overlaps the neighbouring column. */
  position: relative;
  z-index: 30;
}

.rail-list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
  align-items: center;
}

.rail-bottom {
  padding-top: 8px;
}

.rail-item {
  position: relative;
  display: flex;
  align-items: center;
  justify-content: center;
  width: 40px;
  height: 40px;
  border-radius: var(--radius-md);
  color: var(--text-secondary);
  text-decoration: none;
  transition: background-color 0.12s ease, color 0.12s ease;
}

.rail-item:hover {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.rail-item:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}

.rail-item.active,
.rail-item.active:hover {
  background: var(--accent);
  color: #fff;
}

/* Coloured bar at the left edge of the rail */
.rail-item.active::before {
  content: '';
  position: absolute;
  left: -6px;
  top: 6px;
  bottom: 6px;
  width: 3px;
  border-radius: 0 3px 3px 0;
  background: var(--accent);
}

.rail-tip {
  position: absolute;
  left: calc(100% + 10px);
  top: 50%;
  transform: translateY(-50%);
  padding: 5px 9px;
  border-radius: 6px;
  background: var(--text-primary);
  color: #fff;
  font-size: 12px;
  font-weight: 500;
  white-space: nowrap;
  pointer-events: none;
  opacity: 0;
  visibility: hidden;
  transition: opacity 0.1s ease 0s, visibility 0s linear 0s;
  box-shadow: var(--shadow-md);
}

/* Shown after 300 ms (BN-03) */
.rail-item:hover .rail-tip,
.rail-item:focus-visible .rail-tip {
  opacity: 1;
  visibility: visible;
  transition: opacity 0.1s ease 0.3s, visibility 0s linear 0.3s;
}

@media (prefers-reduced-motion: reduce) {
  .rail-item,
  .rail-tip {
    transition: none !important;
  }
}
</style>
