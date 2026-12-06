import { defineStore } from 'pinia'
import { ref } from 'vue'

export type ToastType = 'info' | 'success' | 'warning' | 'error'

export interface ToastAction {
  label: string
  onClick: () => void | Promise<void>
}

export interface ToastItem {
  id: number
  type: ToastType
  message: string
  action?: ToastAction
}

let nextToastId = 1

export const useToastStore = defineStore('toast', () => {
  const toasts = ref<ToastItem[]>([])

  function push(message: string, type: ToastType = 'info', durationMs = 3600, action?: ToastAction) {
    const id = nextToastId++
    toasts.value.push({ id, type, message, action })
    if (durationMs > 0) {
      setTimeout(() => remove(id), durationMs)
    }
  }

  function remove(id: number) {
    toasts.value = toasts.value.filter((t) => t.id !== id)
  }

  return {
    toasts,
    push,
    remove,
    success: (msg: string, action?: ToastAction) => push(msg, 'success', action ? 5000 : 3000, action),
    error: (msg: string) => push(msg, 'error', 5000),
    info: (msg: string, action?: ToastAction) => push(msg, 'info', action ? 5000 : 3000, action),
    warning: (msg: string, action?: ToastAction) => push(msg, 'warning', action ? 5000 : 4000, action),
  }
})
