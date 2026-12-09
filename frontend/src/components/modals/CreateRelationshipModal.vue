<script setup lang="ts">
import { isJunctionType } from '@/data/archimate32'
import { getAllowedRelationshipTypesInGraph } from '@/utils/junctionRules'
import { computed, ref, watch } from 'vue'
import { isArchiMateRelationship, relationshipEndpointLabel, relationshipEndpointTypes } from '@/utils/relationshipEndpoints'
import { X, GitBranch, ArrowRight, ArrowLeftRight, Search, ShieldCheck } from 'lucide-vue-next'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import {
  ACCESS_TYPE_LABELS,
  ALL_ACCESS_TYPES,
  EDGE_HANDLE_LABELS,
  ELEMENT_TYPE_META,
  getElementDisplayName,
  RELATIONSHIP_TYPE_META,
  getElementPalette,
  isArchiMateElement,
  isBpmnElement,
  isCrossNotationRelationship,
  isUmlElement,
  suggestRelationshipType,
  supportsUmlMultiplicity,
  type AccessType,
  type EdgeHandleId,
  type RelationshipType,
} from '@/types/models'

const props = defineProps<{
  initialSourceElementId?: string | null
  initialTargetElementId?: string | null
  initialSourceRelationshipId?: string | null
  initialTargetRelationshipId?: string | null
  sourceEdgeId?: string | null
  targetEdgeId?: string | null
  viewId?: string | null
  sourceNodeId?: string | null
  targetNodeId?: string | null
  sourceHandle?: EdgeHandleId | null
  targetHandle?: EdgeHandleId | null
  lockEndpoints?: boolean
}>()

const emit = defineEmits<{ close: [] }>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const sourceElementId = ref(props.initialSourceElementId || '')
const targetElementId = ref(props.initialTargetElementId || '')
const sourceRelationshipId = ref(props.initialSourceRelationshipId ?? null)
const targetRelationshipId = ref(props.initialTargetRelationshipId ?? null)
const currentSourceEdgeId = ref(props.sourceEdgeId ?? null)
const currentTargetEdgeId = ref(props.targetEdgeId ?? null)
const hasSource = computed(() => Boolean(sourceElementId.value || sourceRelationshipId.value))
const hasTarget = computed(() => Boolean(targetElementId.value || targetRelationshipId.value))
const hasRelationshipEndpoint = computed(() => Boolean(sourceRelationshipId.value || targetRelationshipId.value))
const sourceRelationshipLabel = computed(() => sourceRelationshipId.value
  ? relationshipEndpointLabel(workspace.relationshipById.get(sourceRelationshipId.value), workspace.elementById, workspace.relationshipById)
  : null)
const targetRelationshipLabel = computed(() => targetRelationshipId.value
  ? relationshipEndpointLabel(workspace.relationshipById.get(targetRelationshipId.value), workspace.elementById, workspace.relationshipById)
  : null)
const currentSourceNodeId = ref(props.sourceNodeId ?? null)
const currentTargetNodeId = ref(props.targetNodeId ?? null)
const currentSourceHandle = ref<EdgeHandleId | null>(props.sourceHandle ?? null)
const currentTargetHandle = ref<EdgeHandleId | null>(props.targetHandle ?? null)
const sourceQuery = ref('')
const targetQuery = ref('')

const sourceElement = computed(() =>
  sourceElementId.value ? workspace.elementById.get(sourceElementId.value) : undefined,
)
const targetElement = computed(() =>
  targetElementId.value ? workspace.elementById.get(targetElementId.value) : undefined,
)

const isStrictArchiMatePair = computed(
  () =>
    Boolean(sourceElement.value && targetElement.value) &&
    isArchiMateElement(sourceElement.value!.elementType) &&
    isArchiMateElement(targetElement.value!.elementType),
)

const isStrictUmlPair = computed(
  () =>
    Boolean(sourceElement.value && targetElement.value) &&
    isUmlElement(sourceElement.value!.elementType) &&
    isUmlElement(targetElement.value!.elementType),
)

