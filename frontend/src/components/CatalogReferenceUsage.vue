<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from 'vue'
import { api, type CatalogUsageGroup } from '@/services/api'

const props = defineProps<{ projectId: string; referenceId: string }>()
const groups = ref<CatalogUsageGroup[]>([])
const loading = ref(false)
const error = ref(false)
const count = computed(() => groups.value.reduce((sum, group) => sum + group.views.length, 0))
let pending: AbortController | undefined

async function load(open: boolean) {
  pending?.abort()
  groups.value = []
  error.value = false
  if (!open) return
  const controller = new AbortController()
  pending = controller
  loading.value = true
  try {
    groups.value = await api.catalogReferenceUsage(props.projectId, props.referenceId, controller.signal)
  } catch {
    if (!controller.signal.aborted) error.value = true
  } finally {
    if (!controller.signal.aborted) loading.value = false
  }
}
onBeforeUnmount(() => pending?.abort())
</script>

<template>
  <details @toggle="load(($event.currentTarget as HTMLDetailsElement).open)">
    <summary>Verwendungsnachweis</summary>
    <p v-if="loading" role="status">Views werden geladen …</p>
    <p v-else-if="error" role="alert">Verwendungsnachweis konnte nicht geladen werden.
      <button class="btn btn-secondary" @click="load(true)">Erneut versuchen</button>
    </p>
    <template v-else>
      <p>{{ count === 0 ? 'Keine lesbaren Views gefunden.' : count + (count === 1 ? ' View' : ' Views') }}</p>
      <section v-for="group in groups" :key="group.projectId">
        <strong>{{ group.name }}</strong>
        <ul><li v-for="view in group.views" :key="view.shortCode">
          <RouterLink :to="`/v/${view.shortCode}`">{{ view.name }}</RouterLink>
        </li></ul>
      </section>
    </template>
  </details>
</template>

<style scoped>
details { padding: .65rem; }
summary { cursor: pointer; }
ul { padding-inline-start: 1.25rem; }
</style>
