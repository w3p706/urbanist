<script setup lang="ts">
import { computed, ref } from 'vue'
import { Search, ShieldCheck, ShieldOff, UserX, Users } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import type { AdminUserDto, TenantMemberDto } from '@/types/models'

const props = defineProps<{
  tenantId: string
  tenantName: string
  tenantMembers: TenantMemberDto[]
  platformUsers: AdminUserDto[]
}>()

const emit = defineEmits<{
  reload: []
}>()

const auth = useAuthStore()
const toast = useToastStore()

const searchQuery = ref('')
const roleFilter = ref<'all' | 'admins' | 'members'>('all')
const selectedAdminUserId = ref('')
const assigningAdmin = ref(false)
const updatingUserId = ref<string | null>(null)

const existingAdminIds = computed(
  () => new Set(props.tenantMembers.filter((m) => m.isTenantAdmin).map((m) => m.id)),
)

const assignableAdminUsers = computed(() =>
  props.platformUsers.filter((u) => u.isActive && !existingAdminIds.value.has(u.id)),
)

const filteredMembers = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  return props.tenantMembers.filter((m) => {
    if (roleFilter.value === 'admins' && !m.isTenantAdmin) return false
    if (roleFilter.value === 'members' && m.isTenantAdmin) return false
    if (!q) return true
    return m.displayName.toLowerCase().includes(q) || m.email.toLowerCase().includes(q)
  })
})

async function handleAssignAdmin() {
  if (!selectedAdminUserId.value || assigningAdmin.value) return
  assigningAdmin.value = true
  try {
    await api.setTenantAdmin(props.tenantId, selectedAdminUserId.value, true)
    selectedAdminUserId.value = ''
    toast.success('Mandanten-Admin zugewiesen.')
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Zuweisung fehlgeschlagen.')
  } finally {
    assigningAdmin.value = false
  }
}

async function handleToggleTenantAdmin(member: TenantMemberDto) {
  if (updatingUserId.value) return
  const next = !member.isTenantAdmin
  if (
    !next &&
    !window.confirm(`„${member.displayName}“ das Recht als Mandanten-Admin in „${props.tenantName}“ entziehen?`)
  ) {
    return
  }
  updatingUserId.value = member.id
  try {
    await api.setTenantAdmin(props.tenantId, member.id, next)
    toast.info(
      next
        ? `„${member.displayName}“ ist jetzt Mandanten-Admin.`
        : `Admin-Recht für „${member.displayName}“ entzogen.`,
    )
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Rolle konnte nicht geändert werden.')
  } finally {
    updatingUserId.value = null
  }
}

async function handleRemoveAccess(member: TenantMemberDto) {
  if (
    !window.confirm(
      `„${member.displayName}“ den Zugriff auf diesen Mandanten sowie alle zugehörigen Teams und Workspaces entziehen?`,
    )
  ) {
    return
  }
  updatingUserId.value = member.id
  try {
    await api.removeTenantMember(props.tenantId, member.id)
    toast.info(`Mandantenzugriff für „${member.displayName}“ entzogen.`)
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Zugriff konnte nicht entzogen werden.')
  } finally {
    updatingUserId.value = null
  }
}
</script>

