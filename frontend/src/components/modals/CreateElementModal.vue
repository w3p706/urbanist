<script setup lang="ts">
import { isJunctionType } from '@/data/archimate32'
import { computed, ref, watch } from 'vue'
import { X, PlusSquare, Plus, Trash2, Search } from 'lucide-vue-next'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import MarkdownNotesField from '@/components/MarkdownNotesField.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { normalizeExternalUrl } from '@/utils/externalUrl'
import {
  ARCHIMATE_ELEMENT_DEFS,
  ARCHIMATE_LAYER_META,
  ARCHIMATE_LAYER_ORDER,
  type ArchiMateLayer,
} from '@/data/archimate32'
import {
  ALL_BPMN_LOOP_CHARACTERISTICS,
  BPMN_CATEGORY_META,
  BPMN_CATEGORY_ORDER,
  BPMN_ELEMENT_DEFS,
  BPMN_EVENT_DEFINITION_LABELS,
  BPMN_LOOP_CHARACTERISTIC_LABELS,
  ELEMENT_TYPE_META,
  getElementDisplayName,
  UML_CATEGORY_META,
  UML_CATEGORY_ORDER,
  UML_ELEMENT_DEFS,
  getAllowedBpmnEventDefinitions,
  getElementPalette,
  isBpmnActivityType,
  isBpmnDataType,
  isBpmnElement,
  isBpmnEventType,
  isBpmnSubProcessType,
  isUmlElement,
  type BpmnCategory,
  type BpmnEventDefinition,
  type BpmnLoopCharacteristic,
  type ElementTagDto,
  type ElementType,
  type UmlCategory,
} from '@/types/models'

const props = defineProps<{
  applyViewpoint?: boolean
  /** If true, creates the element AND immediately places it in the active view via nodes/create-element */
  placeInActiveView?: boolean
  defaultPackageId?: string | null
  placementCoords?: { x: number; y: number } | null
}>()

const emit = defineEmits<{ close: [] }>()

const workspace = useWorkspaceStore()
const activeViewpoint = computed(() => props.applyViewpoint === false ? null : workspace.activeViewpoint)
function allowsElementType(type: ElementType) {
  return activeViewpoint.value?.elementTypes.includes(type) ?? true
}
const toast = useToastStore()

type NotationTab = 'all' | 'ArchiMate' | 'UML' | 'BPMN'
type SubFilter = 'all' | ArchiMateLayer | UmlCategory | BpmnCategory

const initialPackageId = computed(() => {
  if (props.defaultPackageId) return props.defaultPackageId
  if (workspace.activeView?.packageId) return workspace.activeView.packageId
  return workspace.packages[0]?.id ?? ''
})

