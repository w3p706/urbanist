<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Plus, Sparkles, Trash2, X } from 'lucide-vue-next'
import { useAiChatSession } from '@/composables/useAiChatSession'
import { useHomeChatSeed } from '@/composables/useHomeChatSeed'
import { useAuthStore } from '@/stores/auth'
import ChatComposer from '@/components/chat/ChatComposer.vue'
import ChatMessageList from '@/components/chat/ChatMessageList.vue'
import AiEntityCards from '@/components/chat/AiEntityCards.vue'
import type { AiChatFocusDto, AiChatToolCallDto, OwnedEntityKind } from '@/types/models'

/**
 * KI-Chat tab of the home page: one chat over all workspaces of the active tenant. The assistant picks the tools
 * itself; the role is checked per workspace on the server.
 */
const props = defineProps<{
  /** The tenant is settled; the chat only loads then. */
  ready: boolean
}>()

const router = useRouter()
const auth = useAuthStore()
const seedStore = useHomeChatSeed()

const messageListRef = ref<InstanceType<typeof ChatMessageList> | null>(null)
const composerRef = ref<InstanceType<typeof ChatComposer> | null>(null)

/** Reference the chat was opened from (AI icon); sent as context with every message of the thread. */
const focus = ref<AiChatFocusDto | null>(null)

const chat = useAiChatSession({
  scopeId: () => null,
  isReady: () => props.ready,
  // The role is capped per workspace on the server, so the switch is always offered.
  canUseMutations: () => true,
  buildContext: () => (focus.value ? { focus: focus.value } : null),
  preferredModel: () => readStoredModel(),
  rememberModel: (provider, modelId) => storeModel(provider, modelId),
})

chat.registerUiHooks({
  scrollToBottom: () => messageListRef.value?.scrollToBottom(),
  focusInput: () => composerRef.value?.focus(),
})

const MODEL_STORAGE_KEY = 'ea_home_chat_model'

function readStoredModel(): { provider: string | null; modelId: string | null } {
  try {
    const raw = window.localStorage.getItem(MODEL_STORAGE_KEY)
    if (raw) {
      const parsed = JSON.parse(raw) as { provider?: string; modelId?: string }
      return { provider: parsed.provider ?? null, modelId: parsed.modelId ?? null }
    }
  } catch {
    // storage unavailable: fall back to the system default
  }
  return { provider: null, modelId: null }
}

function storeModel(provider: string, modelId: string) {
  try {
    window.localStorage.setItem(MODEL_STORAGE_KEY, JSON.stringify({ provider, modelId }))
  } catch {
    // ignore
  }
}

const canEditAnywhere = computed(() => auth.memberships.some((m) => m.role === 'Editor'))
const canCommentAnywhere = computed(() => auth.memberships.some((m) => m.role === 'Editor' || m.role === 'Commenter'))

const starterPrompts = computed(() => {
  const prompts = [
    'Welche meiner Entitäten brauchen Aufmerksamkeit?',
    'Gib mir einen Überblick über die Lage meiner Architektur.',
    'Welche Applikationen oder Technologien laufen bald aus dem Support?',
  ]
  if (canEditAnywhere.value) {
    prompts.push('Welche Entitäten haben noch keinen Owner?')
  } else if (canCommentAnywhere.value) {
    prompts.push('Welche offenen Befunde sollte ich kommentieren?')
  }
  return prompts
})

const mutationLabel = computed(() =>
  chat.allowMutations.value ? (canEditAnywhere.value ? 'Änderungen erlaubt' : 'Kommentare erlaubt') : 'Nur Lesen',
)

function startFresh() {
  focus.value = null
  void chat.createNewThread()
}

async function selectThread(threadId: string) {
  focus.value = null
  await chat.selectThread(threadId)
}

/** An AI icon asked for a new thread with a reference chip and a prefilled question (sent only with Enter). */
async function consumeSeed() {
  const seed = seedStore.consume()
  if (!seed || !props.ready) return
  const created = await chat.createNewThread()
  if (!created) return
  focus.value = seed.focus
  chat.inputMessage.value = seed.prompt
  await nextTick()
  composerRef.value?.focus()
}

