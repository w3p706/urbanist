<script setup lang="ts">
import { computed } from 'vue'
import { ArrowRight, ExternalLink } from 'lucide-vue-next'
import { useTransformationState } from '@/composables/useTransformationState'
import { useTransformationData } from '@/composables/useTransformationData'
import { PORTFOLIO_TARGET_STATUS_LABELS, type ApplicationPortfolioItemDto } from '@/types/models'
import { portfolioSubpageLocation } from '@/utils/portfolioRoutes'
import {
  COMPARE_GROUP_LABELS,
  TARGET_STATUS_SHORT,
  comparePlateaus,
  defaultComparePlateaus,
  findGapsBetween,
  plateauStatusOf,
  type CompareGroupKey,
} from '@/utils/transformation'

/**
 * Comparison of two plateaus (REQ-IA-06 TR-21, TR-22): which applications enter the target state, are in transition or
 * fall away, plus the modelled `Gap` elements between the two plateaus.
 */
const { state, update } = useTransformationState()
const data = useTransformationData()
const { workspace } = data

const plateaus = computed(() => data.orderedPlateaus.value)

const defaults = computed(() => defaultComparePlateaus(plateaus.value, data.activePlateauId.value))
const known = (id: string | null) => (id && plateaus.value.some((p) => p.elementId === id) ? id : null)
const fromId = computed(() => known(state.value.from) ?? defaults.value.from)
const toId = computed(() => known(state.value.to) ?? defaults.value.to)

const result = computed(() => comparePlateaus(data.items.value, fromId.value, toId.value))

const groupOrder: CompareGroupKey[] = ['comesIn', 'transition', 'drops', 'unchanged']

const gaps = computed(() =>
  findGapsBetween(workspace.elements, workspace.relationships.flatMap((relationship) =>
    relationship.sourceElementId && relationship.targetElementId
      ? [{ ...relationship, sourceElementId: relationship.sourceElementId, targetElementId: relationship.targetElementId }]
      : [],
  ), fromId.value, toId.value),
)

function titleOf(id: string | null): string {
  return plateaus.value.find((p) => p.elementId === id)?.title ?? '–'
}

function chip(item: ApplicationPortfolioItemDto, plateauId: string | null) {
  const status = plateauStatusOf(item, plateauId)
  return status ? { short: TARGET_STATUS_SHORT[status], label: PORTFOLIO_TARGET_STATUS_LABELS[status], status } : null
}

const withoutStatusLocation = computed(() =>
  portfolioSubpageLocation(data.projectId.value, 'applications', {
    ...(fromId.value ? { plateau: fromId.value } : {}),
    target: 'open',
  }),
)

const emptyKind = computed<'loading' | 'tooFew' | null>(() => {
  if (data.loading.value) return 'loading'
  if (plateaus.value.length < 2) return 'tooFew'
  return null
})
</script>

<template>
  <div class="compare">
    <p v-if="emptyKind === 'loading'" class="cp-empty">Vergleich wird geladen …</p>
    <p v-else-if="emptyKind === 'tooFew'" class="cp-empty">
      Für einen Vergleich werden mindestens zwei ArchiMate-Plateaus im Modell benötigt.
    </p>

    <template v-else>
      <div class="cp-pickers">
        <label class="cp-field">
          <span>Von</span>
          <select class="form-select" :value="fromId" @change="update({ from: ($event.target as HTMLSelectElement).value })">
            <option v-for="p in plateaus" :key="p.elementId" :value="p.elementId">{{ p.title }}</option>
          </select>
        </label>
        <ArrowRight :size="16" class="cp-arrow" aria-hidden="true" />
        <label class="cp-field">
          <span>Nach</span>
          <select class="form-select" :value="toId" @change="update({ to: ($event.target as HTMLSelectElement).value })">
            <option v-for="p in plateaus" :key="p.elementId" :value="p.elementId">{{ p.title }}</option>
          </select>
        </label>
      </div>

      <p v-if="result.withoutStatus > 0" class="cp-hint">
        {{ result.withoutStatus }}
        {{ result.withoutStatus === 1 ? 'Applikation hat' : 'Applikationen haben' }} in beiden Plateaus keinen Zielbildstatus.
        <router-link :to="withoutStatusLocation">Im Portfolio ansehen</router-link>
      </p>

      <section v-for="key in groupOrder" :key="key" class="cp-group" :class="`g-${key}`">
        <component :is="key === 'unchanged' ? 'details' : 'div'" class="cp-group-body">
          <component :is="key === 'unchanged' ? 'summary' : 'h3'" class="cp-group-title">
            {{ COMPARE_GROUP_LABELS[key] }}
            <span class="cp-count">{{ result.groups[key].length }}</span>
          </component>
          <p v-if="result.groups[key].length === 0" class="cp-none">Keine Applikationen.</p>
          <ul v-else class="cp-list">
            <li
              v-for="item in result.groups[key]"
              :key="item.elementId"
              class="cp-item"
              :class="{ selected: workspace.selectedElementId === item.elementId }"
              @click="data.selectElement(item.elementId)"
            >
              <button type="button" class="cp-name" @click.stop="data.selectElement(item.elementId)">{{ item.title }}</button>
              <span class="cp-status">
                <span v-if="chip(item, fromId)" class="chip" :class="`st-${chip(item, fromId)!.status}`" :title="`${titleOf(fromId)}: ${chip(item, fromId)!.label}`">
                  {{ chip(item, fromId)!.label }}
                </span>
                <span v-else class="chip none">kein Status</span>
                <ArrowRight :size="12" aria-hidden="true" />
                <span v-if="chip(item, toId)" class="chip" :class="`st-${chip(item, toId)!.status}`" :title="`${titleOf(toId)}: ${chip(item, toId)!.label}`">
                  {{ chip(item, toId)!.label }}
                </span>
                <span v-else class="chip none">kein Status</span>
              </span>
              <router-link
                class="cp-open"
                :to="data.detailLocation(item.elementId, 'target')"
                :aria-label="`${item.title}: Zielbild und Ausnahmen im Portfolio öffnen`"
                title="Zielbild &amp; Ausnahmen im Portfolio öffnen"
                @click.stop
              >
                <ExternalLink :size="12" />
              </router-link>
            </li>
          </ul>
        </component>
      </section>

      <section class="cp-group">
        <h3 class="cp-group-title">
          Modellierte Gaps
          <span class="cp-count">{{ gaps.length }}</span>
        </h3>
        <p v-if="gaps.length === 0" class="cp-none">
          Keine ArchiMate-Gaps, die mit beiden Plateaus verbunden sind.
        </p>
        <ul v-else class="cp-list">
          <li
            v-for="gap in gaps"
            :key="gap.id"
            class="cp-item gap"
            :class="{ selected: workspace.selectedElementId === gap.id }"
            @click="data.selectElement(gap.id)"
          >
            <button type="button" class="cp-name" @click.stop="data.selectElement(gap.id)">{{ gap.title }}</button>
            <span class="cp-desc">{{ gap.description || 'Ohne Beschreibung' }}</span>
          </li>
        </ul>
      </section>
    </template>
  </div>
