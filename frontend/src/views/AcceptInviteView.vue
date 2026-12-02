<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { MailCheck, AlertTriangle, ArrowLeft, Shield } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import { TEAM_ROLE_LABELS, type InvitationPreviewDto } from '@/types/models'

const route = useRoute()
const router = useRouter()
const auth = useAuthStore()
const toast = useToastStore()

const token = computed(() => (typeof route.query.token === 'string' ? route.query.token.trim() : ''))

const loading = ref(true)
const loadError = ref('')
const preview = ref<InvitationPreviewDto | null>(null)

const displayName = ref('')
const password = ref('')
const confirmPassword = ref('')
const submitting = ref(false)
const submitError = ref('')

const isSignedInAsInvitedUser = computed(
  () =>
    Boolean(
      auth.isAuthenticated &&
        preview.value &&
        auth.user?.email.toLowerCase() === preview.value.email.toLowerCase(),
    ),
)

onMounted(async () => {
  if (!token.value) {
    loadError.value = 'Kein Einladungs-Token in der URL gefunden.'
    loading.value = false
    return
  }

  try {
    preview.value = await api.inspectInvitation(token.value)
  } catch (err) {
    loadError.value =
      err instanceof Error ? err.message : 'Der Einladungslink ist ungültig oder abgelaufen.'
  } finally {
    loading.value = false
  }
})

async function handleAccept() {
  if (!preview.value) return
  submitError.value = ''

  if (!preview.value.userAlreadyExists) {
    if (!displayName.value.trim()) {
      submitError.value = 'Bitte gib deinen Anzeigenamen ein.'
      return
    }
    if (password.value.length < 8) {
      submitError.value = 'Das Passwort muss mindestens 8 Zeichen lang sein.'
      return
    }
    if (password.value !== confirmPassword.value) {
      submitError.value = 'Die Passwörter stimmen nicht überein.'
      return
    }
  } else if (!isSignedInAsInvitedUser.value && !password.value) {
    submitError.value = 'Bitte gib zur Bestätigung dein bestehendes Konto-Passwort ein.'
    return
  }

  submitting.value = true
  try {
    const res = await api.acceptInvitation({
      token: token.value,
      displayName: preview.value.userAlreadyExists ? undefined : displayName.value.trim(),
      password: isSignedInAsInvitedUser.value ? undefined : password.value,
    })

    auth.applyAuthResponse(res)
    auth.setActiveTeamId(preview.value.teamId)
    toast.success(`Willkommen im Team „${preview.value.teamName}“!`)
    await router.push({ name: 'projects' })
  } catch (err) {
    submitError.value =
      err instanceof Error ? err.message : 'Einladung konnte nicht angenommen werden.'
  } finally {
    submitting.value = false
  }
}

function formatDate(iso: string) {
  try {
    return new Intl.DateTimeFormat('de-DE', {
      dateStyle: 'medium',
      timeStyle: 'short',
    }).format(new Date(iso))
  } catch {
    return iso
  }
}
</script>

