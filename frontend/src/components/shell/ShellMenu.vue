<script setup lang="ts">
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'

/**
 * Accessible dropdown used by all menus of the global bar (NF-01):
 * Enter/Space/click opens, Esc closes and returns focus to the trigger, arrow keys move between `role="menuitem"`
 * entries. `role="dialog"` (inbox) skips arrow navigation but keeps Esc/focus handling.
 */
const props = withDefaults(
  defineProps<{
    /** Accessible name of the trigger button. */
    label: string
    align?: 'left' | 'right'
    role?: 'menu' | 'dialog'
    disabled?: boolean
    triggerClass?: string
    panelClass?: string
    /** Marks the trigger as the current page (last path segment, aria-current). */
    current?: boolean
    /**
     * Renders the panel at the end of `<body>` with fixed coordinates, so that it is not clipped by scrolling or
     * `overflow: hidden` containers (e.g. row menus inside tables). The panel closes when the page scrolls or resizes.
     */
    floating?: boolean
  }>(),
  { align: 'left', role: 'menu', disabled: false, triggerClass: '', panelClass: '', current: false, floating: false },
)

const emit = defineEmits<{ open: []; close: [] }>()

const root = ref<HTMLElement | null>(null)
const trigger = ref<HTMLButtonElement | null>(null)
const panel = ref<HTMLElement | null>(null)
const isOpen = ref(false)
const floatingStyle = ref<Record<string, string>>({})

const VIEWPORT_GAP = 8

/** Fixed position below (or above, if there is no room) the trigger, kept inside the viewport. */
function placeFloatingPanel() {
  if (!props.floating || !trigger.value || !panel.value) return
  const rect = trigger.value.getBoundingClientRect()
  const width = panel.value.offsetWidth
  const height = panel.value.offsetHeight
  let top = rect.bottom + 6
  if (top + height > window.innerHeight - VIEWPORT_GAP && rect.top - 6 - height >= VIEWPORT_GAP) {
    top = rect.top - 6 - height
  }
  let left = props.align === 'right' ? rect.right - width : rect.left
  left = Math.max(VIEWPORT_GAP, Math.min(left, window.innerWidth - width - VIEWPORT_GAP))
  floatingStyle.value = { top: `${Math.round(top)}px`, left: `${Math.round(left)}px`, right: 'auto' }
}

function onViewportChange(event: Event) {
  if (!isOpen.value || !props.floating) return
  if (event.target instanceof Node && panel.value?.contains(event.target)) return
  close(false)
}

function items(): HTMLElement[] {
  if (!panel.value) return []
  return Array.from(
    panel.value.querySelectorAll<HTMLElement>('[role="menuitem"]:not([disabled]):not([aria-disabled="true"])'),
  )
}

async function open() {
  if (props.disabled || isOpen.value) return
  isOpen.value = true
  emit('open')
  await nextTick()
  placeFloatingPanel()
  if (props.role === 'menu') {
    // Start on the current entry (e.g. the active tenant) so the focus ring never suggests another one is active
    const first = items().find((i) => i.getAttribute('aria-current') === 'true') ?? items()[0]
    if (first) first.focus()
    else panel.value?.focus()
  } else {
    panel.value?.focus()
  }
}

function close(returnFocus = true) {
  if (!isOpen.value) return
  isOpen.value = false
  emit('close')
  if (returnFocus) void nextTick(() => trigger.value?.focus())
}

function toggle() {
  if (isOpen.value) close()
  else void open()
}

function onTriggerKeydown(event: KeyboardEvent) {
  if (event.key === 'ArrowDown' && props.role === 'menu') {
    event.preventDefault()
    void open()
  }
}

function onPanelKeydown(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    event.preventDefault()
    event.stopPropagation()
    close()
    return
  }
  if (props.role !== 'menu') return
  const list = items()
  if (list.length === 0) return
  const index = list.indexOf(document.activeElement as HTMLElement)
  let next = -1
  if (event.key === 'ArrowDown') next = index < 0 ? 0 : (index + 1) % list.length
  else if (event.key === 'ArrowUp') next = index <= 0 ? list.length - 1 : index - 1
  else if (event.key === 'Home') next = 0
  else if (event.key === 'End') next = list.length - 1
  else if (event.key === 'Tab') {
    close(false)
    return
  }
  if (next >= 0) {
    event.preventDefault()
    list[next].focus()
  }
}

