<script setup lang="ts">
import { nextTick, ref, watch } from 'vue'
import { Plus } from 'lucide-vue-next'
import { api } from '@/services/api'
import ViewpointList from '@/components/viewpoints/ViewpointList.vue'
import { VIEWPOINT_CONTENTS, VIEWPOINT_PURPOSES } from '@/components/viewpoints/viewpointLabels'
import { ARCHIMATE_ELEMENT_DEFS } from '@/data/archimate32'
import {
  ALL_RELATIONSHIP_TYPES, RELATIONSHIP_TYPE_META, type SaveViewpoint, type ViewpointDto,
} from '@/types/models'

const props = defineProps<{ tenantId: string }>()
const definitions = ref<ViewpointDto[]>([])
const draft = ref<SaveViewpoint | null>(null)
const editingId = ref<string>()
const pendingDeletion = ref<ViewpointDto | null>(null)
const error = ref('')
const busy = ref(false)
const formRef = ref<HTMLElement>()
const confirmRef = ref<HTMLElement>()

/** The form and the deletion prompt sit above the list: bring them into view when they open. */
function reveal(target: typeof formRef) {
  void nextTick(() => target.value?.scrollIntoView({ block: 'nearest', behavior: 'smooth' }))
}
const purposes = VIEWPOINT_PURPOSES
const contents = VIEWPOINT_CONTENTS
const relationshipTypes = ALL_RELATIONSHIP_TYPES.filter((type) => RELATIONSHIP_TYPE_META[type].isArchiMate)

async function load(tenantId: string) {
  const result = await api.listTenantViewpoints(tenantId)
  if (tenantId === props.tenantId) definitions.value = result
}

watch(() => props.tenantId, (tenantId) => {
  draft.value = null
  pendingDeletion.value = null
  definitions.value = []
  error.value = ''
  void load(tenantId).catch(showError)
}, { immediate: true })

function showError(cause: unknown) {
  error.value = cause instanceof Error ? cause.message : 'Die Viewpoints konnten nicht geladen oder gespeichert werden.'
}

function edit(source?: ViewpointDto) {
  error.value = ''
  pendingDeletion.value = null
  editingId.value = source && !source.isBuiltIn ? source.id : undefined
  draft.value = {
    name: source?.isBuiltIn ? `${source.name} (Kopie)` : source?.name ?? '',
    stakeholders: source?.stakeholders ?? '',
    concerns: source?.concerns ?? '',
    description: source?.description ?? '',
    purposes: [...(source?.purposes ?? [])],
    contents: [...(source?.contents ?? [])],
    elementTypes: [...(source?.elementTypes ?? [])],
    relationshipTypes: [...(source?.relationshipTypes ?? relationshipTypes)],
  }
  reveal(formRef)
}

async function save() {
  if (!draft.value || busy.value) return
  busy.value = true
  error.value = ''
  const tenantId = props.tenantId
  try {
    await api.saveViewpoint(tenantId, draft.value, editingId.value)
    if (tenantId === props.tenantId) draft.value = null
    await load(tenantId)
  } catch (cause) {
    showError(cause)
  } finally {
    busy.value = false
  }
}

async function prepareDeletion(definition: ViewpointDto) {
  busy.value = true
  error.value = ''
  const tenantId = props.tenantId
  try {
    await load(tenantId)
    if (tenantId === props.tenantId) {
      draft.value = null
      pendingDeletion.value = definitions.value.find((item) => item.id === definition.id) ?? null
      reveal(confirmRef)
    }
  } catch (cause) {
    showError(cause)
  } finally {
    busy.value = false
  }
}