</template>

<style scoped>
.compare {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding: 16px 20px 28px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.cp-empty {
  margin: auto;
  max-width: 460px;
  text-align: center;
  color: var(--text-secondary);
  font-size: 13.5px;
}

.cp-pickers {
  display: flex;
  align-items: flex-end;
  gap: 10px;
}

.cp-field {
  display: flex;
  flex-direction: column;
  gap: 3px;
  font-size: 11.5px;
  color: var(--text-secondary);
  min-width: 200px;
}

.cp-arrow {
  margin-bottom: 9px;
  color: var(--text-muted);
}

.cp-hint {
  margin: 0;
  font-size: 12px;
  color: var(--text-secondary);
}

.cp-group {
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-surface);
  padding: 10px 12px;
}

.cp-group-title {
  margin: 0;
  font-size: 13px;
  font-weight: 700;
  color: var(--text-primary);
  cursor: default;
}

summary.cp-group-title {
  cursor: pointer;
}

.g-comesIn {
  border-left: 3px solid var(--success);
}

.g-transition {
  border-left: 3px solid var(--warning);
}

.g-drops {
  border-left: 3px solid var(--danger);
}

.cp-count {
  margin-left: 6px;
  font-size: 11px;
  font-weight: 600;
  color: var(--text-muted);
}

.cp-none {
  margin: 6px 0 0;
  font-size: 12px;
  color: var(--text-muted);
}

.cp-list {
  list-style: none;
  margin: 8px 0 0;
  padding: 0;
  display: flex;
  flex-direction: column;
}

.cp-item {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 5px 6px;
  border-top: 1px solid var(--border);
  cursor: pointer;
}

.cp-item:hover {
  background: var(--bg-hover);
}

.cp-item.selected {
  background: var(--accent-soft);
}

.cp-name {
  border: none;
  background: none;
  padding: 0;
  font: inherit;
  font-size: 12.5px;
  color: var(--text-primary);
  cursor: pointer;
  text-align: left;
  min-width: 200px;
}

.cp-name:hover {
  color: var(--accent);
  text-decoration: underline;
}

.cp-status {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: var(--text-muted);
}

.cp-desc {
  font-size: 12px;
  color: var(--text-secondary);
}

.cp-open {
  margin-left: auto;
  color: var(--text-muted);
  display: inline-flex;
}

.cp-open:hover,
.cp-open:focus-visible {
  color: var(--accent);
}

.chip {
  display: inline-flex;
  align-items: center;
  height: 20px;
  padding: 0 8px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 700;
}

.chip.st-InTarget {
  background: var(--success-soft);
  color: var(--success);
}

.chip.st-Transition {
  background: var(--warning-soft);
  color: var(--warning);
}

.chip.st-OutOfTarget {
  background: var(--danger-soft);
  color: var(--danger);
}

.chip.none {
  background: var(--bg-subtle);
  color: var(--text-muted);
  font-weight: 500;
}
</style>