function onDocumentPointerDown(event: MouseEvent) {
  const target = event.target as Node
  if (isOpen.value && root.value && !root.value.contains(target) && !panel.value?.contains(target)) {
    close(false)
  }
}

onMounted(() => {
  document.addEventListener('mousedown', onDocumentPointerDown)
  window.addEventListener('scroll', onViewportChange, true)
  window.addEventListener('resize', onViewportChange)
})
onBeforeUnmount(() => {
  document.removeEventListener('mousedown', onDocumentPointerDown)
  window.removeEventListener('scroll', onViewportChange, true)
  window.removeEventListener('resize', onViewportChange)
})

watch(
  () => props.disabled,
  (disabled) => {
    if (disabled) close(false)
  },
)

defineExpose({ close, open, isOpen })
</script>

<template>
  <div ref="root" class="shell-menu">
    <button
      ref="trigger"
      type="button"
      class="shell-menu-trigger"
      :class="triggerClass"
      :aria-label="label"
      :aria-haspopup="role === 'menu' ? 'menu' : 'dialog'"
      :aria-expanded="isOpen"
      :aria-current="current ? 'page' : undefined"
      :disabled="disabled"
      @click="toggle"
      @keydown="onTriggerKeydown"
    >
      <slot name="trigger" :open="isOpen" />
    </button>
    <Teleport to="body" :disabled="!floating">
      <div
        v-if="isOpen"
        ref="panel"
        class="shell-menu-panel"
        :class="[`align-${align}`, panelClass, { 'is-floating': floating }]"
        :style="floating ? floatingStyle : undefined"
        :role="role"
        :aria-label="label"
        tabindex="-1"
        @keydown="onPanelKeydown"
      >
        <slot :close="close" />
      </div>
    </Teleport>
  </div>
</template>

<style>
.shell-menu {
  position: relative;
  display: inline-flex;
  min-width: 0;
}

.shell-menu-trigger {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  min-width: 0;
  padding: 4px 6px;
  border: 1px solid transparent;
  border-radius: var(--radius-sm);
  background: transparent;
  color: inherit;
  font: inherit;
  cursor: pointer;
}

.shell-menu-trigger:hover:not(:disabled),
.shell-menu-trigger[aria-expanded='true'] {
  background: var(--bg-hover);
}

.shell-menu-trigger:focus-visible,
.shell-menu-panel [role='menuitem']:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}

.shell-menu-trigger:disabled {
  opacity: 0.55;
  cursor: not-allowed;
}

.shell-menu-panel {
  position: absolute;
  top: calc(100% + 6px);
  z-index: 900;
  min-width: 220px;
  max-width: 360px;
  padding: 6px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  box-shadow: var(--shadow-md);
  outline: none;
}

.shell-menu-panel.is-floating {
  position: fixed;
}

.shell-menu-panel.align-left {
  left: 0;
}

.shell-menu-panel.align-right {
  right: 0;
}

.shell-menu-item {
  display: flex;
  align-items: center;
  gap: 8px;
  width: 100%;
  padding: 7px 9px;
  border: none;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-primary);
  font: inherit;
  font-size: 13px;
  text-align: left;
  cursor: pointer;
}

.shell-menu-item:hover:not(:disabled),
.shell-menu-item:focus-visible {
  background: var(--bg-hover);
}

.shell-menu-item:disabled {
  color: var(--text-muted);
  opacity: 0.55;
  cursor: not-allowed;
}

.shell-menu-item[aria-current='true'] {
  background: var(--accent-soft);
  font-weight: 700;
  color: var(--accent);
}

.shell-menu-item[aria-current='true']:hover:not(:disabled),
.shell-menu-item[aria-current='true']:focus-visible {
  background: var(--bg-active);
}

.shell-menu-item .shell-menu-check {
  margin-left: auto;
  flex-shrink: 0;
}

.shell-menu-item .shell-menu-item-end {
  margin-left: auto;
  color: var(--text-muted);
  font-size: 11.5px;
}

.shell-menu-heading {
  padding: 6px 9px 3px;
  color: var(--text-muted);
  font-size: 10.5px;
  font-weight: 700;
  letter-spacing: 0.04em;
  text-transform: uppercase;
}

.shell-menu-sep {
  height: 1px;
  margin: 5px 2px;
  background: var(--border);
}

.shell-menu-note {
  padding: 6px 9px;
  color: var(--text-muted);
  font-size: 12px;
}
</style>
