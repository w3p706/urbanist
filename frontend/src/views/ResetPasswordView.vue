<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { AlertTriangle, ArrowLeft, CheckCircle2, KeyRound } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import type { ResetPasswordPreviewDto } from '@/types/models'

const route = useRoute()
const router = useRouter()
const toast = useToastStore()

const token = computed(() => (typeof route.query.token === 'string' ? route.query.token.trim() : ''))

const loading = ref(true)
const loadError = ref('')
const preview = ref<ResetPasswordPreviewDto | null>(null)

const newPassword = ref('')
const confirmPassword = ref('')
const submitting = ref(false)
const submitError = ref('')
const done = ref(false)

onMounted(async () => {
  if (!token.value) {
    loadError.value = 'Kein Reset-Token in der URL gefunden.'
    loading.value = false
    return
  }

  try {
    preview.value = await api.inspectResetPasswordToken(token.value)
  } catch (err) {
    loadError.value =
      err instanceof Error ? err.message : 'Der Link zum Zurücksetzen ist ungültig oder abgelaufen.'
  } finally {
    loading.value = false
  }
})

async function handleSubmit() {
  submitError.value = ''
  if (newPassword.value.length < 8) {
    submitError.value = 'Das neue Passwort muss mindestens 8 Zeichen lang sein.'
    return
  }
  if (newPassword.value !== confirmPassword.value) {
    submitError.value = 'Die Passwörter stimmen nicht überein.'
    return
  }

  submitting.value = true
  try {
    await api.resetPassword(token.value, newPassword.value)
    done.value = true
    toast.success('Passwort wurde erfolgreich aktualisiert.')
  } catch (err) {
    submitError.value =
      err instanceof Error ? err.message : 'Passwort konnte nicht zurückgesetzt werden.'
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="reset-page">
    <div class="reset-card">
      <div class="brand-head">
        <div class="brand-logo">
          <img src="/logo.svg" alt="Urbanist" class="brand-logo-img" />
        </div>
        <div>
          <h1 class="brand-title">Urbanist</h1>
          <p class="brand-sub">Neues Passwort festlegen</p>
        </div>
      </div>

      <div v-if="loading" class="state-box">Link wird geprüft …</div>

      <div v-else-if="loadError" class="state-box">
        <AlertTriangle :size="24" class="err-icon" />
        <h3>Link ungültig</h3>
        <p>{{ loadError }}</p>
        <button class="btn btn-secondary" type="button" @click="router.push({ name: 'login' })">
          <ArrowLeft :size="14" /> Zur Anmeldung
        </button>
      </div>

      <div v-else-if="done" class="state-box">
        <CheckCircle2 :size="26" class="ok-icon" />
        <h3>Passwort gespeichert</h3>
        <p>Du kannst dich jetzt mit deinem neuen Passwort anmelden.</p>
        <button class="btn btn-primary" type="button" @click="router.push({ name: 'login' })">
          Zur Anmeldung
        </button>
      </div>

      <div v-else-if="preview">
        <div class="account-banner">
          <KeyRound :size="16" />
          <div>
            <strong>{{ preview.displayName }}</strong>
            <span>{{ preview.email }}</span>
          </div>
        </div>

        <form @submit.prevent="handleSubmit">
          <div v-if="submitError" class="alert-error">{{ submitError }}</div>

          <div class="form-group">
            <label class="form-label" for="rp-pass">Neues Passwort (mind. 8 Zeichen) *</label>
            <input
              id="rp-pass"
              v-model="newPassword"
              type="password"
              class="form-input"
              autocomplete="new-password"
              minlength="8"
              required
            />
          </div>

          <div class="form-group">
            <label class="form-label" for="rp-confirm">Passwort bestätigen *</label>
            <input
              id="rp-confirm"
              v-model="confirmPassword"
              type="password"
              class="form-input"
              autocomplete="new-password"
              minlength="8"
              required
            />
          </div>

          <button class="btn btn-primary submit-btn" type="submit" :disabled="submitting">
            {{ submitting ? 'Speichert …' : 'Neues Passwort speichern' }}
          </button>
        </form>
      </div>
    </div>
  </div>
</template>

<style scoped>
.reset-page {
  min-height: 100vh;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 24px;
  background: radial-gradient(circle at top left, #d8e9f3 0%, #f4f8fb 48%, #eef3f8 100%);
}

.reset-card {
  width: 100%;
  max-width: 440px;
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

.state-box {
  text-align: center;
  padding: 16px 8px;
  color: var(--text-secondary);
}

.state-box h3 {
  margin: 8px 0 6px;
  color: var(--text-primary);
}

.state-box p {
  margin: 0 0 16px;
  font-size: 13px;
}

.err-icon {
  color: var(--danger);
}

.ok-icon {
  color: #16a34a;
}

.account-banner {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 10px 12px;
  border-radius: 8px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  margin-bottom: 16px;
}

.account-banner div {
  display: flex;
  flex-direction: column;
  line-height: 1.25;
}

.account-banner strong {
  font-size: 13px;
}

.account-banner span {
  font-size: 11.5px;
  color: var(--text-muted);
}

.submit-btn {
  width: 100%;
  margin-top: 6px;
}
</style>
