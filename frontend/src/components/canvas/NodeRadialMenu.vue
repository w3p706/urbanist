<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch, type Component } from 'vue'
import {
  ArrowDownLeft,
  ArrowLeftRight,
  ArrowUpRight,
  Compass,
  MessageSquare,
  Pencil,
  Sparkles,
  Trash2,
  X,
  Zap,
} from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { VIEW_TYPE_LABELS, type ImpactAnalysisDirection } from '@/types/models'
import {
  buildRadialActions,
  clampMenuCenter,
  firstEnabledIndex,
  layoutPills,
  layoutRadialButtons,
  nextEnabledIndex,
  type RadialActionId,
} from '@/utils/radialMenu'
import type { NodeMenuRequest } from '@/components/canvas/nodeActionMenu'

const props = defineProps<{
  request: NodeMenuRequest
}>()

const emit = defineEmits<{
  close: []
  select: [action: RadialActionId, payload?: { viewId?: string; direction?: ImpactAnalysisDirection }]
}>()

const workspace = useWorkspaceStore()

/** Diameter of an action button, distance of the button centres from the menu centre. */
const BTN = 42
const ORBIT = 64
const R_OUT = ORBIT + BTN / 2
const PAD = 6
const BOX = (R_OUT + PAD) * 2
const MAX_VIEW_PILLS = 7

const ICONS: Record<RadialActionId, Component> = {
  edit: Pencil,
  comments: MessageSquare,
  views: Compass,
  impact: Zap,
  ai: Sparkles,
  remove: Trash2,
}

const rootRef = ref<HTMLElement | null>(null)
const segmentRefs = ref<(HTMLButtonElement | null)[]>([])
const pillRefs = ref<(HTMLButtonElement | null)[]>([])
const hoveredIndex = ref<number | null>(null)
const focusedIndex = ref(0)
const submenu = ref<'views' | 'impact' | null>(null)
const viewport = ref({ width: window.innerWidth, height: window.innerHeight })

const element = computed(() => workspace.elementById.get(props.request.elementId) ?? null)

const otherViews = computed(() =>
  workspace
    .getViewsForElement(props.request.elementId)
    .filter((v) => v.id !== workspace.activeViewId)
    .sort((a, b) => a.name.localeCompare(b.name, 'de')),
)

const impactActive = computed(
  () => workspace.impactAnalysis?.rootElement.elementId === props.request.elementId,
)

const actions = computed(() =>
  buildRadialActions({
    canEditElement: workspace.canEditElement(props.request.elementId),
    canComment: workspace.canComment,
    canEditViewContent: workspace.canEditActiveViewContent,
    hasStagedAiDraft: workspace.hasStagedAiDraft,
    otherViewCount: otherViews.value.length,
    impactActiveForElement: impactActive.value,
  }),
)

// Extra room for the label above the buttons
const center = computed(() => clampMenuCenter(props.request.anchor, R_OUT + PAD + 24, viewport.value))

const hasOpenComments = computed(
  () => workspace.canComment && workspace.getOpenCommentCount('Element', props.request.elementId) > 0,
)

const slots = computed(() => layoutRadialButtons(actions.value.length, BOX / 2, BOX / 2, ORBIT))

const keyboardMode = ref(false)

const hubLabel = computed(() => {
  const idx = hoveredIndex.value ?? (keyboardMode.value && !submenu.value ? focusedIndex.value : null)
  const action = idx !== null ? actions.value[idx] : null
  if (action) return action.disabled && action.disabledReason ? action.disabledReason : action.label
  if (submenu.value === 'views') return 'View wählen'
  if (submenu.value === 'impact') return 'Richtung wählen'
  return element.value?.title ?? ''
})

const hubLabelIsAction = computed(
  () => hoveredIndex.value !== null || (keyboardMode.value && !submenu.value),
)

interface PillItem {
  key: string
  label: string
  hint?: string
  icon?: Component
  run: () => void
}