function inferDefaults(): { notation: NotationTab; subFilter: SubFilter; type: ElementType } {
  const vt = props.placeInActiveView ? workspace.activeView?.viewType : undefined

  switch (vt) {
    // UML 2.5.1 Views (all 14)
    case 'UmlClass':
      return { notation: 'UML', subFilter: 'class', type: 'UML_Class' }
    case 'UmlObject':
      return { notation: 'UML', subFilter: 'class', type: 'UML_Object' }
    case 'UmlComponent':
      return { notation: 'UML', subFilter: 'component', type: 'UML_Component' }
    case 'UmlCompositeStructure':
      return { notation: 'UML', subFilter: 'component', type: 'UML_Part' }
    case 'UmlDeployment':
      return { notation: 'UML', subFilter: 'deployment', type: 'UML_Node' }
    case 'UmlPackage':
      return { notation: 'UML', subFilter: 'package', type: 'UML_Package' }
    case 'UmlProfile':
      return { notation: 'UML', subFilter: 'package', type: 'UML_Stereotype' }
    case 'UmlUseCase':
      return { notation: 'UML', subFilter: 'usecase', type: 'UML_UseCase' }
    case 'UmlActivity':
      return { notation: 'UML', subFilter: 'activity', type: 'UML_Action' }
    case 'UmlStateMachine':
      return { notation: 'UML', subFilter: 'statemachine', type: 'UML_State' }
    case 'UmlSequence':
    case 'UmlCommunication':
      return { notation: 'UML', subFilter: 'interaction', type: 'UML_Lifeline' }
    case 'UmlInteractionOverview':
      return { notation: 'UML', subFilter: 'interaction', type: 'UML_InteractionUse' }
    case 'UmlTiming':
      return { notation: 'UML', subFilter: 'interaction', type: 'UML_StateInvariant' }
    // ArchiMate 3.2 Views (all 7)
    case 'ArchiMateBusiness':
      return { notation: 'ArchiMate', subFilter: 'business', type: 'ArchiMate_BusinessProcess' }
    case 'ArchiMateTechnology':
      return { notation: 'ArchiMate', subFilter: 'technology', type: 'ArchiMate_Node' }
    case 'ArchiMateStrategy':
      return { notation: 'ArchiMate', subFilter: 'strategy', type: 'ArchiMate_Capability' }
    case 'ArchiMateMotivation':
      return { notation: 'ArchiMate', subFilter: 'motivation', type: 'ArchiMate_Goal' }
    case 'ArchiMateImplementationMigration':
      return { notation: 'ArchiMate', subFilter: 'implementation', type: 'ArchiMate_WorkPackage' }
    case 'ArchiMateApplication':
      return { notation: 'ArchiMate', subFilter: 'application', type: 'ArchiMate_ApplicationComponent' }
    case 'ArchiMateLayered':
      return { notation: 'ArchiMate', subFilter: 'all', type: 'ArchiMate_ApplicationComponent' }
    // BPMN 2.0.2 Views (2)
    case 'BpmnProcess':
      return { notation: 'BPMN', subFilter: 'activities', type: 'BPMN_UserTask' }
    case 'BpmnCollaboration':
      return { notation: 'BPMN', subFilter: 'swimlanes', type: 'BPMN_Pool' }
  }

  const root = initialPackageId.value
    ? workspace.getModelRootForPackage(initialPackageId.value)
    : undefined
  if (root?.notation === 'UML') {
    return { notation: 'UML', subFilter: 'class', type: 'UML_Class' }
  }
  if (root?.notation === 'BPMN') {
    return { notation: 'BPMN', subFilter: 'activities', type: 'BPMN_UserTask' }
  }
  return { notation: 'ArchiMate', subFilter: 'application', type: 'ArchiMate_ApplicationComponent' }
}

const initialDefaults = inferDefaults()
const packageId = ref(initialPackageId.value)
const activeNotation = ref<NotationTab>(initialDefaults.notation)
const activeSubFilter = ref<SubFilter>(initialDefaults.subFilter)
const typeSearch = ref('')
const elementType = ref<ElementType>(initialDefaults.type)
const title = ref('')
const alias = ref('')
const externalUrl = ref('')
const stereotype = ref('')
const attributesText = ref('')
const operationsText = ref('')
const bpmnEventDefinition = ref<BpmnEventDefinition>('None')
const bpmnIsInterrupting = ref(true)
const bpmnLoopCharacteristic = ref<BpmnLoopCharacteristic>('None')
const bpmnIsExpanded = ref(true)
const bpmnIsCollection = ref(false)
const bpmnDataState = ref('')
const description = ref('')
const notes = ref('')
const tags = ref<ElementTagDto[]>([])
const submitting = ref(false)
const errorMsg = ref('')

const packageOptions = computed(() =>
  workspace.packages.map((p) => ({
    id: p.id,
    label: workspace.getPackagePathLabel(p.id),
  })),
)

const totalElementTypeCount =
  ARCHIMATE_ELEMENT_DEFS.length + UML_ELEMENT_DEFS.length + BPMN_ELEMENT_DEFS.length

function switchNotation(next: NotationTab) {
  activeNotation.value = next
  activeSubFilter.value = 'all'
  typeSearch.value = ''
}

