<script setup lang="ts">
import { X } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import ViewpointList from '@/components/viewpoints/ViewpointList.vue'
import TenantViewpointsTab from '@/components/admin/TenantViewpointsTab.vue'

const workspace = useWorkspaceStore()
const emit = defineEmits<{ close: [] }>()
</script>

<template>
  <Teleport to="body">
    <div class="modal-backdrop" @click.self="emit('close')" @keydown.esc.stop="emit('close')">
      <section class="modal-card viewpoints-modal" role="dialog" aria-modal="true" aria-labelledby="viewpoints-title">
        <header class="modal-header">
          <h2 id="viewpoints-title">Viewpoints</h2>
          <button type="button" class="btn btn-icon" aria-label="Schliessen" @click="emit('close')"><X :size="18" /></button>
        </header>
        <div class="modal-body">
          <TenantViewpointsTab v-if="workspace.canManageViewpoints && workspace.viewpointTenantId"
            :tenant-id="workspace.viewpointTenantId" />
          <ViewpointList v-else :viewpoints="workspace.viewpoints" :open-id="workspace.activeViewpoint?.id" />
        </div>
      </section>
    </div>
  </Teleport>
</template>

<style scoped>
.viewpoints-modal { width: min(1040px, 94vw); max-width: 1040px; max-height: 88vh; display: flex; flex-direction: column; }
.modal-body { overflow: auto; }
</style>
