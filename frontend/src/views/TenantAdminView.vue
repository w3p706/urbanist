<script setup lang="ts">
import { ref, watch } from 'vue'
import GlobalBar from '@/components/shell/GlobalBar.vue'
import TenantAdminWorkspace from '@/components/admin/TenantAdminWorkspace.vue'
import '@/components/admin/admin.css'

const props = defineProps<{
  tenantId: string
  tab?: string
}>()

const tenantName = ref('')

watch(
  () => props.tenantId,
  () => {
    tenantName.value = ''
  },
)
</script>

<template>
  <div class="admin-shell">
    <GlobalBar :admin-tenant-name="tenantName" />
    <main class="admin-main">
      <TenantAdminWorkspace
        :tenant-id="tenantId"
        :tab="tab"
        mode="tenant"
        @loaded="(s) => (tenantName = s.name)"
      />
    </main>
  </div>
</template>
