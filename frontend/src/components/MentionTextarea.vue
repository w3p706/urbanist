<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { useAuthStore } from '@/stores/auth'
import { useWorkspaceStore } from '@/stores/workspace'
import { TEAM_ROLE_LABELS, type MentionableUserDto } from '@/types/models'

const props = withDefaults(
  defineProps<{
    modelValue: string
    placeholder?: string
    rows?: number
    maxlength?: number
  }>(),
  {
    placeholder: '',
    rows: 3,
    maxlength: 4000,
  },
)

const emit = defineEmits<{
  'update:modelValue': [value: string]
  submit: []
}>()

const auth = useAuthStore()
const workspace = useWorkspaceStore()

const textareaRef = ref<HTMLTextAreaElement | null>(null)
const mentionStart = ref<number | null>(null)
const mentionQuery = ref('')
const activeIndex = ref(0)

const filteredUsers = computed<MentionableUserDto[]>(() => {
  if (mentionStart.value === null) return []
  const q = mentionQuery.value.trim().toLowerCase()
  const myId = auth.user?.id
  return workspace.mentionableUsers
    .filter((u) => u.id !== myId)
    .filter(
      (u) =>
        !q ||
        u.displayName.toLowerCase().includes(q) ||
        u.email.toLowerCase().includes(q),
    )
    .slice(0, 6)
})

const isMenuOpen = computed(() => mentionStart.value !== null && filteredUsers.value.length > 0)

// Suggestions update live (e.g. a member was downgraded to Viewer): keep the highlighted entry in range.
watch(
  () => filteredUsers.value.length,
  (len) => {
    if (activeIndex.value >= len) activeIndex.value = 0
  },
)

const avatarColors = ['#0284c7', '#6366f1', '#0f766e', '#d97706', '#7c3aed', '#db2777']

function getUserColor(userId: string): string {
  let hash = 0
  for (let i = 0; i < userId.length; i++) {
    hash = (hash * 31 + userId.charCodeAt(i)) % 997
  }
  return avatarColors[Math.abs(hash) % avatarColors.length]
}

function getInitials(name: string): string {
  const parts = name.trim().split(/\s+/)
  if (parts.length >= 2) return (parts[0][0] + parts[1][0]).toUpperCase()
  return name.slice(0, 2).toUpperCase() || '?'
}

function detectMentionTrigger() {
  const el = textareaRef.value
  if (!el) {
    mentionStart.value = null
    return
  }

  const cursor = el.selectionStart ?? 0
  const before = el.value.slice(0, cursor)

  // Find last '@' in current line that is preceded by start-of-string or whitespace/punctuation
  const lastAt = before.lastIndexOf('@')
  if (lastAt < 0) {
    mentionStart.value = null
    return
  }

  if (lastAt > 0 && /[\p{L}\p{N}_]/u.test(before[lastAt - 1])) {
    mentionStart.value = null
    return
  }

  const query = before.slice(lastAt + 1)
  if (query.includes('\n') || query.length > 60) {
    mentionStart.value = null
    return
  }

  mentionStart.value = lastAt
  mentionQuery.value = query
  if (activeIndex.value >= filteredUsers.value.length) {
    activeIndex.value = 0
  }
}

function onInput(event: Event) {
  const target = event.target as HTMLTextAreaElement
  emit('update:modelValue', target.value)
  void nextTick(() => detectMentionTrigger())
}

function selectUser(user: MentionableUserDto) {
  const el = textareaRef.value
  if (!el || mentionStart.value === null) return

  const start = mentionStart.value
  const cursor = el.selectionStart ?? props.modelValue.length
  const insertion = `@${user.displayName} `
  const nextVal = props.modelValue.slice(0, start) + insertion + props.modelValue.slice(cursor)

  emit('update:modelValue', nextVal)
  mentionStart.value = null
  mentionQuery.value = ''
  activeIndex.value = 0

  const nextCursor = start + insertion.length
  void nextTick(() => {
    el.focus()
    el.setSelectionRange(nextCursor, nextCursor)
  })
}