const isStrictBpmnPair = computed(
  () =>
    Boolean(sourceElement.value && targetElement.value) &&
    isBpmnElement(sourceElement.value!.elementType) &&
    isBpmnElement(targetElement.value!.elementType),
)

const endpointRelationshipTypes = computed<RelationshipType[]>(() => {
  if (!hasRelationshipEndpoint.value) {
    return getAllowedRelationshipTypesInGraph(
      sourceElementId.value, targetElementId.value, workspace.elementById, workspace.relationships,
    )
  }
  if (sourceRelationshipId.value && targetRelationshipId.value) return []
  const relationshipId = sourceRelationshipId.value ?? targetRelationshipId.value
  if (!relationshipId) return []
  return relationshipEndpointTypes(
    (sourceElement.value ?? targetElement.value)?.elementType,
    Boolean(sourceRelationshipId.value),
    isArchiMateRelationship(relationshipId, workspace.relationshipById, workspace.elementById),
  )
})

const selectedViewpoint = computed(() => workspace.getViewpointForView(props.viewId))
const allowedRelationshipTypes = computed(() => {
  const viewpoint = selectedViewpoint.value
  return viewpoint
    ? endpointRelationshipTypes.value.filter((type) => viewpoint.relationshipTypes.includes(type))
    : endpointRelationshipTypes.value
})

const relationshipType = ref<RelationshipType>(
  suggestRelationshipType(sourceElement.value?.elementType, targetElement.value?.elementType),
)
const userTouchedType = ref(false)
const name = ref('')
const description = ref('')
const accessType = ref<AccessType>('Access')
const influenceModifier = ref('')
const isDirected = ref(false)
const sourceMultiplicity = ref('')
const targetMultiplicity = ref('')
const sourceRole = ref('')
const targetRole = ref('')
const relStereotype = ref('')
const isDefaultFlow = ref(false)
const conditionExpression = ref('')
const submitting = ref(false)
const errorMsg = ref('')

const influencePresets = ['+', '++', '-', '--', '+/-']
const multiplicityPresets = ['1', '0..1', '0..*', '1..*', '*']

const showUmlMultiplicityFields = computed(
  () =>
    !isStrictArchiMatePair.value &&
    !isStrictBpmnPair.value &&
    supportsUmlMultiplicity(relationshipType.value),
)
const showUmlStereotypeField = computed(
  () => !hasRelationshipEndpoint.value && !isStrictArchiMatePair.value && !isStrictBpmnPair.value,
)

watch(
  allowedRelationshipTypes,
  (allowed) => {
    if (!hasSource.value || !hasTarget.value || !allowed.length) return
    if (!userTouchedType.value || !allowed.includes(relationshipType.value)) {
      const suggested = suggestRelationshipType(sourceElement.value?.elementType, targetElement.value?.elementType)
      relationshipType.value = allowed.includes(suggested) ? suggested : allowed[0]!
    }
  },
  { immediate: true },
)

const isCrossNotation = computed(() =>
  isCrossNotationRelationship(sourceElement.value?.elementType, targetElement.value?.elementType),
)

const sourcePalette = computed(() =>
  sourceElement.value ? getElementPalette(sourceElement.value.elementType) : null,
)
const targetPalette = computed(() =>
  targetElement.value ? getElementPalette(targetElement.value.elementType) : null,
)

function swapDirection() {
  const prevSrc = sourceElementId.value
  sourceElementId.value = targetElementId.value
  targetElementId.value = prevSrc

  const prevSrcRelationship = sourceRelationshipId.value
  sourceRelationshipId.value = targetRelationshipId.value
  targetRelationshipId.value = prevSrcRelationship

  const prevSrcEdge = currentSourceEdgeId.value
  currentSourceEdgeId.value = currentTargetEdgeId.value
  currentTargetEdgeId.value = prevSrcEdge

  const prevSrcNode = currentSourceNodeId.value
  currentSourceNodeId.value = currentTargetNodeId.value
  currentTargetNodeId.value = prevSrcNode

  const prevSrcHandle = currentSourceHandle.value
  currentSourceHandle.value = currentTargetHandle.value
  currentTargetHandle.value = prevSrcHandle

  userTouchedType.value = false
  errorMsg.value = ''
}

