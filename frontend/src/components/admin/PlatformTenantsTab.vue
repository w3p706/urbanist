<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import {
  ArrowRight,
  Building2,
  Download,
  FileCode2,
  MoreHorizontal,
  Pencil,
  Plus,
  Power,
  Search,
  Trash2,
  Upload,
  X,
} from 'lucide-vue-next'
import { api } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import TenantJsonImportModal from '@/components/modals/TenantJsonImportModal.vue'
import TenantArchiMateImportModal from '@/components/modals/TenantArchiMateImportModal.vue'
import { exportTenantAsArchiMate, formatArchiMateExportToast } from '@/utils/archimateExport'
import { exportTenantAsJson } from '@/utils/projectJsonExport'
import type { AdminTenantSummaryDto, AdminUserDto } from '@/types/models'

const props = defineProps<{
  tenants: AdminTenantSummaryDto[]
  users: AdminUserDto[]
  loading: boolean
}>()

const emit = defineEmits<{
  reload: []
}>()

const router = useRouter()
const toast = useToastStore()

const searchQuery = ref('')
const statusFilter = ref<'all' | 'active' | 'inactive'>('all')
const busyTenantId = ref<string | null>(null)
const showImportModal = ref(false)
const archiMateImportTenant = ref<AdminTenantSummaryDto | null>(null)

// Create Tenant modal
const showCreateModal = ref(false)
const newTenantName = ref('')
const newTenantAdminId = ref('')
const creatingTenant = ref(false)

const activeUsers = computed(() => props.users.filter((u) => u.isActive))

const filteredTenants = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  return props.tenants.filter((t) => {
    if (statusFilter.value === 'active' && !t.isActive) return false
    if (statusFilter.value === 'inactive' && t.isActive) return false
    if (!q) return true
    return t.name.toLowerCase().includes(q)
  })
})

function openTenantDetail(tenantId: string) {
  void router.push({ name: 'platform-admin-tenant-detail', params: { tenantId, tab: 'teams' } })
}

async function handleCreateTenant() {
  if (!newTenantName.value.trim() || !newTenantAdminId.value || creatingTenant.value) return
  creatingTenant.value = true
  try {
    const created = await api.createTenant(newTenantName.value.trim(), newTenantAdminId.value)
    toast.success(`Mandant „${created.name}“ angelegt.`)
    showCreateModal.value = false
    newTenantName.value = ''
    newTenantAdminId.value = ''
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Mandant konnte nicht angelegt werden.')
  } finally {
    creatingTenant.value = false
  }
}

async function runTenantAction(
  tenant: AdminTenantSummaryDto,
  action: 'rename' | 'export' | 'export-archimate' | 'status' | 'delete',
  close: () => void,
) {
  close()
  if (busyTenantId.value) return
  busyTenantId.value = tenant.id
  try {
    if (action === 'export') {
      const filename = await exportTenantAsJson(tenant.id, tenant.name)
      toast.success(`Mandant „${tenant.name}“ als „${filename}“ exportiert.`)
      return
    }
    if (action === 'export-archimate') {
      const outcome = await exportTenantAsArchiMate(tenant.id, tenant.name)
      toast.success(formatArchiMateExportToast('Mandant', outcome))
      return
    }
    if (action === 'rename') {
      const name = window.prompt('Neuer Mandantenname', tenant.name)?.trim()
      if (!name || name === tenant.name) return
      if (name.length > 200) {
        toast.error('Der Name darf maximal 200 Zeichen enthalten.')
        return
      }
      await api.updateTenant(tenant.id, { name })
      toast.success(`Mandant umbenannt in „${name}“.`)
    } else if (action === 'delete') {
      if (!window.confirm(`Mandant „${tenant.name}“ mit allen Teams und Workspaces endgültig löschen?`)) return
      await api.deleteTenant(tenant.id)
      toast.info(`Mandant „${tenant.name}“ gelöscht.`)
    } else {
      if (
        tenant.isActive &&
        !window.confirm(`Mandant „${tenant.name}“ deaktivieren und den Zugriff für alle Mitglieder sperren?`)
      ) {
        return
      }
      await api.updateTenant(tenant.id, { isActive: !tenant.isActive })
      toast.info(tenant.isActive ? `Mandant „${tenant.name}“ deaktiviert.` : `Mandant „${tenant.name}“ reaktiviert.`)
    }
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Die Mandantenaktion ist fehlgeschlagen.')
  } finally {
    busyTenantId.value = null
  }
}
</script>