<template>
  <div class="invite-page">
    <div class="invite-card">
      <div class="brand-head">
        <div class="brand-logo">
          <img src="/logo.svg" alt="Urbanist" class="brand-logo-img" />
        </div>
        <div>
          <h1 class="brand-title">Urbanist</h1>
          <p class="brand-sub">Team-Einladung annehmen</p>
        </div>
      </div>

      <div v-if="loading" class="state-box">Einladungslink wird geprüft …</div>

      <div v-else-if="loadError" class="error-state">
        <div class="error-icon">
          <AlertTriangle :size="24" />
        </div>
        <h3>Einladung ungültig</h3>
        <p>{{ loadError }}</p>
        <button class="btn btn-secondary" type="button" @click="router.push({ name: 'login' })">
          <ArrowLeft :size="14" /> Zur Anmeldung
        </button>
      </div>

      <div v-else-if="preview">
        <div class="invite-summary">
          <div class="summary-icon">
            <MailCheck :size="18" />
          </div>
          <div class="summary-details">
            <div class="summary-team">{{ preview.teamName }}</div>
            <div class="summary-meta">
              <span>{{ preview.email }}</span>
              <span class="role-chip">
                <Shield :size="11" /> {{ TEAM_ROLE_LABELS[preview.role] }}
              </span>
            </div>
            <div class="summary-exp">Gültig bis: {{ formatDate(preview.expiresAt) }}</div>
          </div>
        </div>

        <form class="invite-form" @submit.prevent="handleAccept">
          <div v-if="submitError" class="alert-error">{{ submitError }}</div>

          <template v-if="!preview.userAlreadyExists">
            <p class="form-intro">
              Erstelle jetzt dein Benutzerkonto, um dem Team beizutreten.
            </p>

            <div class="form-group">
              <label class="form-label" for="inv-name">Anzeigename *</label>
              <input
                id="inv-name"
                v-model="displayName"
                type="text"
                class="form-input"
                placeholder="z. B. Clara Hoffmann"
                required
              />
            </div>

            <div class="form-group">
              <label class="form-label" for="inv-pass">Passwort (mind. 8 Zeichen) *</label>
              <input
                id="inv-pass"
                v-model="password"
                type="password"
                class="form-input"
                autocomplete="new-password"
                minlength="8"
                required
              />
            </div>

            <div class="form-group">
              <label class="form-label" for="inv-pass-confirm">Passwort bestätigen *</label>
              <input
                id="inv-pass-confirm"
                v-model="confirmPassword"
                type="password"
                class="form-input"
                autocomplete="new-password"
                minlength="8"
                required
              />
            </div>
          </template>

          <template v-else-if="isSignedInAsInvitedUser">
            <p class="form-intro">
              Du bist bereits als <strong>{{ auth.user?.displayName }}</strong> angemeldet. Klicke
              auf den Button, um dem Team <strong>{{ preview.teamName }}</strong> beizutreten.
            </p>
          </template>

          <template v-else>
            <p class="form-intro">
              Für <strong>{{ preview.email }}</strong> existiert bereits ein Konto. Bestätige dein
              Passwort, um dem Team <strong>{{ preview.teamName }}</strong> beizutreten.
            </p>

            <div class="form-group">
              <label class="form-label" for="inv-existing-pass">Bestehendes Passwort *</label>
              <input
                id="inv-existing-pass"
                v-model="password"
                type="password"
                class="form-input"
                autocomplete="current-password"
                required
              />
            </div>
          </template>

          <button class="btn btn-primary submit-btn" type="submit" :disabled="submitting">
            {{
              submitting
                ? 'Wird verarbeitet …'
                : preview.userAlreadyExists
                  ? 'Team beitreten'
                  : 'Konto erstellen & Team beitreten'
            }}
          </button>
        </form>
      </div>
    </div>
  </div>
</template>

<style scoped>
.invite-page {
  min-height: 100vh;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 24px;
  background: radial-gradient(circle at top left, #d8e9f3 0%, #f4f8fb 48%, #eef3f8 100%);
}

.invite-card {
  width: 100%;
  max-width: 460px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 12px;
  box-shadow: var(--shadow-md);
  padding: 28px 30px;
}

.brand-head {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-bottom: 18px;
}

.brand-logo {
  width: 40px;
  height: 40px;
  display: flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
}

.brand-logo-img {
  width: 38px;
  height: auto;
  display: block;
}

.brand-title {
  margin: 0;
  font-size: 18px;
  font-weight: 700;
  letter-spacing: -0.015em;
}

.brand-sub {
  margin: 2px 0 0;
  font-size: 12px;
  color: var(--text-secondary);
}

.state-box,
.error-state {
  text-align: center;
  padding: 20px 8px;
  color: var(--text-secondary);
}

.error-icon {
  color: var(--danger);
  margin-bottom: 8px;
}

.error-state h3 {
  margin: 0 0 6px;
  color: var(--text-primary);
}

.error-state p {
  margin: 0 0 16px;
  font-size: 13px;
}

.invite-summary {
  display: flex;
  align-items: flex-start;
  gap: 12px;
  padding: 13px 14px;
  border-radius: 8px;
  background: var(--accent-soft);
  border: 1px solid #b5d5e8;
  margin-bottom: 18px;
}

.summary-icon {
  width: 34px;
  height: 34px;
  border-radius: 8px;
  background: var(--accent);
  color: #ffffff;
  display: flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
}

.summary-team {
  font-size: 15px;
  font-weight: 700;
  color: var(--text-primary);
}

.summary-meta {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
  font-size: 12.5px;
  color: var(--text-secondary);
  margin-top: 2px;
}

.role-chip {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 7px;
  border-radius: 999px;
  background: #ffffff;
  border: 1px solid #b5d5e8;
  font-size: 11px;
  font-weight: 600;
  color: var(--accent);
}

.summary-exp {
  font-size: 11px;
  color: var(--text-muted);
  margin-top: 4px;
}

.form-intro {
  margin: 0 0 14px;
  font-size: 13px;
  color: var(--text-secondary);
}

.submit-btn {
  width: 100%;
  margin-top: 6px;
}
</style>