function openCard(kind: OwnedEntityKind, entityId: string, projectId: string) {
  void router.push({
    name: 'project-quality',
    params: { projectId, tab: 'ownership' },
    query: { entityId },
  })
  void kind
}

function canJump(call: AiChatToolCallDto): boolean {
  return !!call.projectId && !!call.targetId && (call.targetType === 'Element' || call.targetType === 'View')
}

function jump(call: AiChatToolCallDto) {
  if (!call.projectId || !call.targetId) return
  void router.push(
    call.targetType === 'Element'
      ? { name: 'workspace', params: { projectId: call.projectId }, query: { elementId: call.targetId } }
      : { name: 'workspace', params: { projectId: call.projectId } },
  )
}

onMounted(async () => {
  if (props.ready) {
    await chat.init()
    await consumeSeed()
  }
})

watch(
  () => props.ready,
  async (ready) => {
    if (ready && chat.scopeChanged()) {
      await chat.init()
      await consumeSeed()
    }
  },
)

// The AI icon was clicked while this tab is already open.
watch(
  () => seedStore.requestCounter.value,
  () => void consumeSeed(),
)

onBeforeUnmount(() => chat.dispose())
</script>

<template>
  <div class="home-chat">
    <aside class="hc-threads" aria-label="Gespeicherte Chats">
      <button type="button" class="btn btn-secondary btn-sm hc-new" :disabled="chat.isRunningJob.value" @click="startFresh">
        <Plus :size="14" /> Neuer Chat
      </button>
      <ul class="hc-list">
        <li
          v-for="t in chat.threads.value"
          :key="t.id"
          class="hc-item"
          :class="{ active: t.id === chat.activeThread.value?.id }"
        >
          <button type="button" class="hc-item-main" @click="selectThread(t.id)">
            <span class="hc-item-title">{{ t.title }}</span>
            <span class="hc-item-meta">{{ t.messageCount }} Nachr.</span>
          </button>
          <button
            type="button"
            class="hc-item-del"
            title="Chat löschen"
            aria-label="Chat löschen"
            @click="chat.deleteThread(t.id)"
          >
            <Trash2 :size="12" />
          </button>
        </li>
      </ul>
    </aside>

    <section class="hc-main" aria-label="KI-Chat über alle Workspaces">
      <ChatMessageList
        ref="messageListRef"
        :messages="chat.activeThread.value?.messages ?? null"
        :active-job="chat.activeJob.value"
        :is-running="chat.isRunningJob.value"
        :loading="chat.loadingThread.value || chat.loadingThreads.value"
        empty-title="KI-Chat für deine Architektur"
        :starter-prompts="starterPrompts"
        :starter-disabled="!chat.aiConfigured.value"
        :can-jump="canJump"
        @starter="(p: string) => chat.send(p)"
        @jump="jump"
      >
        <template #empty-text>
          Frage über alle Workspaces hinweg, die du lesen darfst. Die KI wählt die passenden Auswertungen selbst
          und zeigt konkrete Entitäten als Karten mit Aktionen.
        </template>
        <template #message-extra="{ message }">
          <AiEntityCards
            v-if="message.role === 'assistant' && message.cards?.length"
            :cards="message.cards"
            context="home"
            @open="openCard"
            @changed="chat.refreshActiveThread()"
          />
        </template>
      </ChatMessageList>

      <ChatComposer
        ref="composerRef"
        v-model="chat.inputMessage.value"
        v-model:selected-model-key="chat.selectedModelKey.value"
        v-model:reasoning-effort="chat.reasoningEffort.value"
        v-model:audience="chat.audienceOverride.value"
        :allow-mutations="chat.allowMutations.value"
        :can-use-mutations="true"
        write-kind="edit"
        :mutation-label="mutationLabel"
        mutation-title-on="Änderungen erlaubt: Die KI darf auf deinen Wunsch Felder pflegen und Kommentare erfassen, begrenzt durch deine Rolle im jeweiligen Workspace. Klicken für Nur-Lesen."
        mutation-title-off="Nur Lesen: Die KI nutzt ausschliesslich Lese-Tools. Klicken, um Änderungen zu erlauben."
        readonly-title="Mit der Rolle Lesen stehen ausschliesslich Lese-Tools zur Verfügung"
        :placeholder="
          focus
            ? 'Frage ergänzen und mit Enter senden …'
            : 'Frage über alle deine Workspaces stellen … (Enter = Senden, Shift+Enter = Umbruch)'
        "
        :is-running="chat.isRunningJob.value"
        :sending="chat.sending.value"
        :ai-status="chat.aiStatus.value"
        :grouped-models="chat.groupedModels.value"
        :model-count="chat.availableModels.value.length"
        :supports-thinking="!!chat.selectedModelObj.value?.supportsThinking"
        @update:allow-mutations="(v: boolean) => (chat.allowMutations.value = v)"
        @send="chat.send()"
        @cancel="chat.cancelRunningJob"
        @model-change="chat.handleModelChange"
        @reasoning-change="chat.handleReasoningChange"
        @audience-change="chat.handleAudienceChange"
      >
        <template #controls>
          <span v-if="focus" class="focus-chip" :title="`Bezug: ${focus.label}`">
            <Sparkles :size="11" />
            <span class="focus-chip-text">{{ focus.label }}</span>
            <button type="button" class="focus-chip-x" aria-label="Bezug entfernen" @click="focus = null">
              <X :size="11" />
            </button>
          </span>
        </template>
      </ChatComposer>
    </section>
  </div>
