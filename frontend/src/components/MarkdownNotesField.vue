<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import {
  Bold,
  Italic,
  Heading2,
  List,
  ListChecks,
  Code,
  Quote,
  Link as LinkIcon,
  Eye,
  Pencil,
  FileText,
} from 'lucide-vue-next'
import { renderMarkdown } from '@/utils/markdown'

const props = withDefaults(
  defineProps<{
    modelValue: string
    id?: string
    label?: string
    placeholder?: string
    rows?: number
    compact?: boolean
    readonly?: boolean
    /** Unique key for the currently edited entity (resets initial edit/preview mode when switching elements) */
    entityKey?: string | null
  }>(),
  {
    id: 'md-notes',
    label: 'Notizen (Markdown)',
    placeholder:
      'Markdown-Notizen erfassen … z. B. ## Architektur-Entscheidungen, - [ ] Aufgabe, `code`, [Link](https://...)',
    rows: 6,
    compact: false,
    readonly: false,
    entityKey: null,
  },
)

const emit = defineEmits<{
  'update:modelValue': [value: string]
}>()

const mode = ref<'edit' | 'preview'>(props.readonly ? 'preview' : 'edit')
const textareaRef = ref<HTMLTextAreaElement | null>(null)

// When switching to a different element, show Preview if notes exist (otherwise Edit)
watch(
  () => [props.entityKey, props.readonly] as const,
  () => {
    if (props.readonly) {
      mode.value = 'preview'
    } else if (!props.compact) {
      mode.value = props.modelValue.trim().length > 0 ? 'preview' : 'edit'
    }
  },
  { immediate: true },
)

const renderedHtml = computed(() => renderMarkdown(props.modelValue))
const hasContent = computed(() => props.modelValue.trim().length > 0)

function onInput(event: Event) {
  const target = event.target as HTMLTextAreaElement
  emit('update:modelValue', target.value)
}

function applyFormat(
  prefix: string,
  suffix: string,
  placeholderText: string,
  linePrefix = false,
) {
  if (mode.value !== 'edit') {
    mode.value = 'edit'
  }
  void nextTick(() => {
    const el = textareaRef.value
    const value = props.modelValue
    if (!el) {
      emit('update:modelValue', `${value}${prefix}${placeholderText}${suffix}`)
      return
    }

    const start = el.selectionStart ?? value.length
    const end = el.selectionEnd ?? value.length
    const selected = value.slice(start, end)

    let nextValue: string
    let nextSelStart: number
    let nextSelEnd: number

    if (linePrefix) {
      const lineStart = value.lastIndexOf('\n', start - 1) + 1
      const needsNewline = lineStart > 0 && value[lineStart - 1] !== '\n'
      const insert = `${needsNewline ? '\n' : ''}${prefix}`
      const body = selected || placeholderText
      nextValue = value.slice(0, start) + insert + body + suffix + value.slice(end)
      nextSelStart = start + insert.length
      nextSelEnd = nextSelStart + body.length
    } else {
      const body = selected || placeholderText
      nextValue = value.slice(0, start) + prefix + body + suffix + value.slice(end)
      nextSelStart = start + prefix.length
      nextSelEnd = nextSelStart + body.length
    }

    emit('update:modelValue', nextValue)
    void nextTick(() => {
      el.focus()
      el.setSelectionRange(nextSelStart, nextSelEnd)
    })
  })
}
</script>

