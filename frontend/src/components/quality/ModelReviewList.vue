<script setup lang="ts">
import { computed, onMounted, ref, toRef } from 'vue'
import { AlertCircle, Calendar, CheckCircle2, Search } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { ELEMENT_TYPE_META } from '@/types/models'

/**
 * List of model reviews (last confirmed check per element) as tab "Reviews" of the area "Qualität" (REQ-IA-03 BN-40).
 * Extracted from the former sub list "Modellreviews" of the portfolio data stewardship.
 */
const emit = defineEmits<{
  'select-element': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

// BN-13: filter and search text survive switching areas.
const state = workspace.areaState.quality.reviews
const searchQuery = toRef(state, 'searchQuery')
const reviewTypeFilter = toRef(state, 'typeFilter')
const onlyMissing = toRef(state, 'onlyMissing')

const reviewingIds = ref<Record<string, boolean>>({})
const editingReviewElementId = ref<string | null>(null)
const editingReviewDate = ref('')

onMounted(async () => {
  try {
    await workspace.ensurePortfolioLoaded()
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Reviews konnten nicht geladen werden.')
  }
})

function matchesDepartmentFilter(packageId: string): boolean {
  const deptFilter = workspace.departmentFilter
  if (deptFilter === 'all') return true
  const owner = workspace.getEffectivePackageOwner(packageId)
  if (deptFilter === 'mine') {
    return !owner.teamId || workspace.editableTeamIdSet.has(owner.teamId)
  }
  return owner.teamId === deptFilter
}

const availableReviewElementTypes = computed(() => {
  const set = new Set(workspace.portfolioModelReviews.map((r) => r.elementType))
  return Array.from(set).sort((a, b) =>
    (ELEMENT_TYPE_META[a]?.label ?? a).localeCompare(ELEMENT_TYPE_META[b]?.label ?? b),
  )
})

const filteredReviews = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  return workspace.portfolioModelReviews.filter((rev) => {
    if (!matchesDepartmentFilter(rev.packageId)) return false
    if (onlyMissing.value && rev.lastReviewedAt) return false
    if (reviewTypeFilter.value !== 'all' && rev.elementType !== reviewTypeFilter.value) return false
    if (q) {
      const hay = [
        rev.title,
        rev.alias,
        rev.packagePath,
        ELEMENT_TYPE_META[rev.elementType]?.label ?? rev.elementType,
      ]
        .join(' ')
        .toLowerCase()
      if (!hay.includes(q)) return false
    }
    return true
  })
})

async function markReviewed(elementId: string) {
  if (reviewingIds.value[elementId]) return
  reviewingIds.value = { ...reviewingIds.value, [elementId]: true }
  try {
    await workspace.confirmElementReview(elementId, {})
    toast.success('Element als geprüft markiert.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Review konnte nicht gespeichert werden.')
  } finally {
    reviewingIds.value = { ...reviewingIds.value, [elementId]: false }
  }
}

function startEditReviewDate(elementId: string, currentDate: string | null | undefined) {
  editingReviewElementId.value = elementId
  editingReviewDate.value = currentDate ?? ''
}

async function saveEditedReviewDate(elementId: string) {
  if (reviewingIds.value[elementId]) return
  reviewingIds.value = { ...reviewingIds.value, [elementId]: true }
  try {
    await workspace.patchElementReview(elementId, {
      lastReviewedAt: editingReviewDate.value.trim() || null,
    })
    editingReviewElementId.value = null
    toast.success('Prüfdatum gespeichert.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Prüfdatum konnte nicht gespeichert werden.')
  } finally {
    reviewingIds.value = { ...reviewingIds.value, [elementId]: false }
  }
}

function formatDateTimeShort(iso: string): string {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return iso
  return d.toLocaleDateString('de-CH', { year: 'numeric', month: '2-digit', day: '2-digit' })
}
</script>