</template>

<style scoped>
.home-chat {
  display: grid;
  grid-template-columns: 240px minmax(0, 1fr);
  gap: 12px;
  height: calc(100vh - 260px);
  min-height: 460px;
}

.hc-threads {
  display: flex;
  flex-direction: column;
  gap: 8px;
  min-height: 0;
  padding: 10px;
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--bg-surface);
}

.hc-new {
  width: 100%;
  justify-content: center;
}

.hc-list {
  list-style: none;
  margin: 0;
  padding: 0;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.hc-item {
  display: flex;
  align-items: center;
  border-radius: var(--radius-md);
}

.hc-item.active {
  background: var(--accent-soft);
}

.hc-item-main {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 1px;
  padding: 6px 8px;
  border: none;
  background: transparent;
  cursor: pointer;
  text-align: left;
  color: var(--text-primary);
}

.hc-item-title {
  max-width: 100%;
  font-size: 12.5px;
  font-weight: 600;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.hc-item-meta {
  font-size: 11px;
  color: var(--text-muted);
}

.hc-item-del {
  border: none;
  background: transparent;
  color: var(--text-muted);
  padding: 6px;
  cursor: pointer;
  border-radius: 6px;
}

.hc-item-del:hover {
  color: var(--danger);
  background: var(--danger-soft);
}

.hc-main {
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 0;
  overflow: hidden;
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--bg-surface);
}

.focus-chip {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  max-width: 100%;
  padding: 2px 4px 2px 8px;
  border-radius: 999px;
  border: 1px solid var(--accent);
  background: var(--accent-soft);
  color: var(--accent);
  font-size: 11px;
  font-weight: 600;
}

.focus-chip-text {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  max-width: 320px;
}

.focus-chip-x {
  display: inline-flex;
  border: none;
  background: transparent;
  color: inherit;
  cursor: pointer;
  padding: 2px;
  border-radius: 999px;
}

.focus-chip-x:hover {
  background: rgba(0, 0, 0, 0.08);
}

@media (max-width: 800px) {
  .home-chat {
    grid-template-columns: 1fr;
    height: auto;
  }

  .hc-threads {
    max-height: 180px;
  }

  .hc-main {
    height: 70vh;
  }
}
</style>