const pills = computed<PillItem[]>(() => {
  if (submenu.value === 'views') {
    const list = otherViews.value
    const visible = list.length > MAX_VIEW_PILLS ? list.slice(0, MAX_VIEW_PILLS - 1) : list
    const items: PillItem[] = visible.map((v) => ({
      key: v.id,
      label: v.name,
      hint: VIEW_TYPE_LABELS[v.viewType],
      run: () => emit('select', 'views', { viewId: v.id }),
    }))
    if (list.length > visible.length) {
      items.push({
        key: '__more',
        label: `+${list.length - visible.length} weitere …`,
        hint: 'Alle Darstellungen in Views anzeigen',
        run: () => emit('select', 'views'),
      })
    }
    return items
  }
  if (submenu.value === 'impact') {
    const dirs: Array<{ dir: ImpactAnalysisDirection; label: string; hint: string; icon: Component }> = [
      { dir: 'downstream', label: 'Wirkungsbereich', hint: 'Was ist betroffen?', icon: ArrowUpRight },
      { dir: 'upstream', label: 'Abhängigkeiten', hint: 'Wovon hängt es ab?', icon: ArrowDownLeft },
      { dir: 'both', label: 'Beide', hint: 'Wirkungsbereich und Abhängigkeiten', icon: ArrowLeftRight },
    ]
    return dirs.map((d) => ({
      key: d.dir,
      label: d.label,
      hint: d.hint,
      icon: d.icon,
      run: () => emit('select', 'impact', { direction: d.dir }),
    }))
  }
  return []
})

const submenuIndex = computed(() =>
  submenu.value ? actions.value.findIndex((a) => a.id === submenu.value) : -1,
)

const PILL_HEIGHT = 28
const pillLayout = computed(() => {
  if (!submenu.value || submenuIndex.value < 0) return null
  const seg = slots.value[submenuIndex.value]
  return layoutPills(center.value, R_OUT, seg.midDeg, pills.value.length, viewport.value, {
    pillHeight: PILL_HEIGHT,
    gap: 6,
    offset: 10,
    maxPillWidth: 280,
  })
})

const boxStyle = computed(() => ({
  left: `${center.value.x - BOX / 2}px`,
  top: `${center.value.y - BOX / 2}px`,
  width: `${BOX}px`,
  height: `${BOX}px`,
}))

function pillStyle(i: number) {
  const layout = pillLayout.value
  const item = layout?.items[i]
  if (!layout || !item) return {}
  return {
    left: `${item.x}px`,
    top: `${item.y}px`,
    height: `${PILL_HEIGHT}px`,
    transform: layout.side === 'left' ? 'translateX(-100%)' : undefined,
    animationDelay: `${i * 25}ms`,
  }
}

function activate(index: number) {
  const action = actions.value[index]
  if (!action || action.disabled) return
  focusedIndex.value = index
  if (action.hasSubmenu && (action.id === 'views' || action.id === 'impact')) {
    submenu.value = submenu.value === action.id ? null : action.id
    if (submenu.value) void nextTick(() => pillRefs.value[0]?.focus())
    return
  }
  emit('select', action.id)
}

function focusSegment(index: number) {
  if (index < 0) return
  focusedIndex.value = index
  void nextTick(() => segmentRefs.value[index]?.focus())
}

function closeSubmenu() {
  submenu.value = null
  focusSegment(focusedIndex.value)
}

function onKeydown(event: KeyboardEvent) {
  keyboardMode.value = true
  hoveredIndex.value = null
  const inPills = submenu.value !== null && pillRefs.value.some((p) => p === document.activeElement)
  switch (event.key) {
    case 'Escape':
      event.preventDefault()
      event.stopPropagation()
      if (submenu.value) closeSubmenu()
      else emit('close')
      return
    case 'Tab':
      // Keep focus inside the menu.
      event.preventDefault()
      return
  }

  if (inPills) {
    const idx = pillRefs.value.findIndex((p) => p === document.activeElement)
    const n = pills.value.length
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      const next = (idx + (event.key === 'ArrowDown' ? 1 : -1) + n) % n
      pillRefs.value[next]?.focus()
    } else if (
      (event.key === 'ArrowLeft' && pillLayout.value?.side === 'right') ||
      (event.key === 'ArrowRight' && pillLayout.value?.side === 'left')
    ) {
      event.preventDefault()
      closeSubmenu()
    }
    return
  }

  switch (event.key) {
    case 'ArrowRight':
    case 'ArrowDown':
      event.preventDefault()
      submenu.value = null
      focusSegment(nextEnabledIndex(actions.value, focusedIndex.value, 1))
      break
    case 'ArrowLeft':
    case 'ArrowUp':
      event.preventDefault()
      submenu.value = null
      focusSegment(nextEnabledIndex(actions.value, focusedIndex.value, -1))
      break
    case 'Home':
      event.preventDefault()
      focusSegment(firstEnabledIndex(actions.value))
      break
    case 'End': {
      event.preventDefault()
      const last = [...actions.value].reverse().findIndex((a) => !a.disabled)
      if (last >= 0) focusSegment(actions.value.length - 1 - last)
      break
    }
    case 'Enter':
    case ' ':
      event.preventDefault()
      activate(focusedIndex.value)
      break
  }
}