async function remove() {
  if (!pendingDeletion.value || busy.value) return
  busy.value = true
  error.value = ''
  const tenantId = props.tenantId
  try {
    await api.deleteViewpoint(tenantId, pendingDeletion.value.id)
    if (tenantId === props.tenantId) pendingDeletion.value = null
    await load(tenantId)
  } catch (cause) {
    showError(cause)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <section class="viewpoint-settings">
    <p v-if="error" role="alert" class="alert-error">{{ error }}</p>

    <form v-if="draft" ref="formRef" class="vp-form" @submit.prevent="save">
      <h3 class="vp-form-title">{{ editingId ? 'Viewpoint bearbeiten' : 'Neuer Viewpoint' }}</h3>
      <fieldset class="vp-fields" :disabled="busy">
        <label class="vp-field"><span class="form-label">Name *</span>
          <input v-model="draft.name" class="form-input" maxlength="200" required /></label>
        <label class="vp-field"><span class="form-label">Zielgruppe</span>
          <input v-model="draft.stakeholders" class="form-input" maxlength="1000" /></label>
        <label class="vp-field"><span class="form-label">Anliegen</span>
          <textarea v-model="draft.concerns" class="form-textarea" maxlength="2000" /></label>
        <label class="vp-field"><span class="form-label">Beschreibung</span>
          <textarea v-model="draft.description" class="form-textarea" maxlength="4000" /></label>
        <div class="vp-field-row">
          <fieldset class="vp-choice">
            <legend class="form-label">Zweck</legend>
            <div class="type-options">
              <label v-for="(label, key) in purposes" :key="key">
                <input v-model="draft.purposes" type="checkbox" :value="key" /> {{ label }}
              </label>
            </div>
          </fieldset>
          <fieldset class="vp-choice">
            <legend class="form-label">Inhalt</legend>
            <div class="type-options">
              <label v-for="(label, key) in contents" :key="key">
                <input v-model="draft.contents" type="checkbox" :value="key" /> {{ label }}
              </label>
            </div>
          </fieldset>
        </div>
        <fieldset class="vp-choice">
          <legend class="form-label">Elementtypen</legend>
          <div class="type-options">
            <label v-for="item in ARCHIMATE_ELEMENT_DEFS" :key="item.type">
              <input v-model="draft.elementTypes" type="checkbox" :value="item.type" /> {{ item.shortLabel }}
            </label>
          </div>
        </fieldset>
        <fieldset class="vp-choice">
          <legend class="form-label">Beziehungstypen</legend>
          <div class="type-options">
            <label v-for="type in relationshipTypes" :key="type">
              <input v-model="draft.relationshipTypes" type="checkbox" :value="type" />
              {{ RELATIONSHIP_TYPE_META[type].label }}
            </label>
          </div>
        </fieldset>
        <div class="vp-form-actions">
          <button type="submit" class="btn btn-primary btn-sm">Speichern</button>
          <button type="button" class="btn btn-secondary btn-sm" @click="draft = null">Abbrechen</button>
        </div>
      </fieldset>
    </form>

    <div v-if="pendingDeletion" ref="confirmRef" role="alert" class="vp-confirm">
      <p>
        «{{ pendingDeletion.name }}» ist {{ pendingDeletion.viewCount }} Views in
        {{ pendingDeletion.workspaceCount }} Workspaces zugeordnet. Beim Löschen werden diese Zuordnungen aufgehoben.
      </p>
      <div class="vp-form-actions">
        <button type="button" class="btn btn-danger btn-sm" :disabled="busy" @click="remove">Viewpoint löschen</button>
        <button type="button" class="btn btn-secondary btn-sm" :disabled="busy" @click="pendingDeletion = null">Abbrechen</button>
      </div>
    </div>

    <ViewpointList :viewpoints="definitions" manage :busy="busy" @edit="edit" @remove="prepareDeletion">
      <template #toolbar>
        <button type="button" class="btn btn-primary btn-sm" :disabled="busy" @click="edit()">
          <Plus :size="14" /> Eigener Viewpoint
        </button>
      </template>
    </ViewpointList>
  </section>
</template>

<style scoped>
.viewpoint-settings { display: flex; flex-direction: column; gap: 14px; }

.vp-form,
.vp-confirm {
  padding: 14px;
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-subtle);
}
.vp-form-title { margin: 0 0 10px; font-size: 14px; font-weight: 700; }
.vp-confirm { background: var(--warning-soft); border-color: transparent; }
.vp-confirm p { margin: 0 0 10px; font-size: 13px; color: #92400e; }

.vp-fields { display: flex; flex-direction: column; gap: 12px; min-width: 0; margin: 0; padding: 0; border: none; }
.vp-field { display: flex; flex-direction: column; gap: 5px; }
.vp-field-row { display: grid; grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); gap: 12px; }
.vp-choice { min-width: 0; margin: 0; padding: 0; border: none; }
.vp-choice legend { padding: 0; margin-bottom: 6px; }
.type-options { display: grid; grid-template-columns: repeat(auto-fill, minmax(170px, 1fr)); gap: 4px 12px; font-size: 12.5px; }
.type-options label { display: flex; align-items: center; gap: 6px; }
.vp-form-actions { display: flex; gap: 6px; }
</style>