<template>
  <div class="md-field">
    <div class="md-header">
      <label class="form-label md-title" :for="id">
        <FileText :size="12" />
        <span>{{ label }}</span>
      </label>

      <div v-if="!readonly" class="md-mode-tabs" role="tablist">
        <button
          type="button"
          class="md-tab"
          :class="{ active: mode === 'edit' }"
          @click="mode = 'edit'"
        >
          <Pencil :size="11" />
          Bearbeiten
        </button>
        <button
          type="button"
          class="md-tab"
          :class="{ active: mode === 'preview' }"
          @click="mode = 'preview'"
        >
          <Eye :size="11" />
          Vorschau
        </button>
      </div>
    </div>

    <div class="md-box" :class="{ compact }">
      <!-- Formatting toolbar in edit mode -->
      <div v-if="mode === 'edit'" class="md-toolbar">
        <button
          type="button"
          class="md-tool-btn"
          title="Fett (**Text**)"
          @click="applyFormat('**', '**', 'Fett')"
        >
          <Bold :size="12" />
        </button>
        <button
          type="button"
          class="md-tool-btn"
          title="Kursiv (*Text*)"
          @click="applyFormat('*', '*', 'Kursiv')"
        >
          <Italic :size="12" />
        </button>
        <button
          type="button"
          class="md-tool-btn"
          title="Überschrift (## Titel)"
          @click="applyFormat('## ', '', 'Überschrift', true)"
        >
          <Heading2 :size="12" />
        </button>
        <span class="md-tool-sep" />
        <button
          type="button"
          class="md-tool-btn"
          title="Aufzählung (- Punkt)"
          @click="applyFormat('- ', '', 'Listenpunkt', true)"
        >
          <List :size="12" />
        </button>
        <button
          type="button"
          class="md-tool-btn"
          title="Checkliste (- [ ] Aufgabe)"
          @click="applyFormat('- [ ] ', '', 'Aufgabe', true)"
        >
          <ListChecks :size="12" />
        </button>
        <button
          type="button"
          class="md-tool-btn"
          title="Zitat (> Text)"
          @click="applyFormat('> ', '', 'Zitat', true)"
        >
          <Quote :size="12" />
        </button>
        <span class="md-tool-sep" />
        <button
          type="button"
          class="md-tool-btn"
          title="Code (`code`)"
          @click="applyFormat('`', '`', 'code')"
        >
          <Code :size="12" />
        </button>
        <button
          type="button"
          class="md-tool-btn"
          title="Link ([Text](https://...))"
          @click="applyFormat('[', '](https://example.com)', 'Linktext')"
        >
          <LinkIcon :size="12" />
        </button>
      </div>

      <textarea
        v-if="mode === 'edit'"
        :id="id"
        ref="textareaRef"
        :value="modelValue"
        :rows="compact ? 4 : rows"
        class="md-textarea"
        :placeholder="placeholder"
        @input="onInput"
      />

      <div
        v-else
        class="md-preview"
        :class="{ empty: !hasContent }"
        @dblclick="mode = 'edit'"
        title="Doppelklick zum Bearbeiten"
      >
        <!-- Safe HTML produced exclusively by escape-first renderMarkdown() -->
        <!-- eslint-disable-next-line vue/no-v-html -->
        <div v-if="hasContent" class="md-rendered" v-html="renderedHtml" />
        <div v-else class="md-empty-hint">
          Keine Notizen vorhanden. Klicke auf „Bearbeiten“, um Markdown-Notizen hinzuzufügen.
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.md-field {
  display: flex;
  flex-direction: column;
  gap: 5px;
}

.md-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.md-title {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  justify-content: flex-start;
}

.md-mode-tabs {
  display: inline-flex;
  padding: 2px;
  border-radius: 5px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  gap: 2px;
}

.md-tab {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  border: none;
  background: transparent;
  padding: 2px 7px;
  border-radius: 3px;
  font-size: 11px;
  font-weight: 600;
  color: var(--text-secondary);
  cursor: pointer;
}

.md-tab.active {
  background: var(--bg-surface);
  color: var(--accent);
  box-shadow: var(--shadow-xs);
}

.md-box {
  border: 1px solid var(--border-strong);
  border-radius: var(--radius-sm);
  background: var(--bg-surface);
  overflow: hidden;
  transition: border-color 0.14s ease, box-shadow 0.14s ease;
}

.md-box:focus-within {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--accent-ring);
}

.md-toolbar {
  display: flex;
  align-items: center;
  gap: 2px;
  padding: 4px 6px;
  background: var(--bg-subtle);
  border-bottom: 1px solid var(--border);
  flex-wrap: wrap;
}