const subTabs = computed<Array<{ id: SubFilter; label: string; color?: string }>>(() => {
  if (activeNotation.value === 'ArchiMate') {
    return [
      { id: 'all', label: `Alle ArchiMate (${activeViewpoint.value?.elementTypes.length ?? ARCHIMATE_ELEMENT_DEFS.length})` },
      ...ARCHIMATE_LAYER_ORDER.filter((layer) => ARCHIMATE_ELEMENT_DEFS.some((item) =>
        item.layer === layer && allowsElementType(item.type),
      )).map((l) => ({
        id: l as SubFilter,
        label: ARCHIMATE_LAYER_META[l].shortLabel,
        color: ARCHIMATE_LAYER_META[l].border,
      })),
    ]
  }
  if (activeNotation.value === 'UML') {
    return [
      { id: 'all', label: `Alle UML (${UML_ELEMENT_DEFS.length})` },
      ...UML_CATEGORY_ORDER.map((c) => ({
        id: c as SubFilter,
        label: UML_CATEGORY_META[c].shortLabel,
        color: UML_CATEGORY_META[c].border,
      })),
    ]
  }
  if (activeNotation.value === 'BPMN') {
    return [
      { id: 'all', label: `Alle BPMN (${BPMN_ELEMENT_DEFS.length})` },
      ...BPMN_CATEGORY_ORDER.map((c) => ({
        id: c as SubFilter,
        label: BPMN_CATEGORY_META[c].shortLabel,
        color: BPMN_CATEGORY_META[c].border,
      })),
    ]
  }
  return []
})

interface PickerItem {
  type: ElementType
  shortLabel: string
  groupLabel: string
  notation: 'ArchiMate' | 'UML' | 'BPMN'
  subKey: ArchiMateLayer | UmlCategory | BpmnCategory
  palette: ReturnType<typeof getElementPalette>
}

const allPickerItems: PickerItem[] = [
  ...ARCHIMATE_ELEMENT_DEFS.map((d) => ({
    type: d.type as ElementType,
    shortLabel: d.shortLabel,
    groupLabel: ARCHIMATE_LAYER_META[d.layer].shortLabel,
    notation: 'ArchiMate' as const,
    subKey: d.layer,
    palette: getElementPalette(d.type),
  })),
  ...UML_ELEMENT_DEFS.map((d) => ({
    type: d.type as ElementType,
    shortLabel: d.shortLabel,
    groupLabel: UML_CATEGORY_META[d.category].shortLabel,
    notation: 'UML' as const,
    subKey: d.category,
    palette: getElementPalette(d.type),
  })),
  ...BPMN_ELEMENT_DEFS.map((d) => ({
    type: d.type as ElementType,
    shortLabel: d.shortLabel,
    groupLabel: BPMN_CATEGORY_META[d.category].shortLabel,
    notation: 'BPMN' as const,
    subKey: d.category,
    palette: getElementPalette(d.type),
  })),
]

const filteredTypeItems = computed(() => {
  const q = typeSearch.value.trim().toLowerCase()
  return allPickerItems.filter((item) => {
    if (!allowsElementType(item.type)) return false
    if (!q) {
      if (activeNotation.value !== 'all' && item.notation !== activeNotation.value) {
        return false
      }
      if (activeSubFilter.value !== 'all' && item.subKey !== activeSubFilter.value) {
        return false
      }
      return true
    }
    return (
      item.shortLabel.toLowerCase().includes(q) ||
      item.groupLabel.toLowerCase().includes(q) ||
      item.type.toLowerCase().includes(q)
    )
  })
})

watch(activeViewpoint, (viewpoint) => {
  if (!viewpoint) return
  activeNotation.value = 'ArchiMate'
  activeSubFilter.value = 'all'
  if (!allowsElementType(elementType.value)) {
    const first = viewpoint.elementTypes[0]
    if (first) selectElementType(first)
  }
}, { immediate: true })

const selectedMeta = computed(() => ELEMENT_TYPE_META[elementType.value])
const selectedPalette = computed(() => getElementPalette(elementType.value))
const selectedIsUml = computed(() => isUmlElement(elementType.value))
const selectedIsBpmn = computed(() => isBpmnElement(elementType.value))
const selectedIsBpmnEvent = computed(() => isBpmnEventType(elementType.value))
const selectedIsBpmnActivity = computed(() => isBpmnActivityType(elementType.value))
const selectedIsBpmnSubProcess = computed(() => isBpmnSubProcessType(elementType.value))
const selectedIsBpmnData = computed(() => isBpmnDataType(elementType.value))
const allowedBpmnEventDefs = computed(() => getAllowedBpmnEventDefinitions(elementType.value))

