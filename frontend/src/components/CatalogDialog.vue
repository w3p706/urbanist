<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { api, type CatalogItem, type PublicationState } from '@/services/api'
import { useWorkspaceStore } from '@/stores/workspace'
import PublicPortfolioProfile from './PublicPortfolioProfile.vue'
import {
  ALL_DATA_CLASSIFICATIONS,
  ALL_DATA_GRANULARITIES,
  CAPABILITY_DIFFERENTIATION_LABELS,
  CAPABILITY_DOMAIN_ROLE_LABELS,
  DATA_CLASSIFICATION_LABELS,
  DATA_GRANULARITY_LABELS,
  isDataElementType,
  publicStandardLabels,
  publicStrategyLabels,
  type CapabilityDifferentiation,
  type CapabilityDomainRole,
  type PublicPortfolio,
  type ModelElementDto,
} from '@/types/models'
const props = defineProps<{ mode: 'catalog' | 'publication'; projectId: string; source: ModelElementDto | null; placeInView?: boolean }>()
const emit = defineEmits<{ close: [] }>()
const workspace = useWorkspaceStore()
const dialog = ref<HTMLDialogElement>()
const source = props.source
const categories: Record<string, string> = { Glossary: 'Glossarbegriff', Standard: 'Standard', CoreSystem: 'Kernsystem', Service: 'Service', Data: 'Datenobjekt',
  Capability: 'Capability', ValueStream: 'Wertstrom', ValueStreamStage: 'Wertstromstufe', Goal: 'Ziel', Outcome: 'Outcome' }
const items = ref<CatalogItem[]>([])
const state = ref<PublicationState>()
const search = ref('')
const filter = ref('')
const publisher = ref('')
const application = source?.elementType === 'ArchiMate_ApplicationComponent'
const capability = source?.elementType === 'ArchiMate_Capability'
const dataObject = isDataElementType(source?.elementType)
const category = ref(capability ? 'Capability' : dataObject ? 'Data' : 'Service')
const title = ref(source?.title ?? '')
const alias = ref(source?.alias ?? '')
const description = ref(source?.description ?? '')
const capItem = capability && source ? workspace.getCapabilityItemForElement(source.id) : null
const profile = ref<PublicPortfolio>({
  owner: source?.ownerDisplayName ?? workspace.portfolioItems.find(i => i.elementId === source?.id)?.owner,
  standardStatus: null,
  strategicRecommendation: null,
  capabilityDomainRole: capItem?.domainRole ?? capItem?.effectiveDomainRole ?? null,
  capabilityDifferentiation: capItem?.differentiation ?? null,
  capabilityStrategicImportance: capItem?.strategicImportance ?? null,
  dataClassification: dataObject ? source?.dataGovernance?.classification ?? null : null,
  dataContainsPersonalData: dataObject ? source?.dataGovernance?.containsPersonalData ?? null : null,
  dataGranularity: dataObject ? source?.dataGovernance?.granularity ?? null : null,
})
const error = ref('')
const message = ref('')
const busy = ref(false)
const packages = computed(() => workspace.packages.filter(p => workspace.canEditPackage(p.id)))
const packageId = ref(packages.value[0]?.id ?? '')
const inView = ref(!!props.placeInView)
const publishers = computed(() => [...new Set(items.value.map(i => i.publisher))].sort())
const results = computed(() => items.value.filter(i => (!filter.value || filter.value === i.category)
  && (!publisher.value || i.publisher === publisher.value)
  && (i.title + ' ' + i.alias).toLocaleLowerCase().includes(search.value.trim().toLocaleLowerCase())))
