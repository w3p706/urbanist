<script setup lang="ts">
import { computed } from 'vue'
import { AlertTriangle, ArrowRight, ExternalLink } from 'lucide-vue-next'
import { useTransformationData } from '@/composables/useTransformationData'
import { PORTFOLIO_LIFECYCLE_LABELS, type ApplicationPortfolioItemDto } from '@/types/models'
import { portfolioSubpageLocation } from '@/utils/portfolioRoutes'
import {
  buildSuccessionGroups,
  describeSuccessionGap,
  formatDay,
  phaseBoundaries,
} from '@/utils/transformation'

/**
 * Tab "Ablösungen" (REQ-IA-06 TR-30 … TR-32): who replaces whom, which successions are still open and which applications
 * are retired without a successor. Maintained on the portfolio detail page (Daten & Lebenszyklus).
 */
const data = useTransformationData()
const { workspace } = data

const groups = computed(() => buildSuccessionGroups(data.items.value))
const isEmpty = computed(
  () => groups.value.replaced.length + groups.value.open.length + groups.value.withoutSuccessor.length === 0,
)

function retirementOf(item: ApplicationPortfolioItemDto): string {
  const day = phaseBoundaries(item).retirement
  return day === null ? 'ohne Termin' : formatDay(day)
}

function plannedPhaseOutOf(item: ApplicationPortfolioItemDto): string {
  const day = phaseBoundaries(item).phaseOutStart
  return day === null ? '–' : formatDay(day)
}

function lifecycleOf(item: ApplicationPortfolioItemDto): string {
  return item.lifecycleStatus ? PORTFOLIO_LIFECYCLE_LABELS[item.lifecycleStatus] : '–'
}
</script>

<template>
  <div class="succ">
    <p v-if="data.loading.value" class="su-empty">Ablösungen werden geladen …</p>

    <div v-else-if="isEmpty" class="su-empty">
      <p>
        Noch keine Ablösungen erfasst. Nachfolger, geplante Stilllegungen und ersatzlose Stilllegungen pflegst du im
        Portfolio auf der Detailseite einer Applikation, Reiter <em>Daten &amp; Lebenszyklus</em>.
      </p>
      <router-link class="btn btn-secondary btn-sm" :to="portfolioSubpageLocation(data.projectId.value, 'applications')">
        Zu den Applikationen
      </router-link>
    </div>

    <template v-else>
      <section class="su-group" aria-labelledby="su-replaced">
        <h3 id="su-replaced" class="su-title">Wird abgelöst <span class="su-count">{{ groups.replaced.length }}</span></h3>
        <p v-if="groups.replaced.length === 0" class="su-none">Keine Ablösungen erfasst.</p>
        <ul v-else class="su-list">
          <li
            v-for="row in groups.replaced"
            :key="row.predecessor.elementId"
            class="su-row"
            :class="{ selected: workspace.selectedElementId === row.predecessor.elementId }"
            @click="data.selectElement(row.predecessor.elementId)"
          >
            <div class="su-pred">
              <button type="button" class="su-name" @click.stop="data.selectElement(row.predecessor.elementId)">
                {{ row.predecessor.title }}
              </button>
              <span class="su-date">Stilllegung: {{ retirementOf(row.predecessor) }}</span>
              <router-link
                class="su-open"
                :to="data.detailLocation(row.predecessor.elementId, 'operations')"
                title="Lebenszyklus und Nachfolge im Portfolio öffnen"
                :aria-label="`${row.predecessor.title}: Lebenszyklus und Nachfolge im Portfolio öffnen`"
                @click.stop
              >
                <ExternalLink :size="12" />
              </router-link>
            </div>
            <ul class="su-lines">
              <li v-for="line in row.lines" :key="line.successorId" class="su-line">
                <ArrowRight :size="13" class="su-arrow" aria-hidden="true" />
                <router-link class="su-successor" :to="data.detailLocation(line.successorId, 'operations')" @click.stop>
                  {{ line.successorTitle }}
                </router-link>
                <span class="su-scope">{{ line.scope || 'Aufgabenbereich nicht beschrieben' }}</span>
                <span class="su-date">Produktivstart: {{ line.successorGoLive === null ? 'ohne Termin' : formatDay(line.successorGoLive) }}</span>
                <span
                  v-if="describeSuccessionGap(line.gap)"
                  class="su-flag"
                  :class="line.gap.kind === 'gap' ? 'gap' : 'incomplete'"
                >
                  <AlertTriangle :size="12" aria-hidden="true" />
                  {{ describeSuccessionGap(line.gap) }}
                </span>
              </li>
            </ul>
          </li>
        </ul>
      </section>

      <section class="su-group" aria-labelledby="su-open">
        <h3 id="su-open" class="su-title">Nachfolge offen <span class="su-count">{{ groups.open.length }}</span></h3>
        <p v-if="groups.open.length === 0" class="su-none">Für alle auslaufenden Applikationen ist ein Nachfolger erfasst.</p>
        <ul v-else class="su-list">
          <li
            v-for="item in groups.open"
            :key="item.elementId"
            class="su-row single"
            :class="{ selected: workspace.selectedElementId === item.elementId }"
            @click="data.selectElement(item.elementId)"
          >
            <button type="button" class="su-name" @click.stop="data.selectElement(item.elementId)">{{ item.title }}</button>
            <span class="su-meta">{{ lifecycleOf(item) }}</span>
            <span class="su-date">Phase-out ab: {{ plannedPhaseOutOf(item) }}</span>
            <span class="su-date">Stilllegung: {{ retirementOf(item) }}</span>
            <router-link
              class="su-open"
              :to="data.detailLocation(item.elementId, 'operations')"
              title="Nachfolge im Portfolio erfassen"
              :aria-label="`${item.title}: Nachfolge im Portfolio erfassen`"
              @click.stop
            >
              <ExternalLink :size="12" />
            </router-link>
          </li>
        </ul>
      </section>

      <section class="su-group" aria-labelledby="su-without">
        <h3 id="su-without" class="su-title">Ersatzlose Stilllegung <span class="su-count">{{ groups.withoutSuccessor.length }}</span></h3>
        <p v-if="groups.withoutSuccessor.length === 0" class="su-none">Keine Applikation ohne Ersatz geplant.</p>
        <ul v-else class="su-list">
          <li
            v-for="item in groups.withoutSuccessor"
            :key="item.elementId"
            class="su-row single"
            :class="{ selected: workspace.selectedElementId === item.elementId }"
            @click="data.selectElement(item.elementId)"
          >
            <button type="button" class="su-name" @click.stop="data.selectElement(item.elementId)">{{ item.title }}</button>
            <span class="su-meta">{{ lifecycleOf(item) }}</span>
            <span class="su-date">Stilllegung: {{ retirementOf(item) }}</span>
            <router-link
              class="su-open"
              :to="data.detailLocation(item.elementId, 'operations')"
              title="Lebenszyklus im Portfolio öffnen"
              :aria-label="`${item.title}: Lebenszyklus im Portfolio öffnen`"
              @click.stop
            >
              <ExternalLink :size="12" />
            </router-link>
          </li>
        </ul>
      </section>
    </template>
  </div>
