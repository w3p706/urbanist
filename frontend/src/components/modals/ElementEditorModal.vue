<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { X } from 'lucide-vue-next'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import ElementDetailView from '@/components/element/ElementDetailView.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { ELEMENT_TYPE_META } from '@/types/models'
import { isSaveShortcut } from '@/utils/inspectorDraftRecovery'

/**
 * Context-sensitive editor popup of a model element, opened from the radial menu on the canvas. The body is the shared
 * element detail view (Steckbrief): description, costs and lifecycle first, the assessment further back, with one save
 * bar for all tabs. Unsaved input of all tabs is kept while switching tabs; closing asks first.
 */
const props = defineProps<{
  elementId: string
  /** Requested tab; the ids of the former dialog (`properties`, `application:data` …) are mapped. */
  initialTab?: string | null
}>()

const emit = defineEmits<{
  close: []
  'open-impact': [elementId: string]
  'create-relationship': [payload: { sourceElementId: string }]
  'open-publication': []
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const route = useRoute()

const element = computed(() => workspace.elementById.get(props.elementId) ?? null)
const meta = computed(() => (element.value ? ELEMENT_TYPE_META[element.value.elementType] : null))
const canEdit = computed(() => workspace.canEditElement(props.elementId))

const activeTab = ref<string | null>(props.initialTab ?? null)
const viewRef = ref<InstanceType<typeof ElementDetailView> | null>(null)
const dirty = ref(false)

watch(dirty, (value) => {
  workspace.elementEditorDirty = value
})

// ─── Closing: ask when there is unsaved input ─────────────────────────────────────────────
const confirmClose = ref(false)
const savingAll = ref(false)

function requestClose() {
  if (dirty.value) {
    confirmClose.value = true
    return
  }
  emit('close')
}

function discardAndClose() {
  viewRef.value?.discardAll()
  confirmClose.value = false
  emit('close')
}

async function saveAndClose() {
  if (!viewRef.value) return
  savingAll.value = true
  try {
    if (!(await viewRef.value.saveAll())) return
    confirmClose.value = false
    emit('close')
  } finally {
    savingAll.value = false
  }
}

/** ⌘S / Ctrl+S saves all tabs of the popup; captured first, so the context panel behind it does not save. */
function onSaveShortcut(event: KeyboardEvent) {
  if (!isSaveShortcut(event) || event.defaultPrevented) return
  event.preventDefault()
  if (!dirty.value || !viewRef.value || savingAll.value) return
  savingAll.value = true
  void viewRef.value.saveAll().finally(() => {
    savingAll.value = false
  })
}

function onKeydown(event: KeyboardEvent) {
  if (event.key !== 'Escape' || event.defaultPrevented) return
  event.preventDefault()
  if (confirmClose.value) confirmClose.value = false
  else requestClose()
}

// The element was deleted (here or by someone else): nothing left to edit
watch(
  () => Boolean(element.value),
  (exists) => {
    if (!exists) {
      toast.info('Das Element wurde gelöscht.')
      emit('close')
    }
  },
)

// Leaving the page (other area, other view by link) closes the popup
watch(
  () => route.fullPath,
  () => emit('close'),
)

const cardRef = ref<HTMLElement | null>(null)
onMounted(() => {
  window.addEventListener('keydown', onKeydown)
  window.addEventListener('keydown', onSaveShortcut, { capture: true })
  void nextTick(() => cardRef.value?.focus())
})

onBeforeUnmount(() => {
  window.removeEventListener('keydown', onKeydown)
  window.removeEventListener('keydown', onSaveShortcut, { capture: true })
  workspace.elementEditorDirty = false
})
</script>

<template>
  <div class="modal-backdrop element-editor-backdrop" @click.self="requestClose">
    <div
      ref="cardRef"
      class="modal-card element-editor-card"
      role="dialog"
      aria-modal="true"
      aria-labelledby="element-editor-title"
      tabindex="-1"
    >
      <header class="modal-header editor-header">
        <div class="editor-title-wrap">
          <span
            v-if="element"
            class="editor-type-icon"
            :title="meta?.label"
          >
            <ArchiMateIcon :type="element.elementType" :size="18" />
          </span>
          <div class="editor-title-text">
            <h3 id="element-editor-title" class="modal-title">
              {{ element?.title ?? 'Element' }}
              <span v-if="element?.alias" class="editor-alias">{{ element.alias }}</span>
            </h3>
            <span class="editor-subtitle">
              {{ meta?.label }}
              <template v-if="element"> · {{ workspace.getPackagePathLabel(element.packageId) }}</template>
            </span>
          </div>
          <span v-if="!canEdit" class="readonly-tag">Schreibgeschützt</span>
        </div>
        <button class="icon-btn" type="button" title="Schliessen (Esc)" aria-label="Schliessen" @click="requestClose">
          <X :size="17" />
        </button>
      </header>

      <ElementDetailView
        v-if="element"
        ref="viewRef"
        v-model:tab="activeTab"
        layout="dialog"
        :element-id="elementId"
        @dirty-change="dirty = $event"
        @open-impact="emit('open-impact', $event)"
        @create-relationship="emit('create-relationship', $event)"
        @open-publication="emit('open-publication')"
      />

      <div v-if="confirmClose" class="editor-confirm-backdrop">
        <div class="editor-confirm" role="alertdialog" aria-labelledby="editor-confirm-title">
          <h4 id="editor-confirm-title">Ungespeicherte Änderungen</h4>
          <p>Du hast Änderungen, die noch nicht gespeichert sind. Was möchtest du tun?</p>
          <div class="editor-confirm-actions">
            <button type="button" class="btn btn-ghost btn-sm" :disabled="savingAll" @click="confirmClose = false">
              Abbrechen
            </button>
            <button type="button" class="btn btn-secondary btn-sm" :disabled="savingAll" @click="discardAndClose">
              Verwerfen
            </button>
            <button type="button" class="btn btn-primary btn-sm" :disabled="savingAll" @click="saveAndClose">
              {{ savingAll ? 'Speichert …' : 'Speichern & schliessen' }}
            </button>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.element-editor-card {
  position: relative;
  max-width: min(1120px, 94vw);
  height: 86vh;
  max-height: 86vh;
  outline: none;
}

.editor-header {
  gap: 12px;
  padding: 14px 18px;
}

.editor-title-wrap {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.editor-type-icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  flex-shrink: 0;
  border-radius: var(--radius-md);
  background: var(--bg-subtle);
  border: 1px solid var(--border);
}

.editor-title-text {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.editor-title-text .modal-title {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.editor-alias {
  padding: 1px 6px;
  border-radius: var(--radius-sm);
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  font-size: 11px;
  font-weight: 600;
  color: var(--text-secondary);
}

.editor-subtitle {
  font-size: 12px;
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.readonly-tag {
  flex-shrink: 0;
  padding: 2px 8px;
  border-radius: 999px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  font-size: 11px;
  font-weight: 600;
  color: var(--text-secondary);
}

.editor-confirm-backdrop {
  position: absolute;
  inset: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgba(15, 23, 42, 0.25);
  z-index: 5;
}

.editor-confirm {
  width: min(420px, 90%);
  padding: 18px 20px;
  border-radius: var(--radius-lg);
  background: var(--bg-surface);
  border: 1px solid var(--border);
  box-shadow: var(--shadow-lg);
}

.editor-confirm h4 {
  margin: 0 0 6px;
  font-size: 14.5px;
}

.editor-confirm p {
  margin: 0 0 14px;
  font-size: 13px;
  color: var(--text-secondary);
}

.editor-confirm-actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}
</style>