<template>
  <section class="review-list" aria-label="Reviews">
    <div class="controls-bar">
      <div class="search-box">
        <Search :size="13" class="search-icon" />
        <input
          v-model="searchQuery"
          type="text"
          class="search-input"
          aria-label="Modellelemente suchen"
          placeholder="Modellelemente suchen …"
        />
      </div>

      <select v-model="reviewTypeFilter" class="ctrl-select" aria-label="Nach Elementtyp filtern">
        <option value="all">Alle Elementtypen</option>
        <option v-for="t in availableReviewElementTypes" :key="t" :value="t">
          {{ ELEMENT_TYPE_META[t]?.label || t }}
        </option>
      </select>

      <button
        type="button"
        class="missing-toggle-btn"
        :class="{ active: onlyMissing }"
        :aria-pressed="onlyMissing"
        @click="onlyMissing = !onlyMissing"
      >
        <AlertCircle :size="13" />
        Nicht geprüft
        <span class="missing-badge">{{ workspace.portfolioSummary.unreviewedModelElementsCount ?? 0 }}</span>
      </button>
    </div>

  <div class="table-card">
        <div v-if="filteredReviews.length === 0" class="table-empty">
          Keine Modellelemente entsprechen den aktuellen Filterkriterien.
        </div>
        <div v-else class="table-scroll">
          <table class="data-table">
            <thead>
              <tr>
                <th>Modellelement</th>
                <th>Elementtyp</th>
                <th>Letztes Review</th>
                <th>Letzte Bearbeitung</th>
                <th class="col-actions">Aktionen</th>
              </tr>
            </thead>
            <tbody>
              <tr
                v-for="rev in filteredReviews"
                :key="rev.elementId"
                :class="{ selected: rev.elementId === workspace.selectedElementId }"
                @click="emit('select-element', rev.elementId)"
              >
                <td>
                  <div class="name-cell">
                    <strong>{{ rev.title }}</strong>
                    <span class="sub-line">{{ rev.packagePath || '–' }}</span>
                  </div>
                </td>
                <td>
                  <span class="type-pill">
                    {{ ELEMENT_TYPE_META[rev.elementType]?.label || rev.elementType }}
                  </span>
                </td>
                <td @click.stop>
                  <div v-if="editingReviewElementId === rev.elementId" class="inline-date-edit">
                    <input v-model="editingReviewDate" type="date" class="form-input date-input-xs" />
                    <button
                      type="button"
                      class="btn btn-xs btn-primary"
                      :disabled="reviewingIds[rev.elementId]"
                      @click="saveEditedReviewDate(rev.elementId)"
                    >
                      OK
                    </button>
                    <button
                      type="button"
                      class="btn btn-xs btn-ghost"
                      @click="editingReviewElementId = null"
                    >
                      Abbrechen
                    </button>
                  </div>
                  <div v-else class="meta-stack">
                    <span v-if="rev.lastReviewedAt" class="status-pill status-ok">
                      {{ rev.lastReviewedAt }}
                    </span>
                    <span v-else class="status-pill status-muted">Nicht geprüft</span>
                    <span v-if="rev.lastReviewedByDisplayName" class="sub-line">
                      {{ rev.lastReviewedByDisplayName }}
                    </span>
                  </div>
                </td>
                <td>
                  <span class="sub-line">{{ formatDateTimeShort(rev.updatedAt) }}</span>
                </td>
                <td class="col-actions" @click.stop>
                  <div class="action-row">
                    <button
                      v-if="rev.canEdit"
                      type="button"
                      class="btn btn-xs btn-secondary"
                      :disabled="reviewingIds[rev.elementId]"
                      @click="markReviewed(rev.elementId)"
                    >
                      <CheckCircle2 :size="12" /> Als geprüft markieren
                    </button>
                    <button
                      v-if="rev.canEdit"
                      type="button"
                      class="icon-btn"
                      title="Prüfdatum manuell setzen oder leeren"
                      @click="startEditReviewDate(rev.elementId, rev.lastReviewedAt)"
                    >
                      <Calendar :size="13" />
                    </button>
                  </div>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
  </section>
</template>

<style scoped>
.review-list {
  display: flex;
  flex-direction: column;
  gap: 12px;
  flex: 1;
  min-height: 0;
  overflow: hidden;
}

.missing-toggle-btn {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 6px 12px;
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  background: var(--bg-surface);
  color: var(--text-primary);
  font-size: 12.5px;
  font-weight: 600;
  cursor: pointer;
}

.missing-toggle-btn.active {
  border-color: #d97706;
  background: #fffbeb;
  color: #92400e;
}

.missing-badge {
  padding: 1px 6px;
  border-radius: 999px;
  background: #fef3c7;
  color: #92400e;
  font-size: 11px;
  font-weight: 700;
}

.controls-bar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 10px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 9px;
  padding: 8px 12px;
}

.search-box {
  position: relative;
  display: flex;
  align-items: center;
  flex: 1 1 220px;
  max-width: 340px;
}

.search-icon {
  position: absolute;
  left: 9px;
  color: var(--text-muted);
  pointer-events: none;
}

.search-input {
  width: 100%;
  padding: 5px 10px 5px 28px;
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  font-size: 12px;
  background: var(--bg-surface);
  color: var(--text-primary);
}

.ctrl-select {
  padding: 5px 8px;
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  font-size: 12px;
  background: var(--bg-surface);
  color: var(--text-primary);
}

.table-card {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 10px;
  overflow: hidden;
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.table-empty {
  padding: 28px;
  text-align: center;
  color: var(--text-muted);
  font-size: 13px;
}

.table-scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.data-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12.5px;
}

.data-table th,
.data-table td {
  padding: 9px 11px;
  border-bottom: 1px solid var(--border);
  text-align: left;
  vertical-align: middle;
}

.data-table th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--bg-subtle);
  font-weight: 600;
  color: var(--text-secondary);
  white-space: nowrap;
}

.data-table tbody tr {
  cursor: pointer;
}

.data-table tbody tr:hover {
  background: #f8fafc;
}

.data-table tbody tr.selected {
  background: #f0f9ff;
}

.name-cell,
.meta-stack,
.links-stack {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.sub-line {
  font-size: 11px;
  color: var(--text-muted);
}

.status-pill {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 8px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 600;
  width: fit-content;
  white-space: nowrap;
}

.status-ok {
  background: #dcfce7;
  color: #166534;
}

.status-muted {
  background: var(--bg-subtle);
  color: var(--text-muted);
}

.type-pill {
  font-size: 11px;
  padding: 2px 7px;
  border-radius: 5px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  color: var(--text-secondary);
  white-space: nowrap;
}

.col-actions {
  white-space: nowrap;
  width: 1%;
}

.action-row {
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.inline-date-edit {
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.date-input-xs {
  padding: 3px 6px;
  font-size: 11.5px;
  width: 130px;
}
</style>
