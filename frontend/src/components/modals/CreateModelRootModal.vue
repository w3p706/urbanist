<script setup lang="ts">
import { ref } from 'vue'
import { X, Layers } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { MODEL_NOTATION_LABELS, type ModelNotation } from '@/types/models'

const emit = defineEmits<{ close: [] }>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const name = ref('')
const notation = ref<ModelNotation>('ArchiMate')
const submitting = ref(false)
const errorMsg = ref('')

const notations: ModelNotation[] = ['ArchiMate', 'UML', 'BPMN', 'Mixed']

async function submit() {
  if (!name.value.trim()) {
    errorMsg.value = 'Bitte einen Modellnamen angeben.'
    return
  }
  submitting.value = true
  errorMsg.value = ''
  try {
    await workspace.createModelRoot(name.value.trim(), notation.value)
    toast.success(`Modell „${name.value.trim()}“ angelegt.`)
    emit('close')
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : 'Modell konnte nicht angelegt werden.'
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('close')">
    <div class="modal-card">
      <div class="modal-header">
        <h3 class="modal-title">
          <Layers :size="18" />
          Neues Modell anlegen
        </h3>
        <button class="icon-btn" type="button" @click="emit('close')">
          <X :size="17" />
        </button>
      </div>

      <form @submit.prevent="submit">
        <div class="modal-body">
          <div v-if="errorMsg" class="alert-error">{{ errorMsg }}</div>

          <div class="form-group">
            <label class="form-label" for="mr-name">Modellname *</label>
            <input
              id="mr-name"
              v-model="name"
              type="text"
              class="form-input"
              placeholder="z. B. Applikationslandschaft oder Software-Komponenten"
              autofocus
              required
            />
          </div>

          <div class="form-group">
            <label class="form-label">Notation</label>
            <div class="notation-grid">
              <button
                v-for="item in notations"
                :key="item"
                type="button"
                class="notation-option"
                :class="{ active: notation === item }"
                @click="notation = item"
              >
                <span
                  class="badge"
                  :class="
                    item === 'ArchiMate'
                      ? 'badge-archi'
                      : item === 'UML'
                        ? 'badge-uml'
                        : item === 'BPMN'
                          ? 'badge-bpmn'
                          : 'badge-mixed'
                  "
                >
                  {{ item }}
                </span>
                <span class="notation-desc">{{ MODEL_NOTATION_LABELS[item] }}</span>
              </button>
            </div>
          </div>
        </div>

        <div class="modal-footer">
          <button class="btn btn-secondary" type="button" @click="emit('close')">Abbrechen</button>
          <button class="btn btn-primary" type="submit" :disabled="submitting">
            {{ submitting ? 'Wird angelegt …' : 'Modell anlegen' }}
          </button>
        </div>
      </form>
    </div>
  </div>
</template>

<style scoped>
.notation-grid {
  display: grid;
  grid-template-columns: repeat(2, 1fr);
  gap: 8px;
}

.notation-option {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 6px;
  padding: 10px 11px;
  border-radius: var(--radius-md);
  border: 1.5px solid var(--border);
  background: var(--bg-surface);
  cursor: pointer;
  text-align: left;
  transition: border-color 0.14s ease, background 0.14s ease;
}

.notation-option:hover {
  border-color: var(--border-strong);
  background: var(--bg-subtle);
}

.notation-option.active {
  border-color: var(--accent);
  background: var(--accent-soft);
}

.notation-desc {
  font-size: 11.5px;
  color: var(--text-secondary);
}
</style>