<template>
  <section class="panel-box">
    <div class="tenants-toolbar">
      <div class="tenants-filters">
        <label class="search-field">
          <Search :size="14" />
          <input
            v-model="searchQuery"
            type="search"
            class="form-input search-input"
            placeholder="Mandant suchen …"
            aria-label="Mandanten suchen"
          />
        </label>
        <select v-model="statusFilter" class="form-select status-select" aria-label="Statusfilter">
          <option value="all">Status: Alle</option>
          <option value="active">Aktiv</option>
          <option value="inactive">Deaktiviert</option>
        </select>
      </div>

      <div class="tenants-actions">
        <button
          class="btn btn-secondary btn-sm"
          type="button"
          title="JSON-Export im Format urbanist-tenant-v1 importieren"
          @click="showImportModal = true"
        >
          <Upload :size="14" /> Mandant importieren
        </button>
        <button class="btn btn-primary btn-sm" type="button" @click="showCreateModal = true">
          <Plus :size="14" /> Mandant anlegen
        </button>
      </div>
    </div>

    <div v-if="loading && tenants.length === 0" class="empty-hint">Mandanten werden geladen …</div>
    <div v-else-if="filteredTenants.length === 0" class="empty-hint">Keine passenden Mandanten gefunden.</div>
    <table v-else class="data-table">
      <thead>
        <tr>
          <th>Mandant</th>
          <th>Status</th>
          <th>Teams</th>
          <th>Mitglieder</th>
          <th>Workspaces</th>
          <th>Mandanten-Admins</th>
          <th class="cell-right">Aktionen</th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="t in filteredTenants" :key="t.id">
          <td>
            <router-link
              :to="{ name: 'platform-admin-tenant-detail', params: { tenantId: t.id, tab: 'teams' } }"
              class="tenant-name-link"
            >
              {{ t.name }}
            </router-link>
          </td>
          <td>
            <span class="badge" :class="t.isActive ? 'badge-archi' : 'badge-warning'">
              {{ t.isActive ? 'Aktiv' : 'Deaktiviert' }}
            </span>
          </td>
          <td>{{ t.teamCount }}</td>
          <td>{{ t.memberCount }}</td>
          <td>{{ t.workspaceCount }}</td>
          <td>{{ t.adminCount }}</td>
          <td class="cell-right">
            <div class="row-actions">
              <button
                type="button"
                class="btn btn-secondary btn-xs"
                @click="openTenantDetail(t.id)"
              >
                <ArrowRight :size="13" /> Verwalten
              </button>
              <ShellMenu
                :label="`Aktionen für ${t.name}`"
                align="right"
                floating
                trigger-class="icon-btn"
                :disabled="busyTenantId === t.id"
              >
                <template #trigger>
                  <MoreHorizontal :size="15" />
                </template>
                <template #default="{ close }">
                  <button
                    type="button"
                    role="menuitem"
                    class="shell-menu-item"
                    @click="close(); openTenantDetail(t.id)"
                  >
                    <ArrowRight :size="14" /> Verwalten
                  </button>
                  <button
                    type="button"
                    role="menuitem"
                    class="shell-menu-item"
                    @click="runTenantAction(t, 'rename', close)"
                  >
                    <Pencil :size="14" /> Umbenennen
                  </button>
                  <button
                    type="button"
                    role="menuitem"
                    class="shell-menu-item"
                    @click="runTenantAction(t, 'export', close)"
                  >
                    <Download :size="14" /> Als JSON exportieren
                  </button>
                  <button
                    type="button"
                    role="menuitem"
                    class="shell-menu-item"
                    @click="runTenantAction(t, 'export-archimate', close)"
                  >
                    <FileCode2 :size="14" /> Als ArchiMate-XML exportieren
                  </button>
                  <button
                    type="button"
                    role="menuitem"
                    class="shell-menu-item"
                    @click="close(); archiMateImportTenant = t"
                  >
                    <Upload :size="14" /> ArchiMate-XML importieren …
                  </button>
                  <div class="shell-menu-sep" role="separator" />
                  <button
                    type="button"
                    role="menuitem"
                    class="shell-menu-item"
                    @click="runTenantAction(t, 'status', close)"
                  >
                    <Power :size="14" /> {{ t.isActive ? 'Deaktivieren' : 'Reaktivieren' }}
                  </button>
                  <button
                    type="button"
                    role="menuitem"
                    class="shell-menu-item danger-menu-item"
                    @click="runTenantAction(t, 'delete', close)"
                  >
                    <Trash2 :size="14" /> Löschen
                  </button>
                </template>
              </ShellMenu>
            </div>
          </td>
        </tr>
      </tbody>
    </table>

    <TenantJsonImportModal
      v-if="showImportModal"
      @close="showImportModal = false"
      @imported="emit('reload')"
    />

    <TenantArchiMateImportModal
      v-if="archiMateImportTenant"
      :tenant-id="archiMateImportTenant.id"
      :tenant-name="archiMateImportTenant.name"
      @close="archiMateImportTenant = null"
      @imported="emit('reload')"
    />

    <!-- Create Tenant Modal -->
    <div v-if="showCreateModal" class="modal-backdrop" @click.self="showCreateModal = false">
      <div class="modal-card">
        <div class="modal-header">
          <h3 class="modal-title"><Building2 :size="17" /> Neuen Mandanten anlegen</h3>
          <button class="icon-btn" type="button" aria-label="Schliessen" @click="showCreateModal = false">
            <X :size="16" />
          </button>
        </div>
        <form @submit.prevent="handleCreateTenant">
          <div class="modal-body">
            <p class="box-sub" style="margin-top: 0">
              Mandanten trennen Teams, Workspaces und Benutzerzugriffe vollständig voneinander.
            </p>
            <div class="form-group">
              <label class="form-label" for="new-tenant-name">Mandantenname *</label>
              <input
                id="new-tenant-name"
                v-model.trim="newTenantName"
                type="text"
                maxlength="200"
                class="form-input"
                placeholder="z. B. Tochtergesellschaft Nord"
                required
              />
            </div>
            <div class="form-group">
              <label class="form-label" for="new-tenant-admin">Initialer Mandanten-Admin *</label>
              <select id="new-tenant-admin" v-model="newTenantAdminId" class="form-select" required>
                <option disabled value="">Aktiven Benutzer auswählen …</option>
                <option v-for="u in activeUsers" :key="u.id" :value="u.id">
                  {{ u.displayName }} ({{ u.email }})
                </option>
              </select>
            </div>
          </div>
          <div class="modal-footer">
            <button class="btn btn-secondary" type="button" @click="showCreateModal = false">Abbrechen</button>
            <button
              class="btn btn-primary"
              type="submit"
              :disabled="!newTenantName || !newTenantAdminId || creatingTenant"
            >
              {{ creatingTenant ? 'Wird angelegt …' : 'Mandant anlegen' }}
            </button>
          </div>
        </form>
      </div>
    </div>
  </section>
</template>

<style scoped>
.tenants-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  margin-bottom: 12px;
}

.tenants-filters {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  flex: 1;
}

.search-field {
  position: relative;
  display: inline-flex;
  align-items: center;
  min-width: 220px;
  max-width: 300px;
  flex: 1;
}

.search-field > svg {
  position: absolute;
  left: 10px;
  color: var(--text-muted);
  pointer-events: none;
}

.search-input {
  padding-left: 30px;
}

.status-select {
  width: auto;
  min-width: 150px;
}

.tenants-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.tenant-name-link {
  font-weight: 700;
  color: var(--text-primary);
  text-decoration: none;
}

.tenant-name-link:hover {
  color: var(--accent);
  text-decoration: underline;
}

.row-actions {
  display: inline-flex;
  align-items: center;
  justify-content: flex-end;
  gap: 6px;
}

.danger-menu-item {
  color: var(--danger);
}
</style>
