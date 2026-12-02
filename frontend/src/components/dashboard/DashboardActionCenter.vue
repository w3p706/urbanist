<script setup lang="ts">
import { computed } from 'vue'
import { CalendarClock, ClipboardCheck } from 'lucide-vue-next'
import DashboardCard from './DashboardCard.vue'
import type { InboxItemDto } from '@/types/models'
import { inboxItemRoute, inboxItemTitle } from '@/utils/inboxLinks'
import { formatDueDate } from '@/utils/relativeTime'

/**
 * Action center: what the person has to do herself or himself (open acceptance criteria with due date, overdue reviews).
 * The same tasks as in the inbox, with the same links.
 */
const props = defineProps<{ actions: InboxItemDto[] }>()

const rows = computed(() =>
  props.actions.map((item) => ({
    item,
    title: inboxItemTitle(item),
    due: formatDueDate(item.dueDate),
    route: inboxItemRoute(item),
  })),
)
</script>

<template>
  <DashboardCard title="Aktionszentrum" :icon="ClipboardCheck" :subtitle="`${actions.length} offene Aufgaben`">
    <p v-if="rows.length === 0" class="dash-empty">Keine offenen Aufgaben. Alles erledigt.</p>
    <ul v-else class="actions">
      <li v-for="row in rows" :key="row.item.id">
        <router-link :to="row.route" class="action-row">
          <component :is="row.item.type === 'AcceptanceCriterion' ? ClipboardCheck : CalendarClock" :size="16" class="action-icon" aria-hidden="true" />
          <span class="action-main">
            <span class="action-title">{{ row.title }}</span>
            <span class="action-sub">
              {{ row.item.projectName }}<template v-if="row.item.targetLabel"> · {{ row.item.targetLabel }}</template>
              <template v-if="row.item.excerpt"> – {{ row.item.excerpt }}</template>
            </span>
          </span>
          <span v-if="row.due" class="action-due" :class="{ overdue: row.due.overdue }">
            {{ row.due.overdue ? 'Überfällig seit' : 'Fällig am' }} {{ row.due.label }}
          </span>
        </router-link>
      </li>
    </ul>
  </DashboardCard>
</template>

<style scoped>
.actions {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(20rem, 1fr));
  gap: 0.375rem;
}
.action-row {
  display: flex;
  align-items: flex-start;
  gap: 0.5rem;
  padding: 0.5rem 0.625rem;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  color: var(--text-primary);
  text-decoration: none;
}
.action-row:hover {
  background: var(--bg-hover);
}
.action-icon {
  margin-top: 0.125rem;
  color: var(--accent);
  flex-shrink: 0;
}
.action-main {
  display: flex;
  flex-direction: column;
  min-width: 0;
  flex: 1;
}
.action-title {
  font-size: 0.8125rem;
  font-weight: 600;
}
.action-sub {
  font-size: 0.75rem;
  color: var(--text-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.action-due {
  font-size: 0.75rem;
  color: var(--text-secondary);
  white-space: nowrap;
}
.action-due.overdue {
  color: var(--danger);
  font-weight: 600;
}
</style>
