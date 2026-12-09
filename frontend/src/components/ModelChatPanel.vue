<script setup lang="ts">
import { relationshipEndLabel } from '@/utils/relationshipEndpoints'
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { Focus, Plug } from 'lucide-vue-next'
import { useAiChatSession } from '@/composables/useAiChatSession'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import ChatComposer from '@/components/chat/ChatComposer.vue'
import ChatMessageList from '@/components/chat/ChatMessageList.vue'
import ChatThreadMenu from '@/components/chat/ChatThreadMenu.vue'
import AiEntityCards from '@/components/chat/AiEntityCards.vue'
import type { AiDiagramDraftResponse, AiReasoningEffort, AiChatToolCallDto } from '@/types/models'

const emit = defineEmits<{
  'open-mcp': []
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const includeUiFocus = ref(true)
const stagingDiagram = ref(false)

const messageListRef = ref<InstanceType<typeof ChatMessageList> | null>(null)
const composerRef = ref<InstanceType<typeof ChatComposer> | null>(null)

const chat = useAiChatSession(
  {
    scopeId: () => workspace.project?.id ?? null,
    isReady: () => !!workspace.project?.id,
    canUseMutations: () => workspace.canEdit || workspace.canComment,
    buildContext: () =>
      includeUiFocus.value
        ? {
            activeViewId: workspace.activeView?.id ?? null,
            selectedElementId: workspace.selectedElement?.id ?? null,
            selectedRelationshipId: workspace.selectedRelationship?.id ?? null,
          }
        : null,
    preferredModel: () => ({
      provider: workspace.selectedAiProvider,
      modelId: workspace.selectedAiModelId,
    }),
    rememberModel: (provider, modelId) => workspace.setSelectedAiModel(provider, modelId),
    onCompleted: async (status) => {
      const stagedDraft = status.stagedDiagramDraft
      if (stagedDraft) {
        await stageGeneratedDraftFromChat(
          stagedDraft,
          status.stagedDiagramPrompt || status.userMessage?.content || '',
        )
      }
    },
  },
  stagingDiagram,
)

chat.registerUiHooks({
  scrollToBottom: () => messageListRef.value?.scrollToBottom(),
  focusInput: () => composerRef.value?.focus(),
})

const mutationModeLabel = computed(() => {
  if (!chat.canUseMutations.value || !chat.allowMutations.value) return 'Nur Lesen'
  return workspace.canEdit ? 'Bearbeiten & Views' : 'Kommentare'
})

const focusContextLabel = computed(() => {
  const parts: string[] = []
  if (workspace.selectedElement) {
    parts.push(`Element: ${workspace.selectedElement.title}`)
  } else if (workspace.selectedRelationship) {
    const src = relationshipEndLabel(workspace.selectedRelationship.sourceElementId, workspace.selectedRelationship.sourceRelationshipId, workspace.elementById, workspace.relationshipById)
    const tgt = relationshipEndLabel(workspace.selectedRelationship.targetElementId, workspace.selectedRelationship.targetRelationshipId, workspace.elementById, workspace.relationshipById)
    parts.push(`Beziehung: ${src} → ${tgt}`)
  }
  if (workspace.activeView) {
    parts.push(`View: ${workspace.activeView.name}`)
  }
  return parts.join(' · ')
})

const starterPrompts = computed(() => {
  const prompts: string[] = []
  if (workspace.canEdit && chat.allowMutations.value) {
    if (workspace.activeView) {
      prompts.push(
        `Erweitere die aktuelle View „${workspace.activeView.name}“ um fehlende Schnittstellen und Datenobjekte.`,
      )
    } else {
      prompts.push(
        'Erstelle eine neue ArchiMate-Applikationssicht basierend auf den wichtigsten Systemen im Modell.',
      )
    }
  }
  prompts.push('Gib mir einen kompakten Architektur-Überblick über diesen Workspace.')
  if (workspace.activeView) {
    prompts.push(`Erkläre die aktive View „${workspace.activeView.name}“ und wichtige Abhängigkeiten.`)
  }
  prompts.push('Welche Elemente im Workspace haben noch keine Beschreibung?')
  return prompts
})

const composerPlaceholder = computed(() =>
  chat.allowMutations.value && workspace.canEdit
    ? 'Frage stellen, View erstellen/erweitern oder Änderungen beauftragen …'
    : chat.allowMutations.value
      ? 'Frage stellen oder Kommentar beauftragen … (Enter = Senden)'
      : 'Frage zum Modell stellen … (Enter = Senden, Shift+Enter = Umbruch)',
)

async function stageGeneratedDraftFromChat(draft: AiDiagramDraftResponse, promptText: string) {
  stagingDiagram.value = true
  try {
    await workspace.generateAndStageAiDiagram(
      {
        prompt: promptText,
        mode: draft.mode,
        notation: draft.notation,
        targetViewId: draft.targetViewId ?? null,
        viewType: draft.proposedViewType,
        targetPackageId: draft.targetPackageId ?? null,
        reasoningEffort: (chat.reasoningEffort.value || null) as AiReasoningEffort | null,
        provider: chat.selectedModelObj.value?.provider ?? null,
        modelId: chat.selectedModelObj.value?.modelId ?? null,
      },
      draft,
    )

    // Optional Step 2: Semantic Grid Layout for new multi-node ArchiMate/UML views
    if (draft.mode === 'createView' && draft.notation !== 'BPMN' && draft.elements.length >= 3) {
      try {
        await workspace.optimizeActiveViewLayoutWithAi({ reasoningEffort: 'low' })
      } catch {
        // Non-fatal: deterministic ELK baseline layout stays active
      }
    }

    toast.success(
      `KI-Vorschau „${draft.proposedViewName}“ auf dem Canvas bereit (${draft.stats.reusedElements} bestehend, ${draft.stats.newElements} neu). Oben auf „Übernehmen & Speichern“ oder „Verwerfen“ klicken.`,
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'View-Vorschau konnte nicht angezeigt werden.')
  } finally {
    stagingDiagram.value = false
  }
}

function useStarterPrompt(prompt: string) {
  void chat.send(prompt)
}

function canJumpToToolCall(call: AiChatToolCallDto): boolean {
  if (!call.targetId || !call.targetType) return false
  return (
    call.targetType === 'Element' || call.targetType === 'Relationship' || call.targetType === 'View'
  )
}

async function jumpToToolCall(call: AiChatToolCallDto) {
  if (!call.targetId || !call.targetType) return
  if (
    call.targetType !== 'Element' &&
    call.targetType !== 'Relationship' &&
    call.targetType !== 'View'
  ) {
    return
  }
  const openComments = call.kind === 'comment' && workspace.canComment
  await workspace.focusModelTarget(call.targetType, call.targetId, openComments)
}

async function openCard(kind: 'Element' | 'View', entityId: string) {
  await workspace.focusModelTarget(kind, entityId, false)
}

watch(
  () => workspace.aiChatFocusRequest,
  async (req) => {
    if (!req) return
    if (req.prefill) {
      chat.inputMessage.value = req.prefill
    }
    await nextTick()
    composerRef.value?.focus()
  },
  { immediate: true },
)

onMounted(() => {
  if (workspace.project?.id) {
    void chat.init()
  }
})

watch(
  () => workspace.project?.id,
  (newId) => {
    if (newId && chat.scopeChanged()) {
      void chat.init()
    }
  },
)

onBeforeUnmount(() => chat.dispose())
</script>

<template>
  <div class="model-chat-embedded" aria-label="KI-Assistent – Modell-Chat & Views">
    <ChatThreadMenu
      :threads="chat.threads.value"
      :active-thread-id="chat.activeThread.value?.id ?? null"
      :active-title="chat.activeThread.value?.title ?? null"
      :loading="chat.loadingThreads.value"
      :busy="chat.isRunningJob.value"
      @select="chat.selectThread"
      @create="chat.createNewThread"
      @rename="chat.renameThread"
      @delete="chat.deleteThread"
    >
      <template #actions>
        <button
          type="button"
          class="mcp-tab-btn"
          title="MCP-Server & Persönliche Zugriffstoken (PAT) verwalten"
          @click="emit('open-mcp')"
        >
          <Plug :size="13" />
          <span>MCP</span>
        </button>
      </template>
    </ChatThreadMenu>

    <ChatMessageList
      ref="messageListRef"
      :messages="chat.activeThread.value?.messages ?? null"
      :active-job="chat.activeJob.value"
      :is-running="chat.isRunningJob.value"
      :staging-diagram="stagingDiagram"
      :loading="chat.loadingThread.value"
      empty-title="KI-Assistent für dein Modell"
      :starter-prompts="starterPrompts"
      :starter-disabled="chat.aiStatus.value !== null && !chat.aiStatus.value.configured"
      :can-jump="canJumpToToolCall"
      @starter="useStarterPrompt"
      @jump="jumpToToolCall"
    >
      <template #empty-text>
        Stelle Fragen zum Modell<template v-if="workspace.canEdit">
          , erstelle oder erweitere Views direkt per Chat, pflege Felder und erfasse Kommentare</template
        ><template v-else-if="workspace.canComment"> und erfasse auf Wunsch Kommentare</template>.
      </template>
      <template #message-extra="{ message }">
        <AiEntityCards
          v-if="message.role === 'assistant' && message.cards?.length"
          :cards="message.cards"
          context="studio"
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
      :can-use-mutations="chat.canUseMutations.value"
      :write-kind="workspace.canEdit ? 'edit' : 'comment'"
      :mutation-label="mutationModeLabel"
      mutation-title-on="KI darf auf deinen Wunsch hin Felder pflegen, Kommentare erfassen sowie Views erstellen/erweitern. Klicken für Nur-Lesen."
      mutation-title-off="Schreibschutz aktiv: KI nutzt ausschliesslich Lese-Tools. Klicken zum Freigeben."
      readonly-title="Mit der Rolle Lesen stehen ausschliesslich Lese-Tools zur Verfügung"
      :placeholder="composerPlaceholder"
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
        <button
          v-if="focusContextLabel"
          type="button"
          class="focus-pill"
          :class="{ active: includeUiFocus }"
          :title="
            includeUiFocus
              ? 'Aktiver Studio-Fokus wird als Kontext mitgesendet (klicken zum Deaktivieren)'
              : 'Studio-Fokus deaktiviert (klicken zum Aktivieren)'
          "
          @click="includeUiFocus = !includeUiFocus"
        >
          <Focus :size="11" />
          <span class="focus-text">{{ focusContextLabel }}</span>
        </button>
      </template>
    </ChatComposer>
  </div>
</template>

<style scoped>
.model-chat-embedded {
  flex: 1;
  min-height: 0;
  width: 100%;
  display: flex;
  flex-direction: column;
  overflow: hidden;
  background: var(--bg-surface);
}

.mcp-tab-btn {
  height: 28px;
  padding: 0 8px;
  border-radius: 6px;
  border: 1px solid var(--border-strong);
  background: var(--bg-surface);
  color: var(--text-secondary);
  font-size: 11.5px;
  font-weight: 600;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 4px;
  cursor: pointer;
  flex-shrink: 0;
  transition: border-color 0.14s ease, color 0.14s ease, background 0.14s ease;
}

.mcp-tab-btn:hover {
  border-color: var(--accent);
  color: var(--accent);
  background: var(--accent-soft);
}


.focus-pill {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  min-width: 0;
  max-width: 100%;
  padding: 3px 8px;
  border-radius: 999px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  color: var(--text-muted);
  font-size: 11px;
  font-weight: 600;
  cursor: pointer;
}

.focus-pill.active {
  border-color: #b5d5e8;
  background: var(--accent-soft);
  color: var(--accent);
}

.focus-text {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

</style>