function selectElementType(next: ElementType) {
  elementType.value = next
  const allowedDefs = getAllowedBpmnEventDefinitions(next)
  if (allowedDefs.length > 0 && !allowedDefs.includes(bpmnEventDefinition.value)) {
    bpmnEventDefinition.value = allowedDefs[0]
  }
}

function addTagRow() {
  tags.value.push({ key: '', value: '' })
}

function removeTagRow(idx: number) {
  tags.value.splice(idx, 1)
}

function parseLines(raw: string): string[] | undefined {
  const lines = raw
    .split('\n')
    .map((l) => l.trim())
    .filter((l) => l.length > 0)
  return lines.length > 0 ? lines : undefined
}

async function submit() {
  if (!allowsElementType(elementType.value)) {
    errorMsg.value = 'Wähle einen vom Viewpoint vorgesehenen Elementtyp.'
    return
  }
  if (!packageId.value) {
    errorMsg.value = 'Bitte ein Ziel-Package auswählen.'
    return
  }
  if (!title.value.trim() && !isJunctionType(elementType.value)) {
    errorMsg.value = 'Bitte einen Titel für das Element angeben.'
    return
  }

  const normalizedLink = normalizeExternalUrl(externalUrl.value)
  if (!normalizedLink.ok) {
    errorMsg.value = normalizedLink.error
    return
  }

  const cleanedTags = tags.value
    .map((t) => ({ key: t.key.trim(), value: t.value.trim() }))
    .filter((t) => t.key.length > 0)

  const umlStereotype = selectedIsUml.value && stereotype.value.trim() ? stereotype.value.trim() : undefined
  const umlAttributes = selectedIsUml.value && selectedMeta.value.supportsAttributes ? parseLines(attributesText.value) : undefined
  const umlOperations = selectedIsUml.value && selectedMeta.value.supportsOperations ? parseLines(operationsText.value) : undefined

  const bpmnFields = selectedIsBpmn.value
    ? {
        bpmnEventDefinition: selectedIsBpmnEvent.value ? bpmnEventDefinition.value : undefined,
        bpmnIsInterrupting:
          elementType.value === 'BPMN_StartEvent' || elementType.value === 'BPMN_BoundaryEvent'
            ? bpmnIsInterrupting.value
            : undefined,
        bpmnLoopCharacteristic:
          selectedIsBpmnActivity.value && bpmnLoopCharacteristic.value !== 'None'
            ? bpmnLoopCharacteristic.value
            : undefined,
        bpmnIsExpanded:
          selectedIsBpmnSubProcess.value || elementType.value === 'BPMN_Pool'
            ? bpmnIsExpanded.value
            : undefined,
        bpmnIsCollection:
          elementType.value === 'BPMN_DataObject' ||
          elementType.value === 'BPMN_DataInput' ||
          elementType.value === 'BPMN_DataOutput'
            ? bpmnIsCollection.value
            : undefined,
        bpmnDataState:
          selectedIsBpmnData.value && bpmnDataState.value.trim()
            ? bpmnDataState.value.trim()
            : undefined,
      }
    : {}

  submitting.value = true
  errorMsg.value = ''

  try {
    if (props.placeInActiveView && workspace.activeViewId) {
      await workspace.createElementInActiveView({
        packageId: packageId.value,
        elementType: elementType.value,
        title: title.value.trim(),
        alias: alias.value.trim() || undefined,
        description: description.value.trim() || undefined,
        notes: notes.value.trim() ? notes.value : undefined,
        externalUrl: normalizedLink.value,
        tags: cleanedTags,
        stereotype: umlStereotype,
        attributes: umlAttributes,
        operations: umlOperations,
        ...bpmnFields,
        x: props.placementCoords?.x,
        y: props.placementCoords?.y,
      })
      toast.success(`Element „${getElementDisplayName({ title: title.value.trim(), elementType: elementType.value })}“ angelegt und in der View platziert.`)
    } else {
      await workspace.createElement({
        packageId: packageId.value,
        elementType: elementType.value,
        title: title.value.trim(),
        alias: alias.value.trim() || undefined,
        description: description.value.trim() || undefined,
        notes: notes.value.trim() ? notes.value : undefined,
        externalUrl: normalizedLink.value,
        tags: cleanedTags,
        stereotype: umlStereotype,
        attributes: umlAttributes,
        operations: umlOperations,
        ...bpmnFields,
      })
      toast.success(`Element „${getElementDisplayName({ title: title.value.trim(), elementType: elementType.value })}“ im Modell angelegt.`)
    }
    emit('close')
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : 'Element konnte nicht angelegt werden.'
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
          <PlusSquare :size="18" />
          {{ placeInActiveView ? 'Neues Element anlegen & platzieren' : 'Neues Element anlegen' }}
        </h3>
        <button class="icon-btn" type="button" @click="emit('close')">
          <X :size="17" />
        </button>
      </div>

      <form @submit.prevent="submit">
        <div class="modal-body">
          <div v-if="errorMsg" class="alert-error">{{ errorMsg }}</div>

          <div v-if="packageOptions.length === 0" class="alert-error">
            Es existiert noch kein Package im Workspace. Bitte zuerst ein Modell und ein Package anlegen.
          </div>

          <div class="top-row">
            <div class="form-group">
              <label class="form-label" for="el-pkg">Modell / Package *</label>
              <select id="el-pkg" v-model="packageId" class="form-select" required>
                <option value="" disabled>Package wählen …</option>
                <option v-for="opt in packageOptions" :key="opt.id" :value="opt.id">
                  {{ opt.label }}
                </option>
              </select>
            </div>

            <div class="form-group">
              <label class="form-label">Gewählter Elementtyp</label>
              <div
                class="selected-type-pill"
                :style="{
                  background: selectedPalette.header,
                  borderColor: selectedPalette.border,
                  color: selectedPalette.text,
                }"
              >
                <ArchiMateIcon :type="elementType" :size="16" />
                <span>{{ selectedMeta.label }}</span>
              </div>
            </div>
          </div>

          <!-- ArchiMate 3.2 & UML 2.5.1 Element Picker -->
          <div class="form-group">
            <div class="picker-head">
              <div class="notation-switch">
                <button
                  type="button"
                  class="notation-pill"
                  :class="{ active: activeNotation === 'all' && !typeSearch.trim() }"
                  v-if="!activeViewpoint"
                  @click="switchNotation('all')"
                >
                  Alle ({{ totalElementTypeCount }})
                </button>
                <button
                  type="button"
                  class="notation-pill"
                  :class="{ active: activeNotation === 'ArchiMate' && !typeSearch.trim() }"
                  @click="switchNotation('ArchiMate')"
                >
                  ArchiMate ({{ activeViewpoint?.elementTypes.length ?? ARCHIMATE_ELEMENT_DEFS.length }})
                </button>
                <button
                  type="button"
                  class="notation-pill"
                  :class="{ active: activeNotation === 'UML' && !typeSearch.trim() }"
                  v-if="!activeViewpoint"
                  @click="switchNotation('UML')"
                >
                  UML ({{ UML_ELEMENT_DEFS.length }})
                </button>
                <button
                  type="button"
                  class="notation-pill"
                  :class="{ active: activeNotation === 'BPMN' && !typeSearch.trim() }"
                  v-if="!activeViewpoint"
                  @click="switchNotation('BPMN')"
                >
                  BPMN ({{ BPMN_ELEMENT_DEFS.length }})
                </button>
              </div>

              <div class="type-search-wrap">
                <Search :size="13" class="type-search-icon" />
                <input
                  v-model="typeSearch"
                  type="text"
                  class="form-input type-search-input"
                  placeholder="Typ suchen (z. B. Class, Lifeline, Actor, Node) …"
                />
              </div>
            </div>

            <div v-if="subTabs.length > 0" class="layer-tabs">
              <button
                v-for="tab in subTabs"
                :key="tab.id"
                type="button"
                class="layer-tab"
                :class="{ active: activeSubFilter === tab.id && !typeSearch.trim() }"
                @click="
                  activeSubFilter = tab.id;
                  typeSearch = ''
                "
              >
                <span
                  v-if="tab.color"
                  class="layer-dot"
                  :style="{ background: tab.color }"
                />
                {{ tab.label }}
              </button>
            </div>

            <div class="type-grid">
              <button
                v-for="item in filteredTypeItems"
                :key="item.type"
                type="button"
                class="type-chip"
                :class="{ selected: elementType === item.type }"
                :style="{
                  '--chip-bg': item.palette.bg,
                  '--chip-header': item.palette.header,
                  '--chip-border': item.palette.border,
                  '--chip-text': item.palette.text,
                }"
                @click="selectElementType(item.type)"
              >
                <span class="type-chip-icon">
                  <ArchiMateIcon :type="item.type" :size="15" />
                </span>
                <span class="type-chip-text">
                  <span class="type-chip-name">{{ item.shortLabel }}</span>
                  <span
                    v-if="activeNotation === 'all' || activeSubFilter === 'all' || typeSearch.trim()"
                    class="type-chip-layer"
                  >
                    {{ item.groupLabel }}
                  </span>
                </span>
              </button>
              <div v-if="filteredTypeItems.length === 0" class="empty-types">
                Kein Elementtyp für „{{ typeSearch }}“ gefunden.
              </div>
            </div>
          </div>

          <div class="two-col">
            <div class="form-group">
              <label class="form-label" for="el-title">Titel{{ isJunctionType(elementType) ? '' : ' *' }}</label>
              <input
                id="el-title"
                v-model="title"
                type="text"
                class="form-input"
                :placeholder="selectedIsUml ? 'z. B. OrderService oder :Customer' : 'z. B. Gasportfoliomanagement'"
                autofocus
                :required="!isJunctionType(elementType)"
              />
            </div>

            <div class="form-group">
              <label class="form-label" for="el-alias">Alias</label>
              <input
                id="el-alias"
                v-model="alias"
                type="text"
                class="form-input"
                placeholder="z. B. GPM"
              />
            </div>
          </div>

          <div class="form-group">
            <label class="form-label" for="el-external-url">Link</label>
            <input
              id="el-external-url"
              v-model="externalUrl"
              type="text"
              inputmode="url"
              class="form-input"
              placeholder="https:// …"
            />
          </div>

          <!-- BPMN 2.0.2 optional properties -->
          <div
            v-if="
              selectedIsBpmn &&
              (selectedIsBpmnEvent ||
                selectedIsBpmnActivity ||
                elementType === 'BPMN_Pool' ||
                selectedIsBpmnData)
            "
            class="uml-fields-box"
          >
            <div v-if="selectedIsBpmnEvent" class="two-col">
              <div class="form-group" style="margin-bottom: 6px">
                <label class="form-label" for="el-bpmn-ev">BPMN Event-Trigger</label>
                <select id="el-bpmn-ev" v-model="bpmnEventDefinition" class="form-select">
                  <option v-for="ed in allowedBpmnEventDefs" :key="ed" :value="ed">
                    {{ BPMN_EVENT_DEFINITION_LABELS[ed] }}
                  </option>
                </select>
              </div>
              <div
                v-if="elementType === 'BPMN_StartEvent' || elementType === 'BPMN_BoundaryEvent'"
                class="form-group"
                style="margin-bottom: 6px; display: flex; align-items: flex-end"
              >
                <label class="checkbox-row" style="padding-bottom: 6px">
                  <input v-model="bpmnIsInterrupting" type="checkbox" />
                  <span>Unterbrechend (Interrupting)</span>
                </label>
              </div>
            </div>

            <div v-if="selectedIsBpmnActivity" class="two-col">
              <div class="form-group" style="margin-bottom: 6px">
                <label class="form-label" for="el-bpmn-loop">Schleifen- / Multi-Instanz-Marker</label>
                <select id="el-bpmn-loop" v-model="bpmnLoopCharacteristic" class="form-select">
                  <option v-for="lc in ALL_BPMN_LOOP_CHARACTERISTICS" :key="lc" :value="lc">
                    {{ BPMN_LOOP_CHARACTERISTIC_LABELS[lc] }}
                  </option>
                </select>
              </div>
              <div
                v-if="selectedIsBpmnSubProcess"
                class="form-group"
                style="margin-bottom: 6px; display: flex; align-items: flex-end"
              >
                <label class="checkbox-row" style="padding-bottom: 6px">
                  <input v-model="bpmnIsExpanded" type="checkbox" />
                  <span>Aufgeklappt (Container)</span>
                </label>
              </div>
            </div>

            <div v-if="elementType === 'BPMN_Pool'" class="form-group" style="margin-bottom: 0">
              <label class="checkbox-row">
                <input v-model="bpmnIsExpanded" type="checkbox" />
                <span>White-Box Pool (aufgeklappt — deaktivieren für externen Black-Box Pool)</span>
              </label>
            </div>

            <div v-if="selectedIsBpmnData" class="two-col">
              <div class="form-group" style="margin-bottom: 0">
                <label class="form-label" for="el-bpmn-state">Daten-Zustand (optional)</label>
                <input
                  id="el-bpmn-state"
                  v-model="bpmnDataState"
                  type="text"
                  maxlength="100"
                  class="form-input"
                  placeholder="z. B. geprüft, freigegeben"
                />
              </div>
              <div
                v-if="elementType !== 'BPMN_DataStore'"
                class="form-group"
                style="margin-bottom: 0; display: flex; align-items: flex-end"
              >
                <label class="checkbox-row" style="padding-bottom: 6px">
                  <input v-model="bpmnIsCollection" type="checkbox" />
                  <span>Collection (|||)</span>
                </label>
              </div>
            </div>
          </div>

          <!-- UML 2.5.1 optional stereotype & compartments -->
          <div v-if="selectedIsUml" class="uml-fields-box">
            <div class="form-group" style="margin-bottom: 8px">
              <label class="form-label" for="el-stereo">UML-Stereotyp (optional)</label>
              <input
                id="el-stereo"
                v-model="stereotype"
                type="text"
                maxlength="100"
                class="form-input"
                :placeholder="selectedMeta.stereotype || 'z. B. «entity», «service», «boundary»'"
              />
            </div>

            <div
              v-if="selectedMeta.supportsAttributes || selectedMeta.supportsOperations"
              class="uml-comp-grid"
              :class="{ single: !(selectedMeta.supportsAttributes && selectedMeta.supportsOperations) }"
            >
              <div v-if="selectedMeta.supportsAttributes" class="form-group" style="margin-bottom: 0">
                <label class="form-label" for="el-attrs">
                  {{ selectedMeta.attributesLabel || 'Attribute' }} (eine Zeile pro Eintrag)
                </label>
                <textarea
                  id="el-attrs"
                  v-model="attributesText"
                  class="form-textarea mono-textarea"
                  rows="3"
                  placeholder="- id: UUID&#10;- status: OrderStatus"
                />
              </div>

              <div v-if="selectedMeta.supportsOperations" class="form-group" style="margin-bottom: 0">
                <label class="form-label" for="el-ops">
                  {{ selectedMeta.operationsLabel || 'Operationen' }} (eine Zeile pro Eintrag)
                </label>
                <textarea
                  id="el-ops"
                  v-model="operationsText"
                  class="form-textarea mono-textarea"
                  rows="3"
                  placeholder="+ submit(): Boolean&#10;+ cancel(): void"
                />
              </div>
            </div>
          </div>

          <div class="form-group">
            <label class="form-label" for="el-desc">Beschreibung</label>
            <textarea
              id="el-desc"
              v-model="description"
              class="form-textarea"
              placeholder="Fachliche oder technische Beschreibung des Elements …"
            />
          </div>

          <div class="form-group">
            <MarkdownNotesField id="el-notes" v-model="notes" compact />
          </div>

          <div class="form-group">
            <div class="form-label">
              <span>Tags / Properties (Schlüssel / Wert)</span>
              <button class="btn btn-xs btn-secondary" type="button" @click="addTagRow">
                <Plus :size="12" /> Tag hinzufügen
              </button>
            </div>
            <div v-if="tags.length === 0" class="form-hint">
              Keine Tags hinterlegt (optional, z. B. domain = Energiehandel, criticality = high).
            </div>
            <div v-else class="tag-rows">
              <div v-for="(tag, idx) in tags" :key="idx" class="tag-row">
                <input
                  v-model="tag.key"
                  type="text"
                  class="form-input"
                  placeholder="Schlüssel (z. B. owner)"
                />
                <input
                  v-model="tag.value"
                  type="text"
                  class="form-input"
                  placeholder="Wert (z. B. Team Handel)"
                />
                <button class="icon-btn danger" type="button" @click="removeTagRow(idx)">
                  <Trash2 :size="14" />
                </button>
              </div>
            </div>
          </div>
        </div>

        <div class="modal-footer">
          <button class="btn btn-secondary" type="button" @click="emit('close')">Abbrechen</button>
          <button
            class="btn btn-primary"
            type="submit"
            :disabled="submitting || packageOptions.length === 0"
          >
            {{
              submitting
                ? 'Wird gespeichert …'
                : placeInActiveView
                  ? 'Anlegen & in View platzieren'
                  : 'Element anlegen'
            }}
          </button>
        </div>
      </form>
    </div>
  </div>
