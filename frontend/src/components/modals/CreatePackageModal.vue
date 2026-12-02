<script setup lang="ts">
import { computed, ref } from 'vue'
import { X, FolderPlus } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'

const props = defineProps<{
  modelRootId: string
  parentPackageId?: string | null
}>()

const emit = defineEmits<{ close: [] }>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const name = ref('')
const description = ref('')
const ownerTeamId = ref<string>('')
const submitting = ref(false)
const errorMsg = ref('')

const canAssignOwnerTeam = computed(
  () => workspace.canManageProject && workspace.participatingTeams.length > 0,
)

const inheritedOwnerLabel = computed(() => {
  if (!props.parentPackageId) return 'Offen (alle mit der Rolle Bearbeiten)'
  const eff = workspace.getEffectivePackageOwner(props.parentPackageId)
  return eff.teamName ? `Vererbt: ${eff.teamName}` : 'Offen (alle mit der Rolle Bearbeiten)'
})

const parentLabel = computed(() => {
  if (props.parentPackageId) {
    return workspace.getPackagePathLabel(props.parentPackageId)
  }
  const root = workspace.modelRootById.get(props.modelRootId)
  return root ? root.name : 'Modell'
})

async function submit() {
  if (!name.value.trim()) {
    errorMsg.value = 'Bitte einen Package-Namen angeben.'
    return
  }
  submitting.value = true
  errorMsg.value = ''
  try {
    await workspace.createPackage({
      modelRootId: props.modelRootId,
      parentPackageId: props.parentPackageId ?? null,
      name: name.value.trim(),
      description: description.value.trim() || undefined,
      ownerTeamId: ownerTeamId.value || null,
    })
    toast.success(`Package „${name.value.trim()}“ angelegt.`)
    emit('close')
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : 'Package konnte nicht angelegt werden.'
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('close')">
    <div class="modal-card">
      <div class="modal-header">
        <h3 class="modal-title">
          <FolderPlus :size="18" />
          Neues Package anlegen
        </h3>
        <button class="icon-btn" type="button" @click="emit('close')">
          <X :size="17" />
        </button>
      </div>

      <form @submit.prevent="submit">
        <div class="modal-body">
          <div v-if="errorMsg" class="alert-error">{{ errorMsg }}</div>

          <div class="alert-info">
            Übergeordneter Kontext: <strong>{{ parentLabel }}</strong>
          </div>

          <div class="form-group">
            <label class="form-label" for="pkg-name">Package-Name *</label>
            <input
              id="pkg-name"
              v-model="name"
              type="text"
              class="form-input"
              placeholder="z. B. Energiehandel, Kern-Services, Sichten"
              autofocus
              required
            />
          </div>

          <div v-if="canAssignOwnerTeam" class="form-group">
            <label class="form-label" for="pkg-owner-team">Abteilung (Pflegehoheit)</label>
            <select id="pkg-owner-team" v-model="ownerTeamId" class="form-select">
              <option value="">{{ inheritedOwnerLabel }}</option>
              <option v-for="team in workspace.participatingTeams" :key="team.id" :value="team.id">
                {{ team.name }}
              </option>
            </select>
          </div>

          <div class="form-group">
            <label class="form-label" for="pkg-desc">Beschreibung</label>
            <textarea
              id="pkg-desc"
              v-model="description"
              class="form-textarea"
              placeholder="Optionale Beschreibung des fachlichen oder technischen Packages …"
            />
          </div>
        </div>

        <div class="modal-footer">
          <button class="btn btn-secondary" type="button" @click="emit('close')">Abbrechen</button>
          <button class="btn btn-primary" type="submit" :disabled="submitting">
            {{ submitting ? 'Wird angelegt …' : 'Package anlegen' }}
          </button>
        </div>
      </form>
    </div>
  </div>
</template>