function onDocumentPointerDown(event: PointerEvent) {
  const target = event.target as Node | null
  if (target && rootRef.value?.contains(target)) return
  emit('close')
}

function onViewportChange() {
  emit('close')
}

function onWindowResize() {
  viewport.value = { width: window.innerWidth, height: window.innerHeight }
  emit('close')
}

// Close an open submenu when its action disappears (e.g. last other view removed remotely).
watch(actions, (list) => {
  if (submenu.value && !list.some((a) => a.id === submenu.value && a.hasSubmenu)) submenu.value = null
  if (focusedIndex.value >= list.length) focusedIndex.value = Math.max(0, firstEnabledIndex(list))
})

onMounted(() => {
  document.addEventListener('pointerdown', onDocumentPointerDown, true)
  window.addEventListener('resize', onWindowResize)
  window.addEventListener('blur', onViewportChange)
  focusSegment(Math.max(0, firstEnabledIndex(actions.value)))
})

onBeforeUnmount(() => {
  document.removeEventListener('pointerdown', onDocumentPointerDown, true)
  window.removeEventListener('resize', onWindowResize)
  window.removeEventListener('blur', onViewportChange)
  const back = props.request.returnFocus
  if (back && back.isConnected) back.focus({ preventScroll: true })
})
</script>

<template>
  <Teleport to="body">
    <div
      ref="rootRef"
      class="node-radial-menu"
      @keydown="onKeydown"
      @contextmenu.prevent
    >
      <div class="radial-box" :style="boxStyle">
        <div class="radial-ring" role="menu" :aria-label="`Aktionen für ${element?.title ?? 'Element'}`">
          <button
            v-for="(action, i) in actions"
            :key="action.id"
            :ref="(el) => (segmentRefs[i] = el as HTMLButtonElement | null)"
            type="button"
            class="radial-btn"
            :class="{
              'is-disabled': action.disabled,
              'is-active': action.active,
              'is-open': submenu === action.id,
              'is-destructive': action.destructive,
            }"
            :style="{
              left: `${slots[i]?.center.x}px`,
              top: `${slots[i]?.center.y}px`,
              width: `${BTN}px`,
              height: `${BTN}px`,
              animationDelay: `${i * 18}ms`,
            }"
            role="menuitem"
            :tabindex="focusedIndex === i ? 0 : -1"
            :aria-label="
              (action.disabled && action.disabledReason ? `${action.label} – ${action.disabledReason}` : action.label) +
              (action.id === 'comments' && hasOpenComments ? ' (offene Kommentare)' : '')
            "
            :aria-disabled="action.disabled || undefined"
            :aria-haspopup="action.hasSubmenu ? 'menu' : undefined"
            :aria-expanded="action.hasSubmenu ? submenu === action.id : undefined"
            :aria-pressed="action.id === 'impact' ? Boolean(action.active) : undefined"
            @pointerenter="hoveredIndex = i"
            @pointerleave="hoveredIndex = null"
            @focus="focusedIndex = i"
            @click="activate(i)"
          >
            <component :is="ICONS[action.id]" :size="18" aria-hidden="true" />
            <span v-if="action.id === 'comments' && hasOpenComments" class="radial-dot" aria-hidden="true" />
          </button>
        </div>

        <button
          type="button"
          class="radial-close"
          tabindex="-1"
          aria-label="Menü schliessen"
          title="Schliessen (Esc)"
          @click="emit('close')"
        >
          <X :size="12" />
        </button>

        <span class="radial-label" :class="{ 'is-action': hubLabelIsAction }" aria-live="polite">{{ hubLabel }}</span>
      </div>

      <div
        v-if="submenu && pillLayout"
        class="radial-pills"
        :class="`side-${pillLayout.side}`"
        role="menu"
        :aria-label="submenu === 'views' ? 'Views mit diesem Element' : 'Richtung der Auswirkung'"
      >
        <button
          v-for="(pill, i) in pills"
          :key="pill.key"
          :ref="(el) => (pillRefs[i] = el as HTMLButtonElement | null)"
          type="button"
          class="radial-pill"
          role="menuitem"
          :aria-label="pill.hint && submenu === 'views' ? `${pill.label} (${pill.hint})` : pill.label"
          :title="pill.hint"
          :style="pillStyle(i)"
          @click="pill.run()"
        >
          <component :is="pill.icon" v-if="pill.icon" :size="13" />
          <span class="pill-label">{{ pill.label }}</span>
          <span v-if="pill.hint && submenu === 'views'" class="pill-hint">{{ pill.hint }}</span>
        </button>
      </div>
    </div>
  </Teleport>
