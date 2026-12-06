<script setup lang="ts">
import { useToastStore, type ToastItem } from '@/stores/toast'
import { CheckCircle2, AlertCircle, Info, AlertTriangle, X } from 'lucide-vue-next'

const toast = useToastStore()

function runAction(item: ToastItem) {
  toast.remove(item.id)
  void item.action?.onClick()
}
</script>

<template>
  <div class="toast-stack" aria-live="polite">
    <TransitionGroup name="toast">
      <div
        v-for="item in toast.toasts"
        :key="item.id"
        class="toast-item"
        :class="`toast-${item.type}`"
      >
        <CheckCircle2 v-if="item.type === 'success'" :size="16" class="toast-icon" />
        <AlertCircle v-else-if="item.type === 'error'" :size="16" class="toast-icon" />
        <AlertTriangle v-else-if="item.type === 'warning'" :size="16" class="toast-icon" />
        <Info v-else :size="16" class="toast-icon" />
        <span class="toast-msg">{{ item.message }}</span>
        <button
          v-if="item.action"
          class="toast-action"
          type="button"
          @click="runAction(item)"
        >
          {{ item.action.label }}
        </button>
        <button class="toast-close" type="button" @click="toast.remove(item.id)">
          <X :size="14" />
        </button>
      </div>
    </TransitionGroup>
  </div>
</template>

<style scoped>
.toast-stack {
  position: fixed;
  bottom: 18px;
  right: 18px;
  z-index: 2000;
  display: flex;
  flex-direction: column;
  gap: 8px;
  max-width: 380px;
  pointer-events: none;
}

.toast-item {
  pointer-events: auto;
  display: flex;
  align-items: center;
  gap: 9px;
  padding: 10px 13px;
  border-radius: var(--radius-md);
  background: var(--bg-surface);
  border: 1px solid var(--border);
  box-shadow: var(--shadow-md);
  font-size: 13px;
  color: var(--text-primary);
}

.toast-success {
  border-left: 4px solid var(--success);
}
.toast-success .toast-icon {
  color: var(--success);
}

.toast-error {
  border-left: 4px solid var(--danger);
}
.toast-error .toast-icon {
  color: var(--danger);
}

.toast-warning {
  border-left: 4px solid var(--warning);
}
.toast-warning .toast-icon {
  color: var(--warning);
}

.toast-info {
  border-left: 4px solid var(--accent);
}
.toast-info .toast-icon {
  color: var(--accent);
}

.toast-msg {
  flex: 1;
}

.toast-action {
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  color: var(--accent);
  font-size: 12px;
  font-weight: 600;
  padding: 4px 8px;
  border-radius: var(--radius-sm);
  cursor: pointer;
  white-space: nowrap;
  flex-shrink: 0;
  transition: background 0.12s ease, border-color 0.12s ease;
}

.toast-action:hover {
  background: var(--accent-soft);
  border-color: var(--accent);
}

.toast-close {
  border: none;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
  padding: 2px;
  display: inline-flex;
  border-radius: 4px;
}

.toast-close:hover {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.toast-enter-active,
.toast-leave-active {
  transition: all 0.2s ease;
}

.toast-enter-from,
.toast-leave-to {
  opacity: 0;
  transform: translateY(10px);
}
</style>