<template>
  <div class="tenant-members-stack">
    <section v-if="auth.isSuperAdmin" class="panel-box">
      <h3 class="box-title"><ShieldCheck :size="15" /> Mandanten-Admin zuweisen</h3>
      <p class="box-sub">
        Mandanten-Admins verwalten Teams, Einladungen und Mitglieder von
        <strong>{{ tenantName }}</strong> eigenständig.
      </p>
      <form class="inline-form" @submit.prevent="handleAssignAdmin">
        <select v-model="selectedAdminUserId" class="form-select" aria-label="Benutzer als Mandanten-Admin auswählen" required>
          <option disabled value="">Aktiven Benutzer auswählen …</option>
          <option v-for="u in assignableAdminUsers" :key="u.id" :value="u.id">
            {{ u.displayName }} ({{ u.email }})
          </option>
        </select>
        <button
          class="btn btn-primary btn-sm"
          type="submit"
          :disabled="!selectedAdminUserId || assigningAdmin"
        >
          <ShieldCheck :size="14" />
          {{ assigningAdmin ? 'Wird zugewiesen …' : 'Als Mandanten-Admin zuweisen' }}
        </button>
      </form>
    </section>

    <section class="panel-box">
      <div class="section-head">
        <div>
          <h3 class="box-title">
            <Users :size="15" /> Mitglieder &amp; Zugriff ({{ tenantMembers.length }})
          </h3>
          <p class="box-sub" style="margin-bottom: 0">
            Alle Personen mit Zugriff auf diesen Mandanten. Beim Entziehen des Zugriffs wird die Person aus allen
            Teams dieses Mandanten entfernt.
          </p>
        </div>
      </div>

      <div class="filter-bar">
        <label class="search-field">
          <Search :size="14" />
          <input
            v-model="searchQuery"
            type="search"
            class="form-input search-input"
            placeholder="Name oder E-Mail suchen …"
            aria-label="Mitglieder suchen"
          />
        </label>
        <select v-model="roleFilter" class="form-select filter-select" aria-label="Rollenfilter">
          <option value="all">Alle ({{ tenantMembers.length }})</option>
          <option value="admins">Mandanten-Admins</option>
          <option value="members">Mitglieder</option>
        </select>
      </div>

      <div v-if="filteredMembers.length === 0" class="empty-hint">
        Keine passenden Personen gefunden.
      </div>

      <table v-else class="data-table">
        <thead>
          <tr>
            <th>Name</th>
            <th>E-Mail</th>
            <th>Mandanten-Rolle</th>
            <th />
          </tr>
        </thead>
        <tbody>
          <tr v-for="member in filteredMembers" :key="member.id">
            <td><strong>{{ member.displayName }}</strong></td>
            <td>{{ member.email }}</td>
            <td>
              <span class="badge" :class="member.isTenantAdmin ? 'badge-archi' : 'badge-neutral'">
                {{ member.isTenantAdmin ? 'Mandanten-Admin' : 'Mitglied' }}
              </span>
            </td>
            <td class="cell-right">
              <div class="cell-actions-inline">
                <template v-if="auth.isSuperAdmin">
                  <button
                    class="btn btn-ghost btn-xs"
                    type="button"
                    :disabled="updatingUserId === member.id"
                    @click="handleToggleTenantAdmin(member)"
                  >
                    <ShieldOff v-if="member.isTenantAdmin" :size="13" />
                    <ShieldCheck v-else :size="13" />
                    {{ member.isTenantAdmin ? 'Admin-Recht entziehen' : 'Zum Mandanten-Admin ernennen' }}
                  </button>
                  <button
                    class="btn btn-ghost btn-xs danger-text"
                    type="button"
                    :disabled="updatingUserId === member.id"
                    @click="handleRemoveAccess(member)"
                  >
                    <UserX :size="13" /> Zugriff entziehen
                  </button>
                </template>
                <template v-else>
                  <button
                    v-if="!member.isTenantAdmin"
                    class="btn btn-ghost btn-xs danger-text"
                    type="button"
                    :disabled="updatingUserId === member.id"
                    @click="handleRemoveAccess(member)"
                  >
                    <UserX :size="13" /> Zugriff entziehen
                  </button>
                  <span v-else class="muted-text">Nur Super Admin</span>
                </template>
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </section>
  </div>
</template>

<style scoped>
.tenant-members-stack {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.filter-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  margin-bottom: 10px;
}

.search-field {
  position: relative;
  display: inline-flex;
  align-items: center;
  flex: 1;
  min-width: 220px;
  max-width: 340px;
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

.filter-select {
  width: auto;
  min-width: 170px;
}

.cell-actions-inline {
  display: inline-flex;
  align-items: center;
  justify-content: flex-end;
  gap: 6px;
  flex-wrap: wrap;
}

.danger-text {
  color: var(--danger);
}
</style>
