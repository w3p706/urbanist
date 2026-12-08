<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { Check, ExternalLink, Link2, Pencil, Plus, Trash2, X } from 'lucide-vue-next'
import { formatExternalUrlLabel, isSafeExternalUrl, normalizeExternalUrl } from '@/utils/externalUrl'

const props = withDefaults(
  defineProps<{
    url?: string | null
    canEdit: boolean
    saving?: boolean
    entityKey?: string | null
  }>(),
  { url: null, saving: false, entityKey: null },
)

const emit = defineEmits<{
  save: [nextUrl: string | null]
}>()

const editing = ref(false)
const draft = ref('')
const errorMsg = ref('')
const inputRef = ref<HTMLInputElement | null>(null)

const safeUrl = computed(() => (isSafeExternalUrl(props.url) ? props.url!.trim() : null))
const displayLabel = computed(() => (safeUrl.value ? formatExternalUrlLabel(safeUrl.value) : ''))

// Close inline editor cleanly when switching to another element
watch(
  () => props.entityKey,
  () => {
    editing.value = false
    draft.value = ''
    errorMsg.value = ''
  },
)

function startEdit() {
  if (!props.canEdit || props.saving) return
  draft.value = props.url ?? ''
  errorMsg.value = ''
  editing.value = true
  void nextTick(() => {
    inputRef.value?.focus()
    inputRef.value?.select()
  })
}

function cancelEdit() {
  editing.value = false
  draft.value = ''
  errorMsg.value = ''
}

function commitEdit() {
  if (props.saving) return
  const result = normalizeExternalUrl(draft.value)
  if (!result.ok) {
    errorMsg.value = result.error
    return
  }
  editing.value = false
  errorMsg.value = ''
  if (result.value === (props.url ?? null)) {
    return
  }
  emit('save', result.value)
}

function removeLink() {
  if (props.saving) return
  editing.value = false
  errorMsg.value = ''
  if (props.url) {
    emit('save', null)
  }
}
</script>

<template>
  <div v-if="editing || safeUrl || canEdit" class="element-link-row">
    <!-- State 3: Inline editing -->
    <template v-if="editing">
      <div class="element-link-edit">
        <input
          ref="inputRef"
          v-model="draft"
          type="url"
          class="form-input element-link-input"
          placeholder="https:// …"
          aria-label="Externer Link"
          :disabled="saving"
          @keydown.enter.prevent="commitEdit"
          @keydown.esc.prevent="cancelEdit"
        />
        <button
          class="icon-btn"
          type="button"
          title="Übernehmen"
          aria-label="Link übernehmen"
          :disabled="saving"
          @click="commitEdit"
        >
          <Check :size="14" class="link-confirm-icon" />
        </button>
        <button
          class="icon-btn"
          type="button"
          title="Abbrechen"
          aria-label="Bearbeitung abbrechen"
          :disabled="saving"
          @click="cancelEdit"
        >
          <X :size="14" />
        </button>
        <button
          v-if="safeUrl"
          class="icon-btn danger"
          type="button"
          title="Link entfernen"
          aria-label="Link entfernen"
          :disabled="saving"
          @click="removeLink"
        >
          <Trash2 :size="14" />
        </button>
      </div>
      <p v-if="errorMsg" class="element-link-error" role="alert">{{ errorMsg }}</p>
    </template>

    <!-- State 1: Link set (view mode) -->
    <div v-else-if="safeUrl" class="element-link-view">
      <a
        class="element-link-anchor"
        :href="safeUrl"
        target="_blank"
        rel="noopener noreferrer"
        :title="safeUrl"
      >
        <Link2 :size="13" class="element-link-icon" />
        <span class="element-link-label">{{ displayLabel }}</span>
        <ExternalLink :size="12" class="element-link-ext" />
      </a>
      <button
        v-if="canEdit"
        class="icon-btn"
        type="button"
        title="Link bearbeiten"
        aria-label="Link bearbeiten"
        :disabled="saving"
        @click="startEdit"
      >
        <Pencil :size="13" />
      </button>
    </div>

    <!-- State 2: No link set (editable) -->
    <div v-else-if="canEdit" class="element-link-empty">
      <button
        class="element-link-add-btn"
        type="button"
        :disabled="saving"
        @click="startEdit"
      >
        <Plus :size="13" />
        <span>Link hinzufügen</span>
      </button>
    </div>
  </div>
</template>

<style scoped>
.element-link-row {
  margin-bottom: 10px;
}

.element-link-view {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  min-width: 0;
  padding: 4px 6px 4px 8px;
  border-radius: 6px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
}

.element-link-anchor {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
  flex: 1;
  color: var(--accent-hover);
  font-size: 12px;
  font-weight: 500;
  text-decoration: none;
}

.element-link-anchor:hover .element-link-label {
  text-decoration: underline;
}

.element-link-icon,
.element-link-ext {
  flex-shrink: 0;
  color: var(--text-muted);
}

.element-link-anchor:hover .element-link-ext {
  color: var(--accent-hover);
}

.element-link-label {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.element-link-empty {
  display: flex;
  align-items: center;
}

.element-link-add-btn {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 3px 8px;
  border: 1px dashed var(--border-strong);
  border-radius: 6px;
  background: transparent;
  color: var(--text-secondary);
  font-size: 11.5px;
  font-weight: 500;
  cursor: pointer;
  transition: border-color 0.12s ease, color 0.12s ease, background 0.12s ease;
}

.element-link-add-btn:hover:not(:disabled) {
  border-color: var(--accent);
  color: var(--accent-hover);
  background: var(--accent-soft);
}

.element-link-add-btn:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.element-link-edit {
  display: flex;
  align-items: center;
  gap: 4px;
  min-width: 0;
}

.element-link-input {
  flex: 1;
  min-width: 0;
  padding: 5px 8px;
  font-size: 12px;
}

.link-confirm-icon {
  color: var(--success);
}

.element-link-error {
  margin: 4px 0 0;
  font-size: 11.5px;
  color: var(--danger, #b91c1c);
  line-height: 1.3;
}
</style>
