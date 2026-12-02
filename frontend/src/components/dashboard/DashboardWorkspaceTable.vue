<script setup lang="ts">
import { Table2 } from 'lucide-vue-next'
import DashboardCard from './DashboardCard.vue'
import DashboardLight from './DashboardLight.vue'
import AskAiButton from '@/components/ui/AskAiButton.vue'
import type { DashboardTrafficLight, DashboardWorkspaceHealthDto } from '@/types/models'
import { drilldownLocation } from '@/utils/dashboardLinks'

/** One row per workspace with a traffic light per dimension; every light leads into the matching area. */
defineProps<{ rows: DashboardWorkspaceHealthDto[] }>()

const DIMENSIONS: Array<{ key: 'portfolio' | 'transformation' | 'risk' | 'governance'; label: string; drilldown: string }> = [
  { key: 'portfolio', label: 'Portfolio', drilldown: 'portfolio/overview' },
  { key: 'transformation', label: 'Transformation', drilldown: 'transformation/roadmap' },
  { key: 'risk', label: 'Risiken', drilldown: 'quality/consistency' },
  { key: 'governance', label: 'Qualität', drilldown: 'quality/ownership' },
]

function light(row: DashboardWorkspaceHealthDto, key: (typeof DIMENSIONS)[number]['key']): DashboardTrafficLight {
  return row[key]
}
</script>

<template>
  <DashboardCard title="Workspaces" :icon="Table2" :subtitle="`${rows.length} im gewählten Bereich`">
    <p v-if="rows.length === 0" class="dash-empty">Im gewählten Bereich gibt es keine Workspaces mit Inhalt.</p>
    <div v-else class="table-wrap">
      <table class="ws-table">
        <thead>
          <tr>
            <th scope="col">Workspace</th>
            <th v-for="d in DIMENSIONS" :key="d.key" scope="col">{{ d.label }}</th>
            <th scope="col" class="num">Ø Qualität</th>
            <th scope="col" class="num">Befunde</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="row in rows" :key="row.projectId">
            <th scope="row" class="ws-name">
              <router-link :to="{ name: 'workspace', params: { projectId: row.projectId } }">{{ row.name }}</router-link>
              <span class="ws-team">{{ row.teamName }} · {{ row.applicationCount }} Applikationen</span>
              <AskAiButton
                class="no-print ws-ask"
                :label="row.name"
                :prompt="`Wie steht es um den Workspace „${row.name}“ und was sollte ich zuerst angehen?`"
                :focus="{ source: 'workspace', label: row.name, projectId: row.projectId }"
              />
            </th>
            <td v-for="d in DIMENSIONS" :key="d.key">
              <router-link :to="drilldownLocation(row.projectId, d.drilldown)" class="light-link" :aria-label="`${row.name}, ${d.label}`">
                <DashboardLight :value="light(row, d.key)" />
              </router-link>
            </td>
            <td class="num">{{ row.entityCount === 0 ? '–' : `${row.averageQuality} %` }}</td>
            <td class="num">
              <span v-if="row.errors + row.warnings === 0">–</span>
              <span v-else>{{ row.errors }} kritisch · {{ row.warnings }} Warnungen</span>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </DashboardCard>
</template>

<style scoped>
.ws-ask {
  margin-top: 0.125rem;
}
.table-wrap {
  overflow-x: auto;
}
.ws-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.8125rem;
}
.ws-table th,
.ws-table td {
  padding: 0.5rem 0.625rem;
  text-align: left;
  border-bottom: 1px solid var(--border);
  vertical-align: middle;
}
.ws-table thead th {
  font-size: 0.6875rem;
  font-weight: 650;
  letter-spacing: 0.04em;
  text-transform: uppercase;
  color: var(--text-muted);
  white-space: nowrap;
}
.num {
  text-align: right !important;
  white-space: nowrap;
  font-variant-numeric: tabular-nums;
}
.ws-name {
  font-weight: 600;
}
.ws-name a {
  color: var(--text-primary);
  text-decoration: none;
}
.ws-name a:hover {
  color: var(--accent);
  text-decoration: underline;
}
.ws-team {
  display: block;
  font-size: 0.75rem;
  font-weight: 400;
  color: var(--text-muted);
}
.light-link {
  text-decoration: none;
  border-radius: var(--radius-sm);
}
.light-link:hover {
  text-decoration: underline;
}
</style>
