<script setup lang="ts">
import { computed } from 'vue'
import { useRouter, type RouteLocationRaw } from 'vue-router'
import { ChevronDown, ChevronRight, Ellipsis } from 'lucide-vue-next'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import { middleTruncate } from '@/utils/middleTruncate'

export interface PathSegment {
  key: string
  label: string
  /** Full name for the tooltip (long names are truncated in the middle). */
  title?: string
  /** Renders a dropdown whose content comes from the slot `menu-<key>`. */
  menu?: boolean
  /** Accessible name of the dropdown trigger. */
  menuLabel?: string
  /** Small dot (e.g. unread mentions in other tenants). */
  dot?: boolean
  /** Badge after the label (e.g. role of the person in the workspace). */
  badge?: { text: string; title: string }
  /** Target when the segment is shown in the collapsed overflow menu on narrow screens. */
  to?: RouteLocationRaw
  /** Maximum label length before truncation in the middle. */
  maxLength?: number
  /** Muted addition after the label (e.g. the view type), hidden first on narrow paths (REQ-IA-02 MO-15). */
  suffix?: string
}

const props = defineProps<{ segments: PathSegment[] }>()
const emit = defineEmits<{ 'menu-open': [key: string] }>()

const router = useRouter()
const lastIndex = computed(() => props.segments.length - 1)
const overflowSegments = computed(() => props.segments.slice(0, -1))

function shown(segment: PathSegment): string {
  return middleTruncate(segment.label, segment.maxLength ?? 60)
}

function go(segment: PathSegment, close: () => void) {
  close()
  if (segment.to) void router.push(segment.to)
}
</script>

<template>
  <nav class="path" aria-label="Pfad">
    <!-- Narrow screens: only the last segment, the others live in this menu (NF-03) -->
    <ShellMenu v-if="overflowSegments.length > 0" label="Pfad anzeigen" class="path-overflow" trigger-class="path-overflow-btn">
      <template #trigger><Ellipsis :size="15" /></template>
      <template #default="{ close }">
        <button
          v-for="segment in overflowSegments"
          :key="segment.key"
          type="button"
          role="menuitem"
          class="shell-menu-item"
          @click="go(segment, close)"
        >
          {{ segment.label }}
        </button>
      </template>
    </ShellMenu>

    <ol class="path-list">
      <li
        v-for="(segment, index) in segments"
        :key="segment.key"
        class="crumb"
        :class="{ 'is-last': index === lastIndex }"
      >
        <ShellMenu
          v-if="segment.menu"
          :label="segment.menuLabel ?? segment.label"
          trigger-class="crumb-trigger"
          :current="index === lastIndex"
          @open="emit('menu-open', segment.key)"
        >
          <template #trigger>
            <span class="crumb-label" :title="segment.title ?? segment.label">{{ shown(segment) }}</span>
            <span v-if="segment.dot" class="crumb-dot" title="Ungelesene Mitteilungen in anderen Mandanten" />
            <ChevronDown :size="13" class="crumb-caret" />
          </template>
          <template #default="{ close }">
            <slot :name="`menu-${segment.key}`" :close="close" />
          </template>
        </ShellMenu>
        <router-link
          v-else-if="segment.to && index < lastIndex"
          :to="segment.to"
          class="crumb-text crumb-link"
          :title="segment.title ?? segment.label"
        >
          {{ shown(segment) }}
        </router-link>
        <span
          v-else
          class="crumb-text"
          :aria-current="index === lastIndex ? 'page' : undefined"
          :title="segment.title ?? segment.label"
        >
          {{ shown(segment) }}
        </span>
        <span v-if="segment.suffix" class="crumb-suffix" :title="segment.title ?? segment.label">
          · {{ segment.suffix }}
        </span>
        <span v-if="segment.badge" class="badge badge-warning crumb-badge" :title="segment.badge.title">
          {{ segment.badge.text }}
        </span>
        <ChevronRight v-if="index < lastIndex" :size="14" class="crumb-sep" aria-hidden="true" />
      </li>
    </ol>
  </nav>
</template>

<style scoped>
.path {
  display: flex;
  align-items: center;
  gap: 4px;
  min-width: 0;
  flex: 0 1 auto;
}

/* Names are only shortened when the bar really runs out of space: the text ellipsis kicks in as the last resort,
   the (generous) middle truncation only guards against extreme lengths. */
.crumb :deep(.shell-menu),
.crumb :deep(.crumb-trigger) {
  min-width: 0;
}

.path-list {
  display: flex;
  align-items: center;
  gap: 2px;
  margin: 0;
  padding: 0;
  list-style: none;
  min-width: 0;
}

.crumb {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  min-width: 0;
  font-size: 13px;
  color: var(--text-secondary);
}

/* The last segment (usually the view name) gives way first; earlier ones keep their text */
.crumb:not(.is-last) {
  flex-shrink: 0;
}

.crumb:not(.is-last) .crumb-text,
.crumb:not(.is-last) .crumb-label {
  max-width: 260px;
}

.crumb.is-last,
.crumb.is-last :deep(.crumb-trigger) {
  color: var(--text-primary);
  font-weight: 700;
}

.crumb-text,
.crumb-label {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.crumb-text {
  padding: 4px 6px;
}

.crumb-link {
  color: inherit;
  text-decoration: none;
  border-radius: var(--radius-sm);
}

.crumb-link:hover {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.crumb-link:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}

.crumb-suffix {
  flex-shrink: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--text-muted);
  font-weight: 400;
}

.crumb-caret,
.crumb-sep {
  color: var(--text-muted);
  flex-shrink: 0;
}

.crumb-dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background: var(--primary-vivid);
  flex-shrink: 0;
}

.crumb-badge {
  white-space: nowrap;
  cursor: help;
}

.path-overflow {
  display: none;
}

/* Narrow path: the view type disappears first, it stays in the tooltip of the view name (MO-15) */
@media (max-width: 1180px) {
  .crumb-suffix {
    display: none;
  }
}

@media (max-width: 800px) {
  .path-overflow {
    display: inline-flex;
  }

  .crumb:not(.is-last) {
    display: none;
  }
}
</style>
