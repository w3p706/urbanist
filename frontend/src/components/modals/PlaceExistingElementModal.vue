<script setup lang="ts">
import { computed, ref } from 'vue'
import { X, Search, MapPin, Check, FolderTree } from 'lucide-vue-next'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import {
  ARCHIMATE_LAYER_META,
  ARCHIMATE_LAYER_ORDER,
  type ArchiMateLayer,
} from '@/data/archimate32'
import {
  ELEMENT_TYPE_META,
  UML_CATEGORY_META,
  UML_CATEGORY_ORDER,
  getElementPalette,
  type ModelElementDto,
  type UmlCategory,
} from '@/types/models'

const emit = defineEmits<{ close: [] }>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const searchQuery = ref('')
const filterModelRootId = ref('')
const filterGroup = ref<'' | `archi:${ArchiMateLayer}` | `uml:${UmlCategory}`>('')
const filterNotation = ref<'ALL' | 'ArchiMate' | 'UML'>('ALL')
const placingId = ref<string | null>(null)
const errorMsg = ref('')

const placedElementIds = computed(() => {
  const set = new Set<string>()
  if (workspace.activeView) {
    for (const node of workspace.activeView.nodes) {
      set.add(node.elementId)
    }
  }
  return set
})

const filteredElements = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  return workspace.viewpointElements
    .filter((el) => {
      const meta = ELEMENT_TYPE_META[el.elementType]
      if (!workspace.activeViewpoint && filterNotation.value !== 'ALL' && meta.notation !== filterNotation.value) {
        return false
      }
      if (filterGroup.value) {
        if (filterGroup.value.startsWith('archi:')) {
          const layer = filterGroup.value.slice('archi:'.length)
          if (meta.layer !== layer) return false
        } else if (filterGroup.value.startsWith('uml:')) {
          const cat = filterGroup.value.slice('uml:'.length)
          if (meta.umlCategory !== cat) return false
        }
      }
      if (filterModelRootId.value) {
        const pkg = workspace.packageById.get(el.packageId)
        if (!pkg || pkg.modelRootId !== filterModelRootId.value) {
          return false
        }
      }
      if (!q) return true
      const path = workspace.getPackagePathLabel(el.packageId).toLowerCase()
      const typeLabel = meta.label.toLowerCase()
      return (
        el.title.toLowerCase().includes(q) ||
        (el.alias && el.alias.toLowerCase().includes(q)) ||
        (el.stereotype && el.stereotype.toLowerCase().includes(q)) ||
        path.includes(q) ||
        typeLabel.includes(q)
      )
    })
    .sort((a, b) => a.title.localeCompare(b.title))
})