.md-tool-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 22px;
  border: none;
  border-radius: 4px;
  background: transparent;
  color: var(--text-secondary);
  cursor: pointer;
}

.md-tool-btn:hover {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.md-tool-sep {
  width: 1px;
  height: 14px;
  background: var(--border);
  margin: 0 3px;
}

.md-textarea {
  width: 100%;
  border: none;
  outline: none;
  resize: vertical;
  padding: 8px 10px;
  font-family: var(--font-mono);
  font-size: 12px;
  line-height: 1.5;
  color: var(--text-primary);
  background: var(--bg-surface);
  display: block;
  min-height: 110px;
}

.md-box.compact .md-textarea {
  min-height: 82px;
}

.md-preview {
  padding: 9px 11px;
  min-height: 110px;
  max-height: 300px;
  overflow-y: auto;
  font-size: 12.5px;
  line-height: 1.5;
  color: var(--text-primary);
  background: var(--bg-surface);
}

.md-box.compact .md-preview {
  min-height: 82px;
  max-height: 200px;
}

.md-empty-hint {
  font-size: 12px;
  color: var(--text-muted);
  font-style: italic;
}

.md-rendered :deep(> *:first-child) {
  margin-top: 0;
}

.md-rendered :deep(> *:last-child) {
  margin-bottom: 0;
}

.md-rendered :deep(h1),
.md-rendered :deep(h2),
.md-rendered :deep(h3),
.md-rendered :deep(h4),
.md-rendered :deep(h5),
.md-rendered :deep(h6) {
  margin: 10px 0 5px;
  font-weight: 700;
  line-height: 1.3;
  color: var(--text-primary);
}

.md-rendered :deep(h1) {
  font-size: 15px;
  border-bottom: 1px solid var(--border);
  padding-bottom: 3px;
}

.md-rendered :deep(h2) {
  font-size: 14px;
}

.md-rendered :deep(h3) {
  font-size: 13px;
}

.md-rendered :deep(p) {
  margin: 0 0 8px;
}

.md-rendered :deep(ul),
.md-rendered :deep(ol) {
  margin: 0 0 8px;
  padding-left: 18px;
}

.md-rendered :deep(ul.md-task-list) {
  list-style: none;
  padding-left: 2px;
}

.md-rendered :deep(li.md-task-item) {
  display: flex;
  align-items: flex-start;
  gap: 6px;
}

.md-rendered :deep(li.md-task-item input[type='checkbox']) {
  margin-top: 3px;
}

.md-rendered :deep(li) {
  margin-bottom: 3px;
}

.md-rendered :deep(blockquote) {
  margin: 0 0 8px;
  padding: 4px 10px;
  border-left: 3px solid var(--accent);
  background: var(--bg-subtle);
  color: var(--text-secondary);
  border-radius: 0 4px 4px 0;
}

.md-rendered :deep(code) {
  font-family: var(--font-mono);
  font-size: 11.5px;
  padding: 1px 4px;
  border-radius: 3px;
  background: var(--bg-hover);
  color: #0f172a;
}

.md-rendered :deep(pre) {
  margin: 0 0 8px;
  padding: 8px 10px;
  border-radius: 5px;
  background: #0f172a;
  color: #e2e8f0;
  overflow-x: auto;
}

.md-rendered :deep(pre code) {
  background: transparent;
  color: inherit;
  padding: 0;
}

.md-rendered :deep(hr) {
  border: none;
  border-top: 1px solid var(--border);
  margin: 10px 0;
}

.md-rendered :deep(a) {
  color: var(--accent);
  text-decoration: underline;
}

.md-rendered :deep(table) {
  width: 100%;
  border-collapse: collapse;
  margin: 0 0 8px;
  font-size: 11.5px;
}

.md-rendered :deep(th),
.md-rendered :deep(td) {
  border: 1px solid var(--border);
  padding: 4px 6px;
  text-align: left;
}

.md-rendered :deep(th) {
  background: var(--bg-subtle);
  font-weight: 600;
}
</style>
