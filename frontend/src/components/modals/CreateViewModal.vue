<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { X, LayoutGrid } from 'lucide-vue-next'
import ViewpointSelect from '@/components/viewpoints/ViewpointSelect.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import {
  ARCHIMATE_VIEW_TYPES,
  BPMN_VIEW_TYPES,
  UML_BEHAVIOR_VIEW_TYPES,
  UML_STRUCTURE_VIEW_TYPES,
  VIEW_TYPE_LABELS,
  type ViewType,
} from '@/types/models'

const props = defineProps<{
  packageId?: string | null
}>()

const emit = defineEmits<{ close: []; browseViewpoints: [] }>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const selectedPackageId = ref(props.packageId || workspace.packages[0]?.id || '')
const name = ref('')
const description = ref('')
const viewpointId = ref('')

function inferViewType(pkgId: string): ViewType {
  const root = workspace.getModelRootForPackage(pkgId)
  if (root?.notation === 'UML') return 'UmlClass'
  if (root?.notation === 'BPMN') return 'BpmnProcess'
  return 'ArchiMateLayered'
}

const viewType = ref<ViewType>(inferViewType(selectedPackageId.value))
const userPickedViewType = ref(false)
const submitting = ref(false)
const errorMsg = ref('')

watch(viewpointId, (id) => {
  const suggested = workspace.viewpoints.find((item) => item.id === id)?.suggestedViewType
  if (suggested && !userPickedViewType.value) viewType.value = suggested
})
watch(viewType, (type) => {
  if (!type.startsWith('ArchiMate')) viewpointId.value = ''
})

watch(selectedPackageId, (pkgId) => {
  if (!userPickedViewType.value && pkgId) {
    viewType.value = inferViewType(pkgId)
  }
})

function selectViewType(vt: ViewType) {
  viewType.value = vt
  userPickedViewType.value = true
}

const packageOptions = computed(() =>
  workspace.packages.map((p) => ({
    id: p.id,
    label: workspace.getPackagePathLabel(p.id),
  })),
)

const viewTypeGroups: Array<{
  title: string
  badgeLabel: string
  badgeClass: string
  types: ViewType[]
}> = [
  {
    title: 'ArchiMate-Diagrammtypen',
    badgeLabel: 'ArchiMate',
    badgeClass: 'badge-archi',
    types: ARCHIMATE_VIEW_TYPES,
  },
  {
    title: 'UML-Strukturdiagramme (7)',
    badgeLabel: 'UML Struktur',
    badgeClass: 'badge-uml',
    types: UML_STRUCTURE_VIEW_TYPES,
  },
  {
    title: 'UML-Verhaltensdiagramme (7)',
    badgeLabel: 'UML Verhalten',
    badgeClass: 'badge-uml',
    types: UML_BEHAVIOR_VIEW_TYPES,
  },
  {
    title: 'BPMN-Prozess- & Kollaborationsdiagramme (2)',
    badgeLabel: 'BPMN',
    badgeClass: 'badge-bpmn',
    types: BPMN_VIEW_TYPES,
  },
]

async function submit() {
  if (!selectedPackageId.value) {
    errorMsg.value = 'Bitte zuerst ein Package anlegen und auswählen.'
    return
  }
  if (!name.value.trim()) {
    errorMsg.value = 'Bitte einen Namen für die View angeben.'
    return
  }
  submitting.value = true
  errorMsg.value = ''
  try {
    await workspace.createView({
      packageId: selectedPackageId.value,
      name: name.value.trim(),
      viewType: viewType.value,
      viewpointId: viewType.value.startsWith('ArchiMate') ? viewpointId.value || null : null,
      description: description.value.trim() || undefined,
    })
    toast.success(`View „${name.value.trim()}“ angelegt und geöffnet.`)
    emit('close')
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : 'View konnte nicht angelegt werden.'
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('close')">
    <div class="modal-card modal-lg">
      <div class="modal-header">
        <h3 class="modal-title">
          <LayoutGrid :size="18" />
          View anlegen
        </h3>
        <button class="icon-btn" type="button" @click="emit('close')">
          <X :size="17" />
        </button>
      </div>

      <form @submit.prevent="submit">
        <div class="modal-body">
          <div v-if="errorMsg" class="alert-error">{{ errorMsg }}</div>

          <div class="two-col">
            <div class="form-group">
              <label class="form-label" for="view-pkg">Ziel-Package *</label>
              <select id="view-pkg" v-model="selectedPackageId" class="form-select" required>
                <option value="" disabled>Package wählen …</option>
                <option v-for="opt in packageOptions" :key="opt.id" :value="opt.id">
                  {{ opt.label }}
                </option>
              </select>
            </div>

            <div class="form-group">
              <label class="form-label" for="view-name">View-Name *</label>
              <input
                id="view-name"
                v-model="name"
                type="text"
                class="form-input"
                placeholder="z. B. Domänenmodell oder Bestellprozess"
                autofocus
                required
              />
            </div>
          </div>

          <div class="form-group">
            <label class="form-label">Diagrammtyp</label>
            <div class="viewtype-scroll">
              <div v-for="group in viewTypeGroups" :key="group.title" class="vt-group">
                <div class="vt-group-title">{{ group.title }}</div>
                <div class="viewtype-grid">
                  <button
                    v-for="vt in group.types"
                    :key="vt"
                    type="button"
                    class="viewtype-option"
                    :class="{ active: viewType === vt }"
                    @click="selectViewType(vt)"
                  >
                    <span class="badge" :class="group.badgeClass">
                      {{ group.badgeLabel }}
                    </span>
                    <span class="vt-label">{{ VIEW_TYPE_LABELS[vt] }}</span>
                  </button>
                </div>
              </div>
            </div>
          </div>

          <ViewpointSelect v-if="viewType.startsWith('ArchiMate')" id="create-viewpoint"
            v-model="viewpointId" :viewpoints="workspace.viewpoints" @browse="emit('browseViewpoints')" />

          <div class="form-group">
            <label class="form-label" for="view-desc">Beschreibung</label>
            <textarea
              id="view-desc"
              v-model="description"
              class="form-textarea"
              placeholder="Zweck und Abgrenzung dieser Architektur-Sicht …"
            />
          </div>
        </div>

        <div class="modal-footer">
          <button class="btn btn-secondary" type="button" @click="emit('close')">Abbrechen</button>
          <button class="btn btn-primary" type="submit" :disabled="submitting">
            {{ submitting ? 'Wird angelegt …' : 'View anlegen' }}
          </button>
        </div>
      </form>
    </div>
  </div>
</template>

<style scoped>
.two-col {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
}

.viewtype-scroll {
  max-height: 295px;
  overflow-y: auto;
  padding: 8px;
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-subtle);
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.vt-group-title {
  font-size: 11px;
  font-weight: 700;
  text-transform: uppercase;
  letter-spacing: 0.03em;
  color: var(--text-muted);
  margin-bottom: 6px;
}

.viewtype-grid {
  display: grid;
  grid-template-columns: repeat(2, 1fr);
  gap: 6px;
}

.viewtype-option {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 4px;
  padding: 7px 10px;
  border-radius: var(--radius-sm);
  border: 1.5px solid var(--border);
  background: var(--bg-surface);
  cursor: pointer;
  text-align: left;
  transition: border-color 0.14s ease, background 0.14s ease;
}

.viewtype-option:hover {
  border-color: var(--border-strong);
  background: var(--bg-hover);
}

.viewtype-option.active {
  border-color: var(--accent);
  background: var(--accent-soft);
}

.vt-label {
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-primary);
}
</style>
