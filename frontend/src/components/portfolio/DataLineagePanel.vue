<script setup lang="ts">
import { computed } from 'vue'
import { AlertTriangle, ArrowRight, Star } from 'lucide-vue-next'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { useWorkspaceStore } from '@/stores/workspace'
import {
  DATA_CONFLICT_LABELS,
  dataLevelOf,
  type DataAccessorRefDto,
  type DataConflictDto,
  type DataObjectPortfolioItemDto,
} from '@/types/models'
import { crudCellTitle, isWriterCell } from '@/utils/dataPortfolio'

/**
 * Tab "Herkunft & Nutzung" of a business/data object: where does the object come from (realization chain), who is the
 * leading system, which applications and processes create, read, change or delete it.
 */
const props = defineProps<{
  item: DataObjectPortfolioItemDto
}>()

const emit = defineEmits<{
  'show-in-model': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const nav = usePortfolioNavigation()

const isBusinessObject = computed(() => dataLevelOf(props.item.elementType) === 'BO')

const conflicts = computed<DataConflictDto[]>(() =>
  (workspace.dataPortfolio?.conflicts ?? []).filter((c) => c.elementId === props.item.elementId),
)

function flagsText(ref: DataAccessorRefDto): string {
  return ref.flags || '·'
}

function accessorTitle(ref: DataAccessorRefDto): string {
  return crudCellTitle({
    rowId: props.item.elementId,
    columnId: ref.elementId,
    effectiveFlags: ref.flags,
    isDerived: ref.isDerived,
    isExplicit: !ref.isDerived,
    relationshipIds: [],
    isSystemOfRecord: ref.isSystemOfRecord,
  })
}

function isWriter(ref: DataAccessorRefDto): boolean {
  return isWriterCell({
    rowId: '',
    columnId: '',
    effectiveFlags: ref.flags,
    isDerived: ref.isDerived,
    isExplicit: !ref.isDerived,
    relationshipIds: [],
    isSystemOfRecord: ref.isSystemOfRecord,
  })
}

function openApplication(id: string) {
  nav.openApplication(id)
}
</script>

<template>
  <div class="lineage">
    <section v-if="conflicts.length > 0" class="card conflict-card" aria-label="Konflikte">
      <h3><AlertTriangle :size="15" /> Konflikte</h3>
      <ul class="conflict-list">
        <li v-for="c in conflicts" :key="`${c.code}-${c.applicationElementId ?? ''}`">
          <strong>{{ DATA_CONFLICT_LABELS[c.code] }}</strong>
          <span>{{ c.message }}</span>
        </li>
      </ul>
    </section>

    <section class="card">
      <h3>Realisierungskette</h3>
      <p class="hint">
        <template v-if="isBusinessObject">Ein Business Object wird durch ein oder mehrere Data Objects realisiert.</template>
        <template v-else>Ein Data Object realisiert ein oder mehrere Business Objects und wird durch Artefakte umgesetzt.</template>
      </p>
      <div class="chain">
        <div class="chain-col">
          <div class="chain-title">Business Objects</div>
          <div v-if="isBusinessObject" class="chain-node self">{{ item.title }}</div>
          <button
            v-for="bo in item.realizedBusinessObjects"
            v-else
            :key="bo.elementId"
            type="button"
            class="chain-node"
            @click="nav.openDataObject(bo.elementId)"
          >
            {{ bo.title }}
          </button>
          <div v-if="!isBusinessObject && item.realizedBusinessObjects.length === 0" class="chain-empty">Keine Zuordnung</div>
        </div>
        <ArrowRight :size="16" class="chain-arrow" />
        <div class="chain-col">
          <div class="chain-title">Data Objects</div>
          <div v-if="!isBusinessObject" class="chain-node self">{{ item.title }}</div>
          <button
            v-for="d in item.realizingDataObjects"
            v-else
            :key="d.elementId"
            type="button"
            class="chain-node"
            @click="nav.openDataObject(d.elementId)"
          >
            {{ d.title }}
          </button>
          <div v-if="isBusinessObject && item.realizingDataObjects.length === 0" class="chain-empty">Noch nicht realisiert</div>
        </div>
        <ArrowRight :size="16" class="chain-arrow" />
        <div class="chain-col">
          <div class="chain-title">Artefakte</div>
          <div v-for="a in item.artifacts" :key="a.elementId" class="chain-node plain">
            {{ a.title }}
            <span v-if="a.nodes.length > 0" class="chain-sub">{{ a.nodes.map((n) => n.title).join(', ') }}</span>
          </div>
          <div v-if="item.artifacts.length === 0" class="chain-empty">Keine Artefakte</div>
        </div>
      </div>
    </section>

    <section class="card">
      <h3>Führendes System</h3>
      <div v-if="item.systemOfRecordTitle" class="sor-row">
        <Star :size="14" />
        <strong>{{ item.systemOfRecordTitle }}</strong>
        <span class="muted">{{ item.systemOfRecordIsExplicit ? 'explizit festgelegt' : 'aus den Zugriffen abgeleitet' }}</span>
        <button
          v-if="item.systemOfRecordElementId"
          type="button"
          class="link-btn"
          @click="openApplication(item.systemOfRecordElementId)"
        >
          Applikation öffnen
        </button>
      </div>
      <p v-else class="muted">
        Es ist kein führendes System bekannt. Lege es im Reiter «Compliance &amp; Lifecycle» fest oder markiere einen
        Zugriff als führende Quelle.
      </p>
    </section>

    <div class="two-col">
      <section class="card">
        <h3>Applikationen ({{ item.applications.length }})</h3>
        <table v-if="item.applications.length > 0" class="acc-table">
          <thead>
            <tr><th>Applikation</th><th>CRUD</th></tr>
          </thead>
          <tbody>
            <tr v-for="a in item.applications" :key="a.elementId">
              <td>
                <button type="button" class="link-btn" @click="openApplication(a.elementId)">{{ a.title }}</button>
                <Star v-if="a.isSystemOfRecord" :size="11" class="sor-star" aria-label="Führende Quelle" />
                <div class="sub">{{ a.packagePath }}</div>
              </td>
              <td>
                <span class="flags" :class="{ writer: isWriter(a), derived: a.isDerived }" :title="accessorTitle(a)">{{ flagsText(a) }}</span>
              </td>
            </tr>
          </tbody>
        </table>
        <p v-else class="muted">Keine Applikation greift auf dieses Objekt zu.</p>
      </section>

      <section class="card">
        <h3>Prozesse und Funktionen ({{ item.processes.length }})</h3>
        <table v-if="item.processes.length > 0" class="acc-table">
          <thead>
            <tr><th>Prozess</th><th>CRUD</th></tr>
          </thead>
          <tbody>
            <tr v-for="p in item.processes" :key="p.elementId">
              <td>
                <button type="button" class="link-btn" @click="workspace.selectElement(p.elementId, null)">{{ p.title }}</button>
                <div class="sub">{{ p.packagePath }}</div>
              </td>
              <td>
                <span class="flags" :class="{ writer: isWriter(p), derived: p.isDerived }" :title="accessorTitle(p)">{{ flagsText(p) }}</span>
              </td>
            </tr>
          </tbody>
        </table>
        <p v-else class="muted">Kein Prozess verwendet dieses Objekt.</p>
      </section>
    </div>

    <div class="footer-actions">
      <button type="button" class="btn btn-secondary btn-sm" @click="emit('show-in-model', item.elementId)">Im Modell zeigen</button>
    </div>
  </div>
</template>

<style scoped>
.lineage {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.card {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  padding: 14px 16px;
}

.card h3 {
  display: flex;
  align-items: center;
  gap: 6px;
  margin: 0 0 8px;
  font-size: 13px;
  font-weight: 700;
  color: var(--text-primary);
}

.conflict-card {
  background: #fff7f6;
  border-color: #e3a19d;
}

.conflict-card h3 {
  color: #8f2622;
}

.conflict-list {
  margin: 0;
  padding-left: 18px;
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 12.5px;
}

.conflict-list li span {
  display: block;
  color: var(--text-secondary);
}

.hint,
.muted {
  margin: 0 0 8px;
  font-size: 12.5px;
  color: var(--text-secondary);
}

.chain {
  display: flex;
  align-items: flex-start;
  gap: 12px;
  flex-wrap: wrap;
}

.chain-col {
  display: flex;
  flex-direction: column;
  gap: 6px;
  min-width: 170px;
  flex: 1;
}

.chain-title {
  font-size: 11px;
  font-weight: 700;
  text-transform: none;
  color: var(--text-tertiary);
}

.chain-node {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  padding: 7px 10px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--bg-elevated);
  font: inherit;
  font-size: 12.5px;
  font-weight: 600;
  color: var(--text-primary);
  text-align: left;
  cursor: pointer;
}

button.chain-node:hover {
  border-color: var(--accent);
  color: var(--accent);
}

.chain-node.self {
  background: var(--accent-soft);
  border-color: var(--accent);
  color: var(--accent);
  cursor: default;
}

.chain-node.plain {
  cursor: default;
}

.chain-sub {
  font-size: 11px;
  font-weight: 400;
  color: var(--text-tertiary);
}

.chain-empty {
  font-size: 12px;
  color: var(--text-tertiary);
  padding: 6px 2px;
}

.chain-arrow {
  align-self: center;
  color: var(--text-tertiary);
}

.sor-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  font-size: 13px;
  color: #7d4c0c;
}

