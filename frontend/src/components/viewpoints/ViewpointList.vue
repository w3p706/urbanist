<script setup lang="ts">
import { computed, ref } from 'vue'
import { ChevronRight, Copy, Pencil, Search, Trash2 } from 'lucide-vue-next'
import {
  ELEMENT_TYPE_META, RELATIONSHIP_TYPE_META, getElementPalette, type ViewpointDto,
} from '@/types/models'
import { VIEWPOINT_CATEGORIES, VIEWPOINT_CONTENTS, VIEWPOINT_PURPOSES } from './viewpointLabels'

const props = defineProps<{
  viewpoints: ViewpointDto[]
  /** Shows the copy / edit / delete actions (tenant viewpoint managers only). */
  manage?: boolean
  busy?: boolean
  /** Viewpoint that starts expanded. */
  openId?: string
}>()
const emit = defineEmits<{ edit: [item: ViewpointDto]; remove: [item: ViewpointDto] }>()

const query = ref('')

const groups = computed(() => {
  const needle = query.value.trim().toLowerCase()
  const matches = (item: ViewpointDto) =>
    !needle ||
    [item.name, item.stakeholders, item.concerns, item.description]
      .some((text) => text?.toLowerCase().includes(needle))
  return Object.entries(VIEWPOINT_CATEGORIES)
    .map(([key, label]) => ({
      key,
      label,
      items: props.viewpoints.filter((item) => item.category === key && matches(item)),
    }))
    .filter((group) => group.items.length)
})

function facts(item: ViewpointDto) {
  const list = (values: string[] | null | undefined, labels: Record<string, string>) =>
    (values ?? []).map((value) => labels[value] ?? value).join(', ')
  return [
    { label: 'Zielgruppe', value: item.stakeholders },
    { label: 'Anliegen', value: item.concerns },
    { label: 'Geltungsbereich', value: item.scope ?? '' },
    { label: 'Zweck', value: list(item.purposes, VIEWPOINT_PURPOSES) },
    { label: 'Inhalt', value: list(item.contents, VIEWPOINT_CONTENTS) },
  ].filter((fact) => fact.value)
}

function elementChipStyle(type: ViewpointDto['elementTypes'][number]) {
  const palette = getElementPalette(type)
  return { background: palette.header, color: palette.text, borderColor: `${palette.border}55` }
}
</script>

<template>
  <div class="vp-list">
    <div class="vp-toolbar">
      <label class="vp-search">
        <Search :size="14" aria-hidden="true" />
        <input v-model="query" type="search" placeholder="Viewpoints filtern …" aria-label="Viewpoints filtern" />
      </label>
      <slot name="toolbar" />
    </div>

    <p v-if="!groups.length" class="vp-empty">Keine Viewpoints gefunden.</p>

    <section v-for="group in groups" :key="group.key" class="vp-group">
      <h3 class="vp-group-title">
        {{ group.label }} <span class="vp-group-count">{{ group.items.length }}</span>
      </h3>

      <details v-for="item in group.items" :key="item.id" class="vp-card" :open="item.id === openId || Boolean(query.trim())">
        <summary class="vp-summary">
          <ChevronRight class="vp-chevron" :size="14" aria-hidden="true" />
          <span class="vp-name">{{ item.name }}</span>
          <span v-if="!item.isBuiltIn" class="badge badge-mixed">Eigener</span>
          <span class="vp-count" :class="{ 'is-zero': !item.viewCount }">{{ item.viewCount ?? 0 }} Views</span>
        </summary>

        <div class="vp-body">
          <div class="vp-col">
            <p v-if="item.description" class="vp-description">{{ item.description }}</p>

            <dl v-if="facts(item).length" class="vp-facts">
              <template v-for="fact in facts(item)" :key="fact.label">
                <dt>{{ fact.label }}</dt>
                <dd>{{ fact.value }}</dd>
              </template>
            </dl>
          </div>

          <div class="vp-col">
            <div class="vp-chip-block">
              <div class="vp-chip-title">Elementtypen <span>{{ item.elementTypes.length }}</span></div>
              <div v-if="item.elementTypes.length" class="vp-chips">
                <span v-for="type in item.elementTypes" :key="type" class="vp-chip" :style="elementChipStyle(type)">
                  {{ ELEMENT_TYPE_META[type].shortLabel }}
                </span>
              </div>
              <span v-else class="vp-none">Keine</span>
            </div>

            <div class="vp-chip-block">
              <div class="vp-chip-title">Beziehungstypen <span>{{ item.relationshipTypes.length }}</span></div>
              <div v-if="item.relationshipTypes.length" class="vp-chips">
                <span v-for="type in item.relationshipTypes" :key="type" class="vp-chip vp-chip-neutral">
                  {{ RELATIONSHIP_TYPE_META[type].label }}
                </span>
              </div>
              <span v-else class="vp-none">Keine</span>
            </div>
          </div>

          <div v-if="manage" class="vp-actions">
            <button type="button" class="btn btn-secondary btn-sm" :disabled="busy" @click="emit('edit', item)">
              <Copy v-if="item.isBuiltIn" :size="13" />
              <Pencil v-else :size="13" />
              {{ item.isBuiltIn ? 'Als eigenen Viewpoint kopieren' : 'Bearbeiten' }}
            </button>
            <button v-if="!item.isBuiltIn" type="button" class="btn btn-danger-outline btn-sm" :disabled="busy"
              @click="emit('remove', item)">
              <Trash2 :size="13" /> Löschen …
            </button>
          </div>
        </div>
      </details>
    </section>
  </div>