function onKeydown(event: KeyboardEvent) {
  if (isMenuOpen.value) {
    if (event.key === 'ArrowDown') {
      event.preventDefault()
      activeIndex.value = (activeIndex.value + 1) % filteredUsers.value.length
      return
    }
    if (event.key === 'ArrowUp') {
      event.preventDefault()
      activeIndex.value =
        (activeIndex.value - 1 + filteredUsers.value.length) % filteredUsers.value.length
      return
    }
    if (event.key === 'Enter' || event.key === 'Tab') {
      event.preventDefault()
      const picked = filteredUsers.value[activeIndex.value]
      if (picked) selectUser(picked)
      return
    }
    if (event.key === 'Escape') {
      event.preventDefault()
      mentionStart.value = null
      return
    }
  }

  if ((event.metaKey || event.ctrlKey) && event.key === 'Enter') {
    event.preventDefault()
    emit('submit')
  }
}

function onBlur() {
  // Delay slightly so mousedown/click on menu item fires before closing
  window.setTimeout(() => {
    mentionStart.value = null
  }, 150)
}
</script>

<template>
  <div class="mention-textarea-wrap">
    <textarea
      ref="textareaRef"
      :value="modelValue"
      :rows="rows"
      :maxlength="maxlength"
      :placeholder="placeholder"
      class="form-textarea composer-textarea"
      @input="onInput"
      @click="detectMentionTrigger"
      @keyup="detectMentionTrigger"
      @keydown="onKeydown"
      @blur="onBlur"
    />

    <div v-if="isMenuOpen" class="mention-dropdown" role="listbox">
      <div class="mention-dropdown-header">Benutzer erwähnen (@)</div>
      <button
        v-for="(user, idx) in filteredUsers"
        :key="user.id"
        type="button"
        role="option"
        class="mention-option"
        :class="{ active: idx === activeIndex }"
        :aria-selected="idx === activeIndex"
        @mousedown.prevent="selectUser(user)"
        @mouseenter="activeIndex = idx"
      >
        <span class="mention-avatar" :style="{ background: getUserColor(user.id) }">
          {{ getInitials(user.displayName) }}
        </span>
        <span class="mention-user-info">
          <strong class="mention-name">{{ user.displayName }}</strong>
          <small class="mention-email">{{ user.email }}</small>
        </span>
        <span class="mention-role">{{ TEAM_ROLE_LABELS[user.role] }}</span>
      </button>
    </div>
  </div>
</template>

<style scoped>
.mention-textarea-wrap {
  position: relative;
  width: 100%;
}

.composer-textarea {
  width: 100%;
  resize: vertical;
  min-height: 58px;
  font-size: 12.5px;
  background: var(--bg-surface);
}

.mention-dropdown {
  position: absolute;
  left: 0;
  right: 0;
  top: calc(100% + 4px);
  z-index: 80;
  background: var(--bg-surface);
  border: 1px solid var(--border-strong);
  border-radius: var(--radius-md);
  box-shadow: var(--shadow-md);
  overflow: hidden;
}

.mention-dropdown-header {
  padding: 5px 10px;
  font-size: 10.5px;
  font-weight: 700;
  text-transform: uppercase;
  letter-spacing: 0.03em;
  color: var(--text-muted);
  background: var(--bg-subtle);
  border-bottom: 1px solid var(--border);
}

.mention-option {
  width: 100%;
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 6px 10px;
  border: none;
  background: transparent;
  text-align: left;
  cursor: pointer;
}

.mention-option.active,
.mention-option:hover {
  background: var(--accent-soft);
}

.mention-avatar {
  width: 22px;
  height: 22px;
  border-radius: 999px;
  color: #ffffff;
  font-size: 9.5px;
  font-weight: 700;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
}

.mention-user-info {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  line-height: 1.25;
}

.mention-name {
  font-size: 12px;
  font-weight: 600;
  color: var(--text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.mention-email {
  font-size: 10.5px;
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.mention-role {
  font-size: 10px;
  font-weight: 600;
  padding: 1px 6px;
  border-radius: 999px;
  background: rgba(15, 23, 42, 0.06);
  color: var(--text-secondary);
  flex-shrink: 0;
}
</style>