function filterElements(query: string, excludeId?: string) {
  const q = query.trim().toLowerCase()
  return workspace.elements
    .filter((el) => {
      if (excludeId && el.id === excludeId) return false
      if (selectedViewpoint.value && !selectedViewpoint.value.elementTypes.includes(el.elementType)) return false
      if (!q) return true
      const path = workspace.getPackagePathLabel(el.packageId).toLowerCase()
      const typeLabel = ELEMENT_TYPE_META[el.elementType].shortLabel.toLowerCase()
      return (
        el.title.toLowerCase().includes(q) ||
        (el.alias && el.alias.toLowerCase().includes(q)) ||
        typeLabel.includes(q) ||
        path.includes(q)
      )
    })
    .sort((a, b) => a.title.localeCompare(b.title))
}

const sourceOptions = computed(() => filterElements(sourceQuery.value))
const targetOptions = computed(() => filterElements(targetQuery.value, sourceElementId.value))

const canSubmit = computed(
  () =>
    !submitting.value &&
    hasSource.value &&
    hasTarget.value &&
    allowedRelationshipTypes.value.includes(relationshipType.value),
)

async function submit() {
  if (!hasSource.value || !hasTarget.value) {
    errorMsg.value = 'Wähle Quelle und Ziel aus.'
    return
  }
  if (!hasRelationshipEndpoint.value && sourceElementId.value === targetElementId.value) {
    errorMsg.value = 'Quell- und Zielelement müssen unterschiedlich sein.'
    return
  }
  if (!allowedRelationshipTypes.value.includes(relationshipType.value)) {
    const std = isStrictBpmnPair.value
      ? 'BPMN'
      : isStrictUmlPair.value
        ? 'UML'
        : 'ArchiMate'
    errorMsg.value = `Dieser Beziehungstyp ist laut ${std} für diese Kombination nicht erlaubt.`
    return
  }

  submitting.value = true
  errorMsg.value = ''

  try {
    let viewId = props.viewId ?? undefined
    let sourceNodeId = currentSourceNodeId.value ?? undefined
    let targetNodeId = currentTargetNodeId.value ?? undefined

    // If not explicitly passed from edge drag, auto-attach edge in active view if both nodes are present
    if (!viewId && workspace.activeView) {
      const sNode = workspace.activeView.nodes.find((n) => n.elementId === sourceElementId.value)
      const tNode = workspace.activeView.nodes.find((n) => n.elementId === targetElementId.value)
      if (sNode && tNode) {
        viewId = workspace.activeView.id
        sourceNodeId = sNode.id
        targetNodeId = tNode.id
      }
    }

    await workspace.createRelationship({
      sourceElementId: sourceElementId.value || undefined,
      targetElementId: targetElementId.value || undefined,
      sourceRelationshipId: sourceRelationshipId.value ?? undefined,
      targetRelationshipId: targetRelationshipId.value ?? undefined,
      sourceEdgeId: currentSourceEdgeId.value ?? undefined,
      targetEdgeId: currentTargetEdgeId.value ?? undefined,
      relationshipType: relationshipType.value,
      name: name.value.trim() || undefined,
      description: description.value.trim() || undefined,
      viewId,
      sourceNodeId,
      targetNodeId,
      sourceHandle: viewId ? (currentSourceHandle.value ?? undefined) : undefined,
      targetHandle: viewId ? (currentTargetHandle.value ?? undefined) : undefined,
      accessType: relationshipType.value === 'Access' ? accessType.value : undefined,
      influenceModifier:
        relationshipType.value === 'Influence' && influenceModifier.value.trim()
          ? influenceModifier.value.trim()
          : undefined,
      isDirected: relationshipType.value === 'Association' ? isDirected.value : undefined,
      sourceMultiplicity:
        showUmlMultiplicityFields.value && sourceMultiplicity.value.trim()
          ? sourceMultiplicity.value.trim()
          : undefined,
      targetMultiplicity:
        showUmlMultiplicityFields.value && targetMultiplicity.value.trim()
          ? targetMultiplicity.value.trim()
          : undefined,
      sourceRole:
        showUmlMultiplicityFields.value && sourceRole.value.trim()
          ? sourceRole.value.trim()
          : undefined,
      targetRole:
        showUmlMultiplicityFields.value && targetRole.value.trim()
          ? targetRole.value.trim()
          : undefined,
      stereotype:
        showUmlStereotypeField.value && relStereotype.value.trim()
          ? relStereotype.value.trim()
          : undefined,
      isDefaultFlow:
        relationshipType.value === 'SequenceFlow' && isDefaultFlow.value ? true : undefined,
      conditionExpression:
        relationshipType.value === 'SequenceFlow' && !isDefaultFlow.value && conditionExpression.value.trim()
          ? conditionExpression.value.trim()
          : undefined,
    })

    toast.success(`Beziehung (${relationshipType.value}) angelegt.`)
    emit('close')
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : 'Beziehung konnte nicht angelegt werden.'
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
          <GitBranch :size="18" />
          Beziehung / Verknüpfung anlegen
        </h3>
        <button class="icon-btn" type="button" @click="emit('close')">
          <X :size="17" />
        </button>
      </div>

      <form @submit.prevent="submit">
        <div class="modal-body">
          <div v-if="errorMsg" class="alert-error">{{ errorMsg }}</div>

          <div v-if="isCrossNotation" class="cross-banner">
            <strong>Modellübergreifende Verknüpfung (ArchiMate ↔ UML ↔ BPMN):</strong>
            Alle Beziehungstypen sind zulässig. Empfohlen: <code>Realization</code>, <code>Serving</code> oder <code>Trace</code>.
          </div>

          <div v-else-if="isStrictArchiMatePair" class="archimate-rule-banner">
            <ShieldCheck :size="15" />
            <span>
              <strong>ArchiMate-Regelprüfung aktiv:</strong>
              {{ allowedRelationshipTypes.length }} zulässige Beziehungstyp{{
                allowedRelationshipTypes.length === 1 ? '' : 'en'
              }}
              für <em>{{ ELEMENT_TYPE_META[sourceElement!.elementType].shortLabel }}</em> →
              <em>{{ ELEMENT_TYPE_META[targetElement!.elementType].shortLabel }}</em>.
            </span>
          </div>

          <div v-else-if="isStrictUmlPair" class="uml-rule-banner">
            <ShieldCheck :size="15" />
            <span>
              <strong>UML-Regelprüfung aktiv:</strong>
              {{ allowedRelationshipTypes.length }} zulässige Beziehungstyp{{
                allowedRelationshipTypes.length === 1 ? '' : 'en'
              }}
              für <em>{{ ELEMENT_TYPE_META[sourceElement!.elementType].shortLabel }}</em> →
              <em>{{ ELEMENT_TYPE_META[targetElement!.elementType].shortLabel }}</em>.
            </span>
          </div>

          <div v-else-if="isStrictBpmnPair" class="archimate-rule-banner">
            <ShieldCheck :size="15" />
            <span>
              <strong>BPMN-Regelprüfung aktiv:</strong>
              {{ allowedRelationshipTypes.length }} zulässige Beziehung{{
                allowedRelationshipTypes.length === 1 ? '' : 'en'
              }}
              für <em>{{ ELEMENT_TYPE_META[sourceElement!.elementType].shortLabel }}</em> →
              <em>{{ ELEMENT_TYPE_META[targetElement!.elementType].shortLabel }}</em>.
            </span>
          </div>

          <div class="endpoints-grid">
            <div class="endpoint-col">
              <label class="form-label">Quellelement *</label>
              <strong v-if="sourceRelationshipLabel">{{ sourceRelationshipLabel }}</strong>
              <template v-else-if="lockEndpoints && sourceElement">
                <div class="locked-card">
                  <span
                    class="type-pill"
                    :style="
                      sourcePalette
                        ? {
                            background: sourcePalette.header,
                            borderColor: sourcePalette.border,
                            color: sourcePalette.text,
                          }
                        : undefined
                    "
                  >
                    <ArchiMateIcon :type="sourceElement.elementType" :size="13" />
                    {{ ELEMENT_TYPE_META[sourceElement.elementType].shortLabel }}
                  </span>
                  <strong>{{ getElementDisplayName(sourceElement) }}</strong>
                  <span v-if="sourceElement.alias" class="alias-code">{{ sourceElement.alias }}</span>
                  <div class="form-hint">{{ workspace.getPackagePathLabel(sourceElement.packageId) }}</div>
                </div>
              </template>
              <template v-else>
                <div class="mini-search">
                  <Search :size="13" class="mini-search-icon" />
                  <input
                    v-model="sourceQuery"
                    type="text"
                    class="form-input mini-search-input"
                    placeholder="Quelle nach Titel/Typ/Alias filtern …"
                  />
                </div>
                <select v-model="sourceElementId" class="form-select" size="5" required>
                  <option v-for="el in sourceOptions" :key="el.id" :value="el.id">
                    {{ getElementDisplayName(el) }} [{{ ELEMENT_TYPE_META[el.elementType].shortLabel }}] —
                    {{ workspace.getPackagePathLabel(el.packageId) }}
                  </option>
                </select>
              </template>
            </div>

            <div class="arrow-sep">
              <ArrowRight :size="20" />
              <button
                v-if="hasSource && hasTarget"
                type="button"
                class="btn btn-xs btn-secondary swap-btn"
                title="Richtung umkehren (Quelle ↔ Ziel tauschen)"
                @click="swapDirection"
              >
                <ArrowLeftRight :size="12" />
                Tauschen
              </button>
            </div>

            <div class="endpoint-col">
              <label class="form-label">Zielelement *</label>
              <strong v-if="targetRelationshipLabel">{{ targetRelationshipLabel }}</strong>
              <template v-else-if="lockEndpoints && targetElement">
                <div class="locked-card">
                  <span
                    class="type-pill"
                    :style="
                      targetPalette
                        ? {
                            background: targetPalette.header,
                            borderColor: targetPalette.border,
                            color: targetPalette.text,
                          }
                        : undefined
                    "
                  >
                    <ArchiMateIcon :type="targetElement.elementType" :size="13" />
                    {{ ELEMENT_TYPE_META[targetElement.elementType].shortLabel }}
                  </span>
                  <strong>{{ getElementDisplayName(targetElement) }}</strong>
                  <span v-if="targetElement.alias" class="alias-code">{{ targetElement.alias }}</span>
                  <div class="form-hint">{{ workspace.getPackagePathLabel(targetElement.packageId) }}</div>
                </div>
              </template>
              <template v-else>
                <div class="mini-search">
                  <Search :size="13" class="mini-search-icon" />
                  <input
                    v-model="targetQuery"
                    type="text"
                    class="form-input mini-search-input"
                    placeholder="Ziel nach Titel/Typ/Alias filtern …"
                    :autofocus="Boolean(initialSourceElementId)"
                  />
                </div>
                <select v-model="targetElementId" class="form-select" size="5" required>
                  <option v-for="el in targetOptions" :key="el.id" :value="el.id">
                    {{ getElementDisplayName(el) }} [{{ ELEMENT_TYPE_META[el.elementType].shortLabel }}] —
                    {{ workspace.getPackagePathLabel(el.packageId) }}
                  </option>
                </select>
              </template>
            </div>
          </div>

          <div
            v-if="hasSource && hasTarget && allowedRelationshipTypes.length === 0"
            class="alert-error"
          >
            <template v-if="hasRelationshipEndpoint">
              Für diese Endpunkte ist in dieser Richtung kein Beziehungstyp zulässig.
            </template>
            <template v-else-if="isJunctionType(sourceElement?.elementType) || isJunctionType(targetElement?.elementType)">
              Diese Verbindung ist über den Konnektor nicht zulässig. Der Beziehungstyp muss zur Kette passen und zwischen allen verbundenen Quellen und Zielen erlaubt sein.
            </template>
            <template v-else>
              Zwischen diesen beiden Elementtypen erlaubt
              {{ isStrictBpmnPair ? 'BPMN' : isStrictUmlPair ? 'UML' : 'ArchiMate' }} in dieser Richtung keine direkte
              Beziehung. Probiere ggf. „Tauschen“, um die Richtung umzukehren.
            </template>
          </div>

          <div v-if="currentSourceHandle || currentTargetHandle" class="handle-hint">
            Gewählte Anschlüsse in dieser View:
            <strong>{{ currentSourceHandle ? EDGE_HANDLE_LABELS[currentSourceHandle] : 'Automatisch' }}</strong>
            →
            <strong>{{ currentTargetHandle ? EDGE_HANDLE_LABELS[currentTargetHandle] : 'Automatisch' }}</strong>
          </div>

          <div class="two-col">
            <div class="form-group">
              <label class="form-label" for="rel-type">Beziehungstyp *</label>
              <select
                id="rel-type"
                v-model="relationshipType"
                class="form-select"
                :disabled="allowedRelationshipTypes.length === 0"
                @change="userTouchedType = true"
              >
                <option v-for="rt in allowedRelationshipTypes" :key="rt" :value="rt">
                  {{ RELATIONSHIP_TYPE_META[rt].label }}
                </option>
              </select>
            </div>

            <div class="form-group">
              <label class="form-label" for="rel-name">Beschriftung (optional)</label>
              <input
                id="rel-name"
                v-model="name"
                type="text"
                class="form-input"
                placeholder="z. B. Lastgänge / unterstützt"
              />
            </div>
          </div>

          <!-- ArchiMate 3.2 relationship-specific attributes -->
          <div v-if="relationshipType === 'Access'" class="attr-box">
            <label class="form-label" for="rel-access-type">Zugriffsrichtung (ArchiMate Access Type)</label>
            <select id="rel-access-type" v-model="accessType" class="form-select">
              <option v-for="at in ALL_ACCESS_TYPES" :key="at" :value="at">
                {{ ACCESS_TYPE_LABELS[at] }}
              </option>
            </select>
          </div>

          <div v-else-if="relationshipType === 'Influence'" class="attr-box">
            <label class="form-label" for="rel-influence-mod">
              Einflussstärke / Vorzeichen (optional, z. B. +, ++, -, --)
            </label>
            <div class="influence-row">
              <input
                id="rel-influence-mod"
                v-model="influenceModifier"
                type="text"
                maxlength="20"
                class="form-input"
                placeholder="z. B. + oder -"
              />
              <div class="preset-pills">
                <button
                  v-for="preset in influencePresets"
                  :key="preset"
                  type="button"
                  class="btn btn-xs"
                  :class="influenceModifier === preset ? 'btn-primary' : 'btn-secondary'"
                  @click="influenceModifier = influenceModifier === preset ? '' : preset"
                >
                  {{ preset }}
                </button>
              </div>
            </div>
          </div>

          <div v-else-if="relationshipType === 'Association'" class="attr-box">
            <label class="checkbox-row">
              <input v-model="isDirected" type="checkbox" />
              <span v-if="isStrictUmlPair || isStrictBpmnPair">
                <strong>Gerichtete Assoziation</strong> — zeigt eine offene
                Pfeilspitze Richtung Zielelement
              </span>
              <span v-else>
                <strong>Gerichtete Assoziation (ArchiMate)</strong> — zeigt eine halbe
                Pfeilspitze Richtung Zielelement
              </span>
            </label>
          </div>

          <!-- BPMN 2.0.2 SequenceFlow attributes -->
          <div v-else-if="relationshipType === 'SequenceFlow'" class="attr-box">
            <label class="checkbox-row" style="margin-bottom: 8px">
              <input
                v-model="isDefaultFlow"
                type="checkbox"
                @change="isDefaultFlow && (conditionExpression = '')"
              />
              <span>
                <strong>Standardfluss (Default Flow <code>/</code>)</strong> — wird gewählt, wenn keine andere Bedingung zutrifft
              </span>
            </label>
            <div v-if="!isDefaultFlow" class="form-group" style="margin-bottom: 0">
              <label class="form-label" for="rel-cond-expr">Bedingungsausdruck (Conditional Flow ◇, optional)</label>
              <input
                id="rel-cond-expr"
                v-model="conditionExpression"
                type="text"
                maxlength="500"
                class="form-input mono-input"
                placeholder="z. B. order.amount > 1000"
              />
            </div>
          </div>

          <!-- UML 2.5.1 Multiplicity & Role attributes -->
          <div v-if="showUmlMultiplicityFields" class="attr-box uml-attr-box">
            <div class="attr-box-title">UML Endpunkte (Multiplizität & Rollen)</div>
            <div class="two-col">
              <div class="form-group" style="margin-bottom: 8px">
                <label class="form-label" for="rel-src-mult">Quell-Multiplizität</label>
                <input
                  id="rel-src-mult"
                  v-model="sourceMultiplicity"
                  type="text"
                  maxlength="40"
                  class="form-input mono-input"
                  placeholder="z. B. 1 oder 0..1"
                />
                <div class="preset-pills" style="margin-top: 4px">
                  <button
                    v-for="p in multiplicityPresets"
                    :key="`sm-${p}`"
                    type="button"
                    class="btn btn-xs"
                    :class="sourceMultiplicity === p ? 'btn-primary' : 'btn-secondary'"
                    @click="sourceMultiplicity = sourceMultiplicity === p ? '' : p"
                  >
                    {{ p }}
                  </button>
                </div>
              </div>

              <div class="form-group" style="margin-bottom: 8px">
                <label class="form-label" for="rel-tgt-mult">Ziel-Multiplizität</label>
                <input
                  id="rel-tgt-mult"
                  v-model="targetMultiplicity"
                  type="text"
                  maxlength="40"
                  class="form-input mono-input"
                  placeholder="z. B. 0..* oder 1..*"
                />
                <div class="preset-pills" style="margin-top: 4px">
                  <button
                    v-for="p in multiplicityPresets"
                    :key="`tm-${p}`"
                    type="button"
                    class="btn btn-xs"
                    :class="targetMultiplicity === p ? 'btn-primary' : 'btn-secondary'"
                    @click="targetMultiplicity = targetMultiplicity === p ? '' : p"
                  >
                    {{ p }}
                  </button>
                </div>
              </div>
            </div>

            <div class="two-col">
              <div class="form-group" style="margin-bottom: 0">
                <label class="form-label" for="rel-src-role">Quell-Rolle</label>
                <input
                  id="rel-src-role"
                  v-model="sourceRole"
                  type="text"
                  maxlength="100"
                  class="form-input"
                  placeholder="z. B. customer"
                />
              </div>
              <div class="form-group" style="margin-bottom: 0">
                <label class="form-label" for="rel-tgt-role">Ziel-Rolle</label>
                <input
                  id="rel-tgt-role"
                  v-model="targetRole"
                  type="text"
                  maxlength="100"
                  class="form-input"
                  placeholder="z. B. orders"
                />
              </div>
            </div>
          </div>

          <div v-if="showUmlStereotypeField" class="form-group">
            <label class="form-label" for="rel-stereo">UML-Stereotyp (optional)</label>
            <input
              id="rel-stereo"
              v-model="relStereotype"
              type="text"
              maxlength="100"
              class="form-input"
              :placeholder="
                RELATIONSHIP_TYPE_META[relationshipType].defaultStereotype ||
                'z. B. «call», «instantiate», «derive»'
              "
            />
          </div>

          <div class="form-group">
            <label class="form-label" for="rel-desc">Beschreibung (optional)</label>
            <textarea
              id="rel-desc"
              v-model="description"
              class="form-textarea"
              placeholder="Optionale fachliche oder technische Erläuterung der Beziehung …"
            />
          </div>
        </div>

        <div class="modal-footer">
          <button class="btn btn-secondary" type="button" @click="emit('close')">Abbrechen</button>
          <button class="btn btn-primary" type="submit" :disabled="!canSubmit">
            {{ submitting ? 'Wird gespeichert …' : 'Beziehung anlegen' }}
          </button>
        </div>
      </form>
    </div>
  </div>
</template>

<style scoped>
.cross-banner {
  padding: 10px 12px;
  border-radius: var(--radius-sm);
  background: var(--purple-soft);
  border: 1px solid #d8b4fe;
  color: #581c87;
  font-size: 12.5px;
  margin-bottom: 14px;
}

.cross-banner code {
  font-family: var(--font-mono);
  background: rgba(255, 255, 255, 0.7);
  padding: 1px 4px;
  border-radius: 3px;
}

.archimate-rule-banner {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 8px 11px;
  border-radius: var(--radius-sm);
  background: #f0fdf4;
  border: 1px solid #bbf7d0;
  color: #166534;
  font-size: 12px;
  margin-bottom: 14px;
}

.uml-rule-banner {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 8px 11px;
  border-radius: var(--radius-sm);
  background: #eef2ff;
  border: 1px solid #c7d2fe;
  color: #3730a3;
  font-size: 12px;
  margin-bottom: 14px;
}

.uml-attr-box {
  background: #f8faff;
  border-color: #c7d2fe;
}

.attr-box-title {
  font-size: 11.5px;
  font-weight: 700;
  color: #312e81;
  margin-bottom: 8px;
}

.mono-input {
  font-family: var(--font-mono);
  font-size: 12px;
}

.endpoints-grid {
  display: grid;
  grid-template-columns: 1fr auto 1fr;
  gap: 10px;
  align-items: center;
  margin-bottom: 14px;
}

.endpoint-col {
  display: flex;
  flex-direction: column;
  gap: 6px;
  min-width: 0;
}

.arrow-sep {
  color: var(--text-muted);
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 6px;
  padding-top: 16px;
}

.swap-btn {
  font-size: 11px;
}

.locked-card {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 4px;
  padding: 10px 12px;
  border-radius: var(--radius-md);
  border: 1px solid var(--border);
  background: var(--bg-subtle);
}

.type-pill {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 2px 7px;
  border-radius: 999px;
  border: 1px solid var(--border);
  font-size: 11px;
  font-weight: 700;
}

.alias-code {
  font-family: var(--font-mono);
  font-size: 11px;
  color: var(--text-secondary);
}

.mini-search {
  position: relative;
}

.mini-search-icon {
  position: absolute;
  left: 9px;
  top: 50%;
  transform: translateY(-50%);
  color: var(--text-muted);
  pointer-events: none;
}

.mini-search-input {
  padding-left: 28px;
  padding-top: 6px;
  padding-bottom: 6px;
  font-size: 12.5px;
}

.handle-hint {
  font-size: 12px;
  color: var(--text-secondary);
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  padding: 7px 10px;
  margin-bottom: 12px;
}

.two-col {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
}

.attr-box {
  padding: 10px 12px;
  border-radius: var(--radius-sm);
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  margin-bottom: 14px;
}

.influence-row {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-top: 5px;
}

.preset-pills {
  display: flex;
  gap: 4px;
  flex-shrink: 0;
}

.checkbox-row {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 12.5px;
  cursor: pointer;
}
</style>