</template>

<style scoped>
.vp-list { display: flex; flex-direction: column; gap: 16px; width: 100%; container-type: inline-size; }

.vp-toolbar { display: flex; align-items: center; gap: 8px; }
.vp-search {
  flex: 1;
  min-width: 0;
  display: flex;
  align-items: center;
  gap: 7px;
  padding: 0 10px;
  height: 32px;
  border: 1px solid var(--border-strong);
  border-radius: var(--radius-sm);
  background: var(--bg-surface);
  color: var(--text-muted);
}
.vp-search:focus-within { border-color: var(--accent); box-shadow: 0 0 0 3px var(--accent-ring); }
.vp-search input {
  flex: 1;
  min-width: 0;
  border: none;
  outline: none;
  background: transparent;
  font-size: 13px;
  color: var(--text-primary);
}

.vp-empty { margin: 0; padding: 18px 0; text-align: center; color: var(--text-muted); font-size: 13px; }

.vp-group { display: flex; flex-direction: column; gap: 6px; }
.vp-group-title {
  margin: 0 0 2px;
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 0.04em;
  text-transform: uppercase;
  color: var(--text-muted);
}
.vp-group-count {
  padding: 0 6px;
  border-radius: 999px;
  background: var(--bg-subtle);
  font-size: 10.5px;
  letter-spacing: 0;
}

.vp-card {
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-surface);
  transition: border-color 0.12s ease, box-shadow 0.12s ease;
}
.vp-card:hover { border-color: var(--border-strong); }
.vp-card[open] { border-color: var(--border-strong); box-shadow: 0 1px 3px rgba(15, 23, 42, 0.06); }

.vp-summary {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 9px 12px;
  cursor: pointer;
  list-style: none;
  font-size: 13px;
  font-weight: 600;
  color: var(--text-primary);
  border-radius: var(--radius-md);
}
.vp-summary::-webkit-details-marker { display: none; }
.vp-summary:hover { background: var(--bg-hover); }
.vp-summary:focus-visible { outline: 2px solid var(--accent); outline-offset: -2px; }

.vp-chevron { flex-shrink: 0; color: var(--text-muted); transition: transform 0.12s ease; }
.vp-card[open] .vp-chevron { transform: rotate(90deg); }

.vp-name { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.vp-count {
  flex-shrink: 0;
  padding: 1px 7px;
  border-radius: 999px;
  background: var(--accent-soft);
  color: var(--accent);
  font-size: 11px;
  font-weight: 600;
}
.vp-count.is-zero { background: var(--bg-subtle); color: var(--text-muted); font-weight: 500; }

.vp-body {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 14px 28px;
  padding: 12px 14px 14px 34px;
  border-top: 1px solid var(--border);
}
.vp-col { display: flex; flex-direction: column; gap: 12px; min-width: 0; }
.vp-actions { grid-column: 1 / -1; }
@container (min-width: 760px) {
  .vp-body { grid-template-columns: minmax(0, 5fr) minmax(0, 6fr); }
}
.vp-description { margin: 0; font-size: 13px; line-height: 1.5; color: var(--text-secondary); }

.vp-facts {
  display: grid;
  grid-template-columns: max-content 1fr;
  gap: 5px 14px;
  margin: 0;
  font-size: 12.5px;
}
.vp-facts dt { color: var(--text-muted); font-weight: 600; }
.vp-facts dd { margin: 0; color: var(--text-primary); line-height: 1.45; }

.vp-chip-block { display: flex; flex-direction: column; gap: 6px; }
.vp-chip-title { font-size: 12px; font-weight: 600; color: var(--text-secondary); }
.vp-chip-title span { margin-left: 3px; font-weight: 500; color: var(--text-muted); }
.vp-chips { display: flex; flex-wrap: wrap; gap: 4px; }
.vp-chip {
  padding: 1px 8px;
  border: 1px solid transparent;
  border-radius: 999px;
  font-size: 11.5px;
  font-weight: 500;
  line-height: 1.6;
  white-space: nowrap;
}
.vp-chip-neutral { background: var(--bg-subtle); border-color: var(--border); color: var(--text-secondary); }
.vp-none { font-size: 12px; color: var(--text-muted); }

.vp-actions { display: flex; flex-wrap: wrap; gap: 6px; padding-top: 2px; }
</style>