async function run(operation: () => Promise<void>) {
  if (busy.value) return
  busy.value = true
  message.value = error.value = ''
  try { await operation() }
  catch (err) { error.value = err instanceof Error ? err.message : 'Katalog konnte nicht geladen werden.' }
  finally { busy.value = false }
}
async function refresh() {
  if (props.mode === 'catalog') items.value = await api.catalog(props.projectId)
  else if (source && !source.catalogReference) {
    state.value = await api.publication(props.projectId, source.id)
    if (state.value) category.value = state.value.category
  }
}
onMounted(() => {
  dialog.value?.showModal()
  void run(async () => {
    await refresh()
    if (state.value) {
      const {
        owner,
        standardStatus,
        strategicRecommendation,
        capabilityDomainRole,
        capabilityDifferentiation,
        capabilityStrategicImportance,
        dataClassification,
        dataContainsPersonalData,
        dataGranularity,
      } = state.value.current
      profile.value = {
        owner,
        standardStatus: standardStatus ?? null,
        strategicRecommendation: strategicRecommendation ?? null,
        capabilityDomainRole: (capabilityDomainRole as CapabilityDomainRole | null | undefined) ?? null,
        capabilityDifferentiation: (capabilityDifferentiation as CapabilityDifferentiation | null | undefined) ?? null,
        capabilityStrategicImportance: capabilityStrategicImportance ?? null,
        dataClassification: dataClassification ?? null,
        dataContainsPersonalData: dataContainsPersonalData ?? null,
        dataGranularity: dataGranularity ?? null,
      }
      title.value = state.value.current.title
      alias.value = state.value.current.alias
      description.value = state.value.current.description
    }
  })
})
watch(() => workspace.catalogRevision, () => {
  if (props.mode === 'catalog') void run(refresh)
  else if (state.value) void run(reloadUsage)
})
async function publish() {
  if (!source) return
  await api.publish(props.projectId, source.id, {
    ...(application ? { owner: profile.value.owner, standardStatus: profile.value.standardStatus, strategicRecommendation: profile.value.strategicRecommendation } : {}),
    ...(capability ? {
      owner: profile.value.owner,
      capabilityDomainRole: profile.value.capabilityDomainRole ?? null,
      capabilityDifferentiation: profile.value.capabilityDifferentiation ?? null,
      capabilityStrategicImportance: profile.value.capabilityStrategicImportance ?? null,
    } : {}),
    ...(dataObject ? {
      dataClassification: profile.value.dataClassification ?? null,
      dataContainsPersonalData: profile.value.dataContainsPersonalData ?? null,
      dataGranularity: profile.value.dataGranularity ?? null,
    } : {}),
    title: title.value,
    alias: alias.value,
    description: description.value,
    category: category.value,
    expectedVersion: state.value?.version ?? 0,
  })
  await refresh()
  message.value = 'Öffentlicher Stand gespeichert.'
}
async function adopt(item: CatalogItem) {
  await workspace.adoptCatalogReference(item.id, packageId.value, inView.value)
  emit('close')
}
async function reloadUsage() {
  if (!source) return
  const updated = await api.publication(props.projectId, source.id)
  if (state.value && updated && state.value.version === updated.version) {
    state.value = updated
  } else {
    message.value = 'Der Stand der Veröffentlichung hat sich geändert. Bitte die Veröffentlichung erneut öffnen.'
  }
}
async function retire(withdraw: boolean) {
  if (!source || !window.confirm(withdraw ? 'Veröffentlichung zurücknehmen?' : 'Veröffentlichung als auslaufend markieren?')) return
  await api.retirePublication(props.projectId, source.id, withdraw)
  await refresh()
}
async function release() {
  if (!source || !window.confirm('Referenz aus diesem Workspace lösen?')) return
  await api.releaseReference(props.projectId, source.id)
  workspace.removeCatalogReference(source.id)
  emit('close')
}
</script>
<template>
  <dialog ref="dialog" aria-labelledby="catalog-title" @close="emit('close')">
    <header><h2 id="catalog-title">{{ mode === 'catalog' ? 'Mandantenkatalog' : source?.catalogReference ? 'Katalogreferenz' : 'Veröffentlichung' }}</h2>
      <button class="btn btn-secondary" @click="emit('close')">Schliessen</button></header>
    <p v-if="error" role="alert">{{ error }} <button class="btn btn-secondary" @click="run(refresh)">Neu laden</button></p>
    <p v-if="message" role="status">{{ message }}</p>
    <fieldset :disabled="busy">
      <template v-if="mode === 'catalog'">
        <label>Suche nach Name oder Alias<input v-model="search" type="search" /></label>
        <div class="row"><label>Kategorie<select v-model="filter"><option value="">Alle Kategorien</option><option v-for="(name, key) in categories" :key="key" :value="key">{{ name }}</option></select></label>
        <label>Herausgeber<select v-model="publisher"><option value="">Alle Workspaces</option><option v-for="name in publishers" :key="name">{{ name }}</option></select></label></div>
        <label v-if="packages.length">Ziel-Package<select v-model="packageId"><option v-for="p in packages" :key="p.id" :value="p.id">{{ p.name }}</option></select></label>
        <label v-if="packages.length && workspace.canEditActiveViewContent"><span><input v-model="inView" type="checkbox" /> In der aktiven View platzieren</span></label>
        <p v-if="!results.length && !busy">Keine Veröffentlichungen gefunden.</p>
        <article v-for="i in results" :key="i.id"><strong>{{ i.title }}</strong> <span v-if="i.alias">({{ i.alias }})</span>
          <small>{{ categories[i.category] }} · {{ i.publisher }} · Version {{ i.version }} {{ i.deprecated ? '· Auslaufend' : '' }}</small>
          <PublicPortfolioProfile
            v-if="i.elementType === 'ArchiMate_ApplicationComponent' || i.elementType === 'ArchiMate_Capability' || isDataElementType(i.elementType)"
            :profile="i"
            :purpose="i.description"
            :kind="i.elementType === 'ArchiMate_Capability' ? 'capability' : isDataElementType(i.elementType) ? 'data' : 'application'"
          />
          <p v-else>{{ i.description }}</p><button v-if="packages.length && !i.deprecated && !i.isSourceWorkspace" class="btn btn-secondary" @click="run(() => adopt(i))">Als Referenz verwenden</button></article>
      </template>
      <template v-else-if="props.source?.catalogReference"><strong>{{ props.source.title }}</strong>
        <PublicPortfolioProfile
          v-if="application || capability || dataObject"
          :profile="props.source.catalogReference"
          :purpose="props.source.description"
          :kind="capability ? 'capability' : dataObject ? 'data' : 'application'"
        />
        <p>{{ props.source.catalogReference.publisher }} · Version {{ props.source.catalogReference.version }}</p>
        <button class="btn btn-secondary" @click="run(release)">Referenz lösen</button>
      </template>
      <form v-else-if="source" @submit.prevent="run(publish)">
        <article v-if="state"><strong>Bisher veröffentlicht · Version {{ state.version }} {{ state.deprecated ? '· Auslaufend' : '' }}</strong>
          <p>{{ state.current.title }} {{ state.current.alias }}</p><p>{{ state.current.description }}</p>
          <small>Verwendende Workspaces: {{ state.workspaceCount }} </small>
          <div v-for="w in state.visibleWorkspaces" :key="w.name">{{ w.name }}
            <a v-for="v in w.views" :key="v.shortCode" :href="`/v/${v.shortCode}`">{{ v.name }}</a>
          </div></article>
        <button v-if="state && !state.deprecated" class="btn btn-secondary" type="button"
          @click="title = source.title; alias = source.alias; description = source.description">Aktuellen Quellstand vorschlagen</button>
        <label>Kategorie<select v-model="category" :disabled="!!state"><option v-for="(name,key) in categories" :key="key" :value="key">{{ name }}</option></select></label>
        <label>Öffentlicher Name<input v-model.trim="title" maxlength="300" required /></label>
        <label>Öffentlicher Alias<input v-model.trim="alias" maxlength="150" /></label>
        <label>{{ application ? 'Öffentlicher Zweck' : 'Öffentliche Beschreibung' }}<textarea v-model.trim="description" rows="4" /></label>
        <template v-if="application">
          <label>Öffentlich verantwortlicher Owner<input v-model.trim="profile.owner" maxlength="300" /></label>
          <label>Standardstatus<select v-model="profile.standardStatus"><option :value="null">Noch nicht bewertet</option>
            <option v-for="(label, key) in publicStandardLabels" :key="key" :value="key">{{ label }}</option></select></label>
          <label>Strategische Empfehlung<select v-model="profile.strategicRecommendation"><option :value="null">Noch nicht bewertet</option>
            <option v-for="(label, key) in publicStrategyLabels" :key="key" :value="key">{{ label }}</option></select></label>
          <p>Mit der Veröffentlichung bestätigst du die angezeigte Handlungsempfehlung.</p>
        </template>
        <template v-else-if="capability">
          <label>Öffentlich verantwortlicher Owner<input v-model.trim="profile.owner" maxlength="300" /></label>
          <div class="row">
            <label>Domänengruppe<select v-model="profile.capabilityDomainRole"><option :value="null">Nicht zugewiesen</option>
              <option v-for="(label, key) in CAPABILITY_DOMAIN_ROLE_LABELS" :key="key" :value="key">{{ label }}</option></select></label>
            <label>Differenzierung<select v-model="profile.capabilityDifferentiation"><option :value="null">Nicht klassifiziert</option>
              <option v-for="(label, key) in CAPABILITY_DIFFERENTIATION_LABELS" :key="key" :value="key">{{ label }}</option></select></label>
          </div>
          <label>Strategische Wichtigkeit (1–5)<select v-model="profile.capabilityStrategicImportance"><option :value="null">Offen</option>
            <option v-for="n in [1,2,3,4,5]" :key="n" :value="n">{{ n }}</option></select></label>
          <p>Shared Core: Abteilungs-Workspaces können diese Unternehmens-Capability referenzieren und eigene Applikationen sowie Prozesse zuordnen.</p>
        </template>
        <template v-else-if="dataObject">
          <div class="row">
            <label>Klassifikation<select v-model="profile.dataClassification"><option :value="null">Offen</option>
              <option v-for="c in ALL_DATA_CLASSIFICATIONS" :key="c" :value="c">{{ DATA_CLASSIFICATION_LABELS[c] }}</option></select></label>
            <label>Granularität<select v-model="profile.dataGranularity"><option :value="null">Offen</option>
              <option v-for="g in ALL_DATA_GRANULARITIES" :key="g" :value="g">{{ DATA_GRANULARITY_LABELS[g] }}</option></select></label>
          </div>
          <label>Enthält Personendaten<select v-model="profile.dataContainsPersonalData"><option :value="null">Offen</option>
            <option :value="true">Ja</option><option :value="false">Nein</option></select></label>
          <p>Abteilungs-Workspaces übernehmen diese Angaben als Referenz. Aufbewahrung, Rechtsgrundlage und Schutzbedarf pflegen sie lokal nicht, sondern du als Herausgeber im Quell-Workspace.</p>
        </template>
        <p>Für Mitglieder dieses Mandanten sichtbar · {{ workspace.project?.name }} · {{ source.elementType }}</p>
        <button v-if="!state?.deprecated" class="btn btn-primary" type="submit">Im Mandantenkatalog veröffentlichen</button>
        <button v-if="state && !state.deprecated" class="btn btn-secondary" type="button" @click="run(() => retire(false))">Als auslaufend markieren</button>
        <button v-if="state && !state.workspaceCount" class="btn btn-secondary" type="button" @click="run(() => retire(true))">Veröffentlichung zurücknehmen</button>
      </form>
    </fieldset>
  </dialog>
</template>
<style scoped>
dialog { width: min(38rem, 94vw); max-height: 85vh; background: var(--bg-panel, white); color: var(--text-primary); border: 1px solid var(--border); border-radius: 12px; padding: 1.25rem; }
dialog::backdrop { background: rgb(0 0 0 / 35%); }
header,.row { display: flex; align-items: center; justify-content: space-between; gap: .75rem; }
h2 { margin: 0; } fieldset { border: 0; padding: 0; min-width: 0; }
label,small { display: block; margin: .7rem 0; } label { flex: 1; }
input:not([type=checkbox]),textarea,select { display: block; width: 100%; padding: .45rem; font: inherit; }
article { padding: .8rem 0; border-top: 1px solid var(--border); } p { white-space: pre-wrap; }
</style>