</template>

<style scoped>
.succ {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding: 16px 20px 28px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.su-empty {
  margin: auto;
  max-width: 480px;
  text-align: center;
  color: var(--text-secondary);
  font-size: 13.5px;
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 10px;
}

.su-empty p {
  margin: 0;
}

.su-group {
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  background: var(--bg-surface);
  padding: 10px 12px;
}

.su-title {
  margin: 0 0 6px;
  font-size: 13px;
  font-weight: 700;
}

.su-count {
  margin-left: 6px;
  font-size: 11px;
  font-weight: 600;
  color: var(--text-muted);
}

.su-none {
  margin: 0;
  font-size: 12px;
  color: var(--text-muted);
}

.su-list,
.su-lines {
  list-style: none;
  margin: 0;
  padding: 0;
}

.su-row {
  border-top: 1px solid var(--border);
  padding: 7px 6px;
  cursor: pointer;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.su-row.single {
  flex-direction: row;
  align-items: center;
  gap: 14px;
}

.su-row:hover {
  background: var(--bg-hover);
}

.su-row.selected {
  background: var(--accent-soft);
}

.su-pred {
  display: flex;
  align-items: center;
  gap: 14px;
}

.su-name {
  border: none;
  background: none;
  padding: 0;
  font: inherit;
  font-size: 12.5px;
  font-weight: 600;
  color: var(--text-primary);
  cursor: pointer;
  text-align: left;
  min-width: 190px;
}

.su-name:hover {
  color: var(--accent);
  text-decoration: underline;
}

.su-lines {
  display: flex;
  flex-direction: column;
  gap: 3px;
  padding-left: 14px;
}

.su-line {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 4px 12px;
  font-size: 12px;
}

.su-arrow {
  color: var(--text-muted);
}

.su-successor {
  font-weight: 600;
  color: var(--accent);
  min-width: 170px;
}

.su-scope,
.su-meta {
  color: var(--text-secondary);
}

.su-date {
  font-size: 11.5px;
  color: var(--text-secondary);
  font-variant-numeric: tabular-nums;
}

.su-flag {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 1px 8px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 600;
}

.su-flag.gap {
  background: var(--danger-soft);
  color: var(--danger);
}

.su-flag.incomplete {
  background: var(--warning-soft);
  color: var(--warning);
}

.su-open {
  margin-left: auto;
  color: var(--text-muted);
  display: inline-flex;
}

.su-open:hover,
.su-open:focus-visible {
  color: var(--accent);
}
</style>