async function placeElement(el: ModelElementDto) {
  placingId.value = el.id
  errorMsg.value = ''
  try {
    const res = await workspace.placeExistingElementInActiveView(el.id)
    const edgeCount = res.addedEdges?.length ?? 0
    if (edgeCount > 0) {
      toast.success(
        `„${el.title}“ platziert (${edgeCount} bestehende Beziehung${edgeCount === 1 ? '' : 'en'} automatisch verbunden).`,
      )
    } else {
      toast.success(`„${el.title}“ in der aktuellen View platziert.`)
    }
    emit('close')
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : 'Element konnte nicht platziert werden.'
  } finally {
    placingId.value = null
  }
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('close')">
    <div class="modal-card modal-lg">
      <div class="modal-header">
        <h3 class="modal-title">
          <MapPin :size="18" />
          Vorhandenes Element in View platzieren
        </h3>
        <button class="icon-btn" type="button" @click="emit('close')">
          <X :size="17" />
        </button>
      </div>

      <div class="modal-body">
        <div v-if="errorMsg" class="alert-error">{{ errorMsg }}</div>

        <div class="search-controls">
          <div class="search-box">
            <Search :size="15" class="search-icon" />
            <input
              v-model="searchQuery"
              type="text"
              class="form-input search-input"
              placeholder="Nach Titel oder Alias suchen (z. B. Gasportfoliomanagement oder GPM) …"
              autofocus
            />
          </div>

          <div class="filter-row">
            <select v-model="filterModelRootId" class="form-select filter-select">
              <option value="">Alle Modelle ({{ workspace.modelRoots.length }})</option>
              <option v-for="root in workspace.modelRoots" :key="root.id" :value="root.id">
                {{ root.name }} ({{ root.notation }})
              </option>
            </select>

            <select v-model="filterGroup" class="form-select filter-select">
              <option value="">Alle Layer / UML-Kategorien</option>
              <optgroup v-if="filterNotation !== 'UML'" label="ArchiMate-Layer">
                <option v-for="layer in ARCHIMATE_LAYER_ORDER" :key="`a-${layer}`" :value="`archi:${layer}`">
                  {{ ARCHIMATE_LAYER_META[layer].label }}
                </option>
              </optgroup>
              <optgroup v-if="filterNotation !== 'ArchiMate'" label="UML-Kategorien">
                <option v-for="cat in UML_CATEGORY_ORDER" :key="`u-${cat}`" :value="`uml:${cat}`">
                  {{ UML_CATEGORY_META[cat].label }}
                </option>
              </optgroup>
            </select>

            <div v-if="!workspace.activeViewpoint" class="notation-pills">
              <button
                type="button"
                class="pill-btn"
                :class="{ active: filterNotation === 'ALL' }"
                @click="filterNotation = 'ALL'"
              >
                Alle
              </button>
              <button
                type="button"
                class="pill-btn"
                :class="{ active: filterNotation === 'ArchiMate' }"
                @click="filterNotation = 'ArchiMate'"
              >
                ArchiMate
              </button>
              <button
                type="button"
                class="pill-btn"
                :class="{ active: filterNotation === 'UML' }"
                @click="filterNotation = 'UML'"
              >
                UML
              </button>
            </div>
          </div>
        </div>

        <div class="results-meta">
          <span>{{ filteredElements.length }} Element(e) gefunden</span>
          <span class="form-hint">
            Bestehende Beziehungen zu bereits sichtbaren Elementen werden automatisch in der View ergänzt.
          </span>
        </div>

        <div v-if="filteredElements.length === 0" class="empty-list">
          Keine passenden Elemente im Workspace gefunden.
        </div>

        <div v-else class="element-list">
          <div
            v-for="el in filteredElements"
            :key="el.id"
            class="element-row"
            :class="{ placed: placedElementIds.has(el.id) }"
          >
            <div class="element-info">
              <div class="element-headline">
                <span
                  class="badge"
                  :style="{
                    background: getElementPalette(el.elementType).header,
                    color: getElementPalette(el.elementType).text,
                    border: `1px solid ${getElementPalette(el.elementType).border}`,
                  }"
                >
                  <ArchiMateIcon :type="el.elementType" :size="12" />
                  {{ ELEMENT_TYPE_META[el.elementType].shortLabel }}
                </span>
                <strong class="element-title">{{ el.title }}</strong>
                <span v-if="el.alias" class="alias-pill">{{ el.alias }}</span>
                <span v-if="placedElementIds.has(el.id)" class="badge badge-success">
                  <Check :size="11" /> Bereits in View
                </span>
              </div>
              <div class="element-path">
                <FolderTree :size="12" />
                <span>{{ workspace.getPackagePathLabel(el.packageId) }}</span>
              </div>
            </div>

            <button
              class="btn btn-sm"
              :class="placedElementIds.has(el.id) ? 'btn-secondary' : 'btn-primary'"
              type="button"
              :disabled="placingId !== null"
              @click="placeElement(el)"
            >
              {{
                placingId === el.id
                  ? 'Wird platziert …'
                  : placedElementIds.has(el.id)
                    ? 'Erneut platzieren'
                    : 'Platzieren'
              }}
            </button>
          </div>
        </div>
      </div>

      <div class="modal-footer">
        <button class="btn btn-secondary" type="button" @click="emit('close')">Schliessen</button>
      </div>
    </div>
  </div>
</template>

<style scoped>
.search-controls {
  display: flex;
  flex-direction: column;
  gap: 10px;
  margin-bottom: 12px;
}

.search-box {
  position: relative;
}

.search-icon {
  position: absolute;
  left: 11px;
  top: 50%;
  transform: translateY(-50%);
  color: var(--text-muted);
  pointer-events: none;
}

.search-input {
  padding-left: 34px;
}

.filter-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.filter-select {
  flex: 1;
  min-width: 190px;
}

.notation-pills {
  display: inline-flex;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  padding: 2px;
}

.pill-btn {
  border: none;
  background: transparent;
  padding: 5px 10px;
  border-radius: 4px;
  font-size: 12px;
  font-weight: 500;
  color: var(--text-secondary);
  cursor: pointer;
}

.pill-btn.active {
  background: var(--bg-surface);
  color: var(--text-primary);
  box-shadow: var(--shadow-xs);
}

.results-meta {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  font-size: 12px;
  color: var(--text-secondary);
  margin-bottom: 8px;
  flex-wrap: wrap;
}

.empty-list {
  padding: 28px 16px;
  text-align: center;
  color: var(--text-muted);
  border: 1px dashed var(--border-strong);
  border-radius: var(--radius-md);
}

.element-list {
  display: flex;
  flex-direction: column;
  gap: 7px;
  max-height: 380px;
  overflow-y: auto;
  padding-right: 4px;
}

.element-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 10px 12px;
  border-radius: var(--radius-md);
  border: 1px solid var(--border);
  background: var(--bg-surface);
  transition: border-color 0.14s ease, background 0.14s ease;
}

.element-row:hover {
  border-color: var(--accent);
  background: #f8fcff;
}

.element-row.placed {
  background: var(--bg-subtle);
}

.element-info {
  min-width: 0;
  flex: 1;
}

.element-headline {
  display: flex;
  align-items: center;
  gap: 7px;
  flex-wrap: wrap;
}

.element-title {
  font-size: 13.5px;
  color: var(--text-primary);
}

.alias-pill {
  font-family: var(--font-mono);
  font-size: 11px;
  padding: 1px 6px;
  border-radius: 4px;
  background: #f1f5f9;
  color: #334155;
  border: 1px solid var(--border);
}

.element-path {
  display: flex;
  align-items: center;
  gap: 5px;
  margin-top: 4px;
  font-size: 11.5px;
  color: var(--text-muted);
}
</style>