</template>

<style scoped>
.top-row {
  display: grid;
  grid-template-columns: 1.3fr 1fr;
  gap: 10px;
}

.selected-type-pill {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 7px 11px;
  border-radius: var(--radius-sm);
  border: 1.5px solid;
  font-size: 12.5px;
  font-weight: 700;
  min-height: 36px;
}

.picker-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  margin-bottom: 7px;
  flex-wrap: wrap;
}

.notation-switch {
  display: inline-flex;
  padding: 2px;
  border-radius: var(--radius-sm);
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  gap: 2px;
}

.notation-pill {
  border: none;
  background: transparent;
  padding: 4px 9px;
  border-radius: 4px;
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
  cursor: pointer;
}

.notation-pill.active {
  background: var(--bg-surface);
  color: var(--text-primary);
  box-shadow: var(--shadow-xs);
}

.type-search-wrap {
  position: relative;
  min-width: 210px;
  flex: 1;
  max-width: 280px;
}

.type-search-icon {
  position: absolute;
  left: 9px;
  top: 50%;
  transform: translateY(-50%);
  color: var(--text-muted);
  pointer-events: none;
}

.type-search-input {
  padding: 5px 8px 5px 28px;
  font-size: 12px;
}

.layer-tabs {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
  margin-bottom: 8px;
}