</template>

<style scoped>
.node-radial-menu {
  position: fixed;
  inset: 0;
  z-index: 900;
  pointer-events: none;
  font-family: var(--font-sans);
}

.radial-box {
  position: fixed;
  pointer-events: none;
  animation: radial-in 0.14s ease-out;
  filter: drop-shadow(0 8px 20px rgba(24, 28, 32, 0.18));
}

@keyframes radial-in {
  from {
    opacity: 0;
    transform: scale(0.85);
  }
  to {
    opacity: 1;
    transform: scale(1);
  }
}

.radial-ring {
  position: absolute;
  inset: 0;
}

.radial-btn {
  position: absolute;
  transform: translate(-50%, -50%);
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 0;
  border-radius: 999px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  color: var(--text-secondary);
  box-shadow: 0 2px 8px rgba(24, 28, 32, 0.16);
  cursor: pointer;
  pointer-events: all;
  animation: btn-in 0.16s ease-out both;
  transition: background 0.1s ease, color 0.1s ease, border-color 0.1s ease, box-shadow 0.1s ease;
}

@keyframes btn-in {
  from {
    opacity: 0;
    transform: translate(-50%, -50%) scale(0.6);
  }
  to {
    opacity: 1;
    transform: translate(-50%, -50%) scale(1);
  }
}

.radial-btn:hover,
.radial-btn:focus-visible {
  outline: none;
  border-color: var(--accent);
  color: var(--accent);
  box-shadow: 0 0 0 3px var(--accent-soft), 0 2px 8px rgba(24, 28, 32, 0.16);
}

.radial-btn.is-open {
  background: var(--text-primary);
  border-color: var(--text-primary);
  color: #ffffff;
}

.radial-btn.is-active {
  background: var(--warning-soft);
  border-color: var(--warning);
  color: var(--warning);
}

.radial-btn.is-destructive {
  color: var(--danger);
}

.radial-btn.is-destructive:hover,
.radial-btn.is-destructive:focus-visible {
  border-color: var(--danger);
  background: var(--danger-soft);
  box-shadow: 0 0 0 3px var(--danger-soft), 0 2px 8px rgba(24, 28, 32, 0.16);
}

.radial-btn.is-disabled,
.radial-btn.is-disabled:hover {
  cursor: not-allowed;
  background: var(--bg-subtle);
  border-color: var(--border);
  color: var(--border-strong);
  box-shadow: 0 1px 4px rgba(24, 28, 32, 0.1);
}

.radial-dot {
  position: absolute;
  top: 2px;
  right: 2px;
  width: 10px;
  height: 10px;
  border-radius: 999px;
  background: var(--accent);
  border: 2px solid var(--bg-surface);
}

.radial-close {
  position: absolute;
  left: 50%;
  top: 50%;
  width: 24px;
  height: 24px;
  transform: translate(-50%, -50%);
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 0;
  border-radius: 999px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  color: var(--text-muted);
  cursor: pointer;
  pointer-events: all;
}

.radial-close:hover {
  color: var(--text-primary);
  border-color: var(--border-strong);
}

/* Above the menu: the pills of the lower buttons (views, impact) take the space below and to the sides */
.radial-label {
  position: absolute;
  left: 50%;
  bottom: calc(100% + 2px);
  transform: translateX(-50%);
  max-width: 220px;
  padding: 3px 10px;
  border-radius: 999px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  box-shadow: var(--shadow-sm);
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  pointer-events: none;
}

.radial-label.is-action {
  color: var(--text-primary);
}

.radial-pills {
  position: fixed;
  inset: 0;
  pointer-events: none;
}

.radial-pill {
  position: fixed;
  pointer-events: all;
  display: inline-flex;
  align-items: center;
  gap: 6px;
  max-width: 280px;
  padding: 0 12px;
  border-radius: 999px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  color: var(--text-primary);
  font-size: 12px;
  font-weight: 500;
  white-space: nowrap;
  cursor: pointer;
  box-shadow: var(--shadow-sm);
  animation: pill-in 0.14s ease-out both;
}

.side-left .radial-pill {
  flex-direction: row-reverse;
}

@keyframes pill-in {
  from {
    opacity: 0;
  }
  to {
    opacity: 1;
  }
}

.radial-pill:hover,
.radial-pill:focus-visible {
  outline: none;
  border-color: var(--accent);
  background: var(--accent-soft);
  color: var(--accent-hover);
}

.pill-label {
  flex: 0 1 auto;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
}

.pill-hint {
  flex: 0 3 auto;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 10.5px;
  color: var(--text-muted);
}
</style>