.two-col {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(320px, 1fr));
  gap: 14px;
}

.acc-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12.5px;
}

.acc-table th {
  text-align: left;
  font-weight: 600;
  color: var(--text-secondary);
  padding: 4px 6px;
  border-bottom: 1px solid var(--border);
}

.acc-table td {
  padding: 6px;
  border-bottom: 1px solid var(--border);
  vertical-align: top;
}

.acc-table .sub {
  font-size: 11px;
  color: var(--text-tertiary);
}

.sor-star {
  margin-left: 4px;
  color: #b7791f;
  vertical-align: middle;
}

.flags {
  display: inline-block;
  min-width: 28px;
  text-align: center;
  padding: 1px 7px;
  border-radius: 5px;
  background: #e3effa;
  color: #1d4f82;
  font-weight: 700;
}

.flags.writer {
  background: #fff3db;
  color: #7d4c0c;
}

.flags.derived {
  font-style: italic;
  font-weight: 500;
}

.link-btn {
  border: none;
  background: transparent;
  padding: 0;
  font: inherit;
  font-weight: 600;
  color: var(--accent);
  cursor: pointer;
  text-align: left;
}

.link-btn:hover {
  text-decoration: underline;
}

.footer-actions {
  display: flex;
  gap: 8px;
}
</style>