.layer-tab {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 4px 8px;
  border-radius: 999px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  font-size: 11.5px;
  font-weight: 500;
  color: var(--text-secondary);
  cursor: pointer;
  transition: all 0.12s ease;
}

.layer-tab:hover {
  border-color: var(--border-strong);
  background: var(--bg-hover);
}

.layer-tab.active {
  background: var(--text-primary);
  border-color: var(--text-primary);
  color: #ffffff;
  font-weight: 600;
}

.layer-dot {
  width: 7px;
  height: 7px;
  border-radius: 999px;
  flex-shrink: 0;
}

.type-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(160px, 1fr));
  gap: 6px;
  max-height: 185px;
  overflow-y: auto;
  padding: 6px;
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-subtle);
}

.type-chip {
  display: flex;
  align-items: center;
  gap: 7px;
  padding: 6px 8px;
  border-radius: 6px;
  border: 1.5px solid var(--border);
  background: var(--bg-surface);
  cursor: pointer;
  text-align: left;
  transition: all 0.12s ease;
}

.type-chip:hover {
  border-color: var(--chip-border);
  background: var(--chip-bg);
}

.type-chip.selected {
  border-color: var(--chip-border);
  background: var(--chip-header);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--chip-border) 30%, transparent);
}

.type-chip-icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 24px;
  border-radius: 5px;
  background: var(--chip-header);
  color: var(--chip-text);
  flex-shrink: 0;
}

.type-chip.selected .type-chip-icon {
  background: rgba(255, 255, 255, 0.72);
}

.type-chip-text {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.type-chip-name {
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.type-chip-layer {
  font-size: 10px;
  color: var(--text-muted);
}

.empty-types {
  grid-column: 1 / -1;
  padding: 16px;
  text-align: center;
  font-size: 12px;
  color: var(--text-muted);
}

.two-col {
  display: grid;
  grid-template-columns: 2fr 1fr;
  gap: 10px;
}

.uml-fields-box {
  padding: 10px 12px;
  border-radius: var(--radius-sm);
  border: 1px solid #c7d2fe;
  background: #f8faff;
  margin-bottom: 12px;
}

.uml-comp-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
}

.uml-comp-grid.single {
  grid-template-columns: 1fr;
}

.mono-textarea {
  font-family: var(--font-mono);
  font-size: 11.5px;
  min-height: 64px;
}

.tag-rows {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.tag-row {
  display: grid;
  grid-template-columns: 1fr 1fr auto;
  gap: 6px;
  align-items: center;
}
</style>
