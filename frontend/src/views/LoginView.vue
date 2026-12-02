<script setup lang="ts">
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import {
  ArrowLeft,
  Eye,
  EyeOff,
  MailCheck,
  ShieldCheck,
  Sparkles,
} from 'lucide-vue-next'
import { api } from '@/services/api'
import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import { isSafeRedirectPath } from '@/utils/viewShare'
import { APP_VERSION, APP_VERSION_TOOLTIP } from '@/utils/appVersion'

const auth = useAuthStore()
const toast = useToastStore()
const router = useRouter()
const route = useRoute()

const showDemoCredentials = import.meta.env.DEV

const mode = ref<'login' | 'forgot'>('login')
const email = ref('')
const password = ref('')
const showPassword = ref(false)
const submitting = ref(false)
const errorMsg = ref('')
const forgotSent = ref(false)

function fillDemo(demoEmail: string, demoPassword = 'Demo1234!') {
  mode.value = 'login'
  email.value = demoEmail
  password.value = demoPassword
  errorMsg.value = ''
}

function openForgotMode() {
  mode.value = 'forgot'
  errorMsg.value = ''
  forgotSent.value = false
}

function backToLogin() {
  mode.value = 'login'
  errorMsg.value = ''
  forgotSent.value = false
}

async function handleSubmit() {
  errorMsg.value = ''
  submitting.value = true
  try {
    if (mode.value === 'login') {
      await auth.login(email.value, password.value)
      toast.success(`Willkommen zurück, ${auth.user?.displayName}!`)
      const redirect = isSafeRedirectPath(route.query.redirect) ? route.query.redirect : '/projects'
      await router.push(redirect)
    } else {
      await api.forgotPassword(email.value.trim())
      forgotSent.value = true
    }
  } catch (err) {
    errorMsg.value =
      err instanceof Error
        ? err.message
        : mode.value === 'login'
          ? 'Anmeldung fehlgeschlagen. Bitte Zugangsdaten prüfen.'
          : 'Anfrage konnte nicht verarbeitet werden.'
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="auth-page">
    <div class="auth-bg" aria-hidden="true"></div>

    <div class="auth-shell">
      <div class="auth-card">
        <div class="brand-head">
          <img src="/logo.svg" alt="Urbanist" class="brand-logo-img" />
          <div class="brand-wordmark">
            <span class="brand-title">Urbanist</span>
            <span class="brand-tagline">Enterprise Architecture</span>
          </div>
        </div>

        <template v-if="mode === 'login'">
          <div class="auth-intro">
            <h1 class="auth-heading">Anmelden</h1>
            <p class="auth-lead">Melde dich bei deinem Workspace an.</p>
          </div>

          <form class="auth-form" @submit.prevent="handleSubmit">
            <div v-if="errorMsg" class="alert-error">{{ errorMsg }}</div>

            <div class="form-group">
              <label class="form-label" for="auth-email">E-Mail-Adresse</label>
              <input
                id="auth-email"
                v-model="email"
                type="email"
                class="form-input auth-input"
                placeholder="name@unternehmen.de"
                autocomplete="email"
                required
              />
            </div>

            <div class="form-group auth-pass-group">
              <label class="form-label" for="auth-pass">Passwort</label>
              <div class="pass-input-wrap">
                <input
                  id="auth-pass"
                  v-model="password"
                  :type="showPassword ? 'text' : 'password'"
                  class="form-input auth-input pass-input"
                  placeholder="••••••••"
                  autocomplete="current-password"
                  required
                />
                <button
                  type="button"
                  class="pass-toggle-btn"
                  :aria-label="showPassword ? 'Passwort verbergen' : 'Passwort anzeigen'"
                  :title="showPassword ? 'Passwort verbergen' : 'Passwort anzeigen'"
                  @click="showPassword = !showPassword"
                >
                  <EyeOff v-if="showPassword" :size="16" />
                  <Eye v-else :size="16" />
                </button>
              </div>
            </div>

            <div class="auth-meta-row">
              <button class="forgot-link" type="button" @click="openForgotMode">
                Passwort vergessen?
              </button>
            </div>

            <button class="btn btn-primary submit-btn" type="submit" :disabled="submitting">
              {{ submitting ? 'Bitte warten …' : 'Anmelden' }}
            </button>
          </form>

          <p class="provision-hint">
            Zugang mit provisioniertem Konto oder über einen Team-Einladungslink.
          </p>
        </template>

        <template v-else>
          <div class="auth-intro">
            <h1 class="auth-heading">Passwort zurücksetzen</h1>
            <p class="auth-lead">
              Gib deine E-Mail-Adresse ein, um einen Link zum Zurücksetzen zu erhalten.
            </p>
          </div>

          <div v-if="forgotSent" class="sent-box">
            <MailCheck :size="24" class="sent-icon" />
            <h2>Anfrage versendet</h2>
            <p>
              Falls ein aktives Konto für <strong>{{ email }}</strong> existiert, wurde eine E-Mail
              mit einem Link zum Zurücksetzen des Passworts versendet.
            </p>
            <button class="btn btn-secondary submit-btn" type="button" @click="backToLogin">
              <ArrowLeft :size="14" /> Zurück zur Anmeldung
            </button>
          </div>

          <form v-else class="auth-form" @submit.prevent="handleSubmit">
            <div v-if="errorMsg" class="alert-error">{{ errorMsg }}</div>

            <div class="form-group">
              <label class="form-label" for="forgot-email">E-Mail-Adresse</label>
              <input
                id="forgot-email"
                v-model="email"
                type="email"
                class="form-input auth-input"
                placeholder="name@unternehmen.de"
                autocomplete="email"
                required
              />
            </div>

            <button class="btn btn-primary submit-btn" type="submit" :disabled="submitting">
              {{ submitting ? 'Wird angefordert …' : 'Reset-Link anfordern' }}
            </button>

            <button class="btn btn-ghost back-btn" type="button" @click="backToLogin">
              <ArrowLeft :size="14" /> Zurück zur Anmeldung
            </button>
          </form>
        </template>

        <!-- Demo box only visible in local development builds (import.meta.env.DEV) -->
        <div v-if="showDemoCredentials && mode === 'login'" class="demo-box">
          <div class="demo-head">
            <Sparkles :size="13" />
            <span>Demo-Zugänge (nur Entwicklungsumgebung)</span>
          </div>
          <div class="demo-buttons">
            <button
              type="button"
              class="demo-btn"
              @click="fillDemo('alice@example.com', 'Demo1234!')"
            >
              <span class="demo-avatar avatar-a">AW</span>
              <span class="demo-info">
                <strong>Alice Weber</strong>
                <span>Bearbeiten · Demo-Team</span>
              </span>
            </button>
            <button
              type="button"
              class="demo-btn"
              @click="fillDemo('bob@example.com', 'Demo1234!')"
            >
              <span class="demo-avatar avatar-b">BK</span>
              <span class="demo-info">
                <strong>Bob Klein</strong>
                <span>Bearbeiten · Demo-Team</span>
              </span>
            </button>
          </div>
          <button
            type="button"
            class="demo-btn demo-admin-btn"
            @click="fillDemo('admin@example.com', 'Admin1234!')"
          >
            <span class="demo-avatar avatar-admin">
              <ShieldCheck :size="14" />
            </span>
            <span class="demo-info">
              <strong>System Admin (Super Admin)</strong>
              <span>admin@example.com · Teams &amp; Einladungen verwalten</span>
            </span>
          </button>
          <p class="demo-hint">
            Sitzungen werden pro Tab in <code>sessionStorage</code> gespeichert – ideal zum parallelen
            Testen mehrerer Rollen nebeneinander.
          </p>
        </div>
      </div>

      <footer class="auth-footer">
        <span :title="APP_VERSION_TOOLTIP">{{ APP_VERSION }}</span>
      </footer>
    </div>
  </div>
</template>

<style scoped>
.auth-page {
  position: relative;
  min-height: 100vh;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 28px 20px;
  overflow: hidden;
  background: #dcebf5;
}

.auth-bg {
  position: fixed;
  inset: 0;
  z-index: 0;
  pointer-events: none;
  background: url('@/assets/login-bg.webp') center center / cover no-repeat;
}

.auth-shell {
  position: relative;
  z-index: 2;
  width: 100%;
  max-width: 424px;
  display: flex;
  flex-direction: column;
  align-items: center;
}

.auth-card {
  width: 100%;
  background: rgba(255, 255, 255, 0.94);
  backdrop-filter: blur(14px) saturate(125%);
  -webkit-backdrop-filter: blur(14px) saturate(125%);
  border: 1px solid rgba(255, 255, 255, 0.96);
  border-radius: 12px;
  box-shadow:
    0 20px 50px rgba(24, 28, 32, 0.1),
    0 2px 10px rgba(24, 28, 32, 0.05);
  padding: 36px 36px 32px;
}

.brand-head {
  display: flex;
  align-items: center;
  gap: 13px;
  margin-bottom: 24px;
}

.brand-logo-img {
  width: 40px;
  height: auto;
  display: block;
  flex-shrink: 0;
}

.brand-wordmark {
  display: flex;
  flex-direction: column;
  gap: 1px;
}

.brand-title {
  font-size: 19px;
  font-weight: 600;
  letter-spacing: -0.015em;
  line-height: 1.15;
  color: var(--text-primary);
}

.brand-tagline {
  font-size: 9.5px;
  font-weight: 500;
  text-transform: uppercase;
  letter-spacing: 0.14em;
  color: var(--text-muted);
}

.auth-intro {
  margin-bottom: 22px;
}

.auth-heading {
  margin: 0 0 4px;
  font-size: 24px;
  font-weight: 600;
  letter-spacing: -0.015em;
  line-height: 1.25;
  color: var(--text-primary);
}

.auth-lead {
  margin: 0;
  font-size: 13.5px;
  color: var(--text-secondary);
}

.auth-form :deep(.form-label) {
  font-size: 12px;
  font-weight: 500;
  letter-spacing: 0.01em;
  color: var(--text-primary);
}

.auth-input {
  height: 40px;
  padding: 8px 12px;
  background: #ffffff;
  border-color: rgba(24, 28, 32, 0.16);
  border-radius: 6px;
  font-size: 13.5px;
}

.auth-input::placeholder {
  color: #8c99a6;
}

.auth-pass-group {
  margin-bottom: 10px;
}

.pass-input-wrap {
  position: relative;
  display: flex;
  align-items: center;
}

.pass-input {
  padding-right: 38px;
}

.pass-toggle-btn {
  position: absolute;
  right: 6px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 30px;
  height: 30px;
  padding: 0;
  border: none;
  border-radius: 5px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
  transition: color 0.14s ease, background 0.14s ease;
}

.pass-toggle-btn:hover {
  color: var(--text-primary);
  background: var(--bg-subtle);
}

.auth-meta-row {
  display: flex;
  justify-content: flex-end;
  margin-bottom: 18px;
}

.forgot-link {
  border: none;
  background: transparent;
  padding: 0;
  font-size: 12px;
  font-weight: 500;
  color: var(--accent);
  cursor: pointer;
}

.forgot-link:hover {
  color: var(--accent-hover);
  text-decoration: underline;
}

.submit-btn {
  width: 100%;
  height: 42px;
  padding: 0 16px;
  font-size: 14px;
  font-weight: 600;
  border-radius: 6px;
}

.back-btn {
  width: 100%;
  margin-top: 8px;
  height: 38px;
}

.provision-hint {
  margin: 16px 0 0;
  text-align: center;
  font-size: 11.5px;
  line-height: 1.45;
  color: var(--text-muted);
}

.sent-box {
  text-align: center;
  padding: 8px 4px 2px;
}

.sent-icon {
  color: var(--accent);
  margin-bottom: 8px;
}

.sent-box h2 {
  margin: 0 0 6px;
  font-size: 16px;
  font-weight: 600;
  color: var(--text-primary);
}

.sent-box p {
  margin: 0 0 18px;
  font-size: 13px;
  color: var(--text-secondary);
}

.demo-box {
  margin-top: 22px;
  padding-top: 18px;
  border-top: 1px solid var(--border);
}

.demo-head {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
  margin-bottom: 10px;
}

.demo-buttons {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
  margin-bottom: 8px;
}

.demo-btn {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 8px 9px;
  border-radius: 6px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  cursor: pointer;
  text-align: left;
  transition: border-color 0.14s ease, background 0.14s ease;
}

.demo-admin-btn {
  width: 100%;
}

.demo-btn:hover {
  border-color: var(--accent);
  background: var(--accent-soft);
}

.demo-avatar {
  width: 28px;
  height: 28px;
  border-radius: 999px;
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: 11px;
  font-weight: 600;
  color: #ffffff;
  flex-shrink: 0;
}

.avatar-a {
  background: var(--accent);
}

.avatar-b {
  background: #4e5e67;
}

.avatar-admin {
  background: var(--primary);
}

.demo-info {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.demo-info strong {
  font-size: 12px;
  font-weight: 600;
  color: var(--text-primary);
}

.demo-info span {
  font-size: 10.5px;
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.demo-hint {
  margin: 10px 0 0;
  font-size: 11px;
  color: var(--text-muted);
}

.demo-hint code {
  font-family: var(--font-mono);
  font-size: 10.5px;
}

.auth-footer {
  margin-top: 18px;
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 8px;
  font-size: 11.5px;
  color: rgba(24, 28, 32, 0.58);
}

@media (max-width: 480px) {
  .auth-card {
    padding: 28px 22px 24px;
  }

  .demo-buttons {
    grid-template-columns: 1fr;
  }
}
</style>
